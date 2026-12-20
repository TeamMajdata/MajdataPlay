#pragma once
#include <android/native_window.h>
#include <android/log.h>
#include <cstdint>
#include <cstring>
#include <atomic>
#include <array>
#include <mutex>
#include <condition_variable>
#include <thread>
#include <chrono>
#include <cstdio>
#include <pthread.h>
#include <cerrno>
#include <algorithm>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavcodec/bsf.h>
#include <libavformat/avformat.h>
#include <libavutil/opt.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_mediacodec.h>
}
#define LOG(...) __android_log_print(ANDROID_LOG_INFO, "MajSurface", __VA_ARGS__)
#define CHECK_AV(call)                                                                                            \
    do {                                                                                                          \
        int code_ = (call);                                                                                       \
        if (code_ < 0) {                                                                                          \
            char msg_[128];                                                                                       \
            av_strerror(code_, msg_, sizeof msg_);                                                                \
            LOG("%s: %s (%d)", #call, msg_, code_);                                                               \
            return false;                                                                                         \
        }                                                                                                         \
    } while (0)

namespace maj {
// The managed host owns its FileSystem stream. Both callbacks stay rooted
// until the packet worker has drained and the custom AVIO context is released.
using WritePacket = int (*)(void*, const uint8_t*, int);
using Seek = int64_t (*)(void*, int64_t, int);

using Clock = std::chrono::steady_clock;
inline int64_t nanoseconds() {
    return std::chrono::duration_cast<std::chrono::nanoseconds>(Clock::now().time_since_epoch()).count();
}

// One producer queues game timestamps, one consumer drains compressed output.
// The codec receives images from the surface, never a software image plane.
class Encoder {
    AVCodecContext* codec = nullptr;
    AVFormatContext* format = nullptr;
    AVPacket* packet = nullptr;
    AVStream* stream = nullptr;
    AVBufferRef* device = nullptr;
    ANativeWindow* window = nullptr;
    bool wroteHeader = false;
    std::array<int64_t, 128> timeline{};
    int64_t lastCodecTime = AV_NOPTS_VALUE;
    int fps = 0;
    AVIOContext* io = nullptr;
    std::mutex mutex;
    std::condition_variable changed;
    bool stopping = false;
    std::thread writer;
    std::atomic<int> queued{0}, written{0};
    std::atomic<bool> error{false};
    double maxWrite = 0;
    bool header() {
        // Surface mode supplies VPS/SPS/PPS in the first access unit.
        AVBSFContext* bsf = nullptr;
        const auto* filter = av_bsf_get_by_name("extract_extradata");
        if (!filter)
            return false;
        CHECK_AV(av_bsf_alloc(filter, &bsf));
        int rc = avcodec_parameters_from_context(bsf->par_in, codec);
        bsf->time_base_in = codec->time_base;
        if (rc >= 0)
            rc = av_bsf_init(bsf);
        if (rc >= 0)
            rc = av_bsf_send_packet(bsf, packet);
        if (rc >= 0)
            rc = av_bsf_receive_packet(bsf, packet);
        av_bsf_free(&bsf);
        CHECK_AV(rc);
        size_t size = 0;
        auto data = av_packet_get_side_data(packet, AV_PKT_DATA_NEW_EXTRADATA, &size);
        if (!data || !size || size > 1024 * 1024) {
            LOG("Missing parameter sets on first hardware access unit");
            return false;
        }
        auto params = stream->codecpar;
        av_freep(&params->extradata);
        params->extradata = (uint8_t*)av_mallocz(size + AV_INPUT_BUFFER_PADDING_SIZE);
        if (!params->extradata)
            return false;
        params->extradata_size = (int)size;
        memcpy(params->extradata, data, size);
        av_packet_free_side_data(packet);
        CHECK_AV(avformat_write_header(format, nullptr));
        wroteHeader = true;
        return true;
    }

    bool drain(bool eof) {
        for (;;) {
            if (!eof && written.load() == queued.load())
                return true;
            int result = avcodec_receive_packet(codec, packet);
            if (result == AVERROR(EAGAIN))
                return !eof;
            if (result == AVERROR_EOF)
                return eof;
            CHECK_AV(result);
            int n = written.load();
            if (n >= queued.load() || (n > 0 && packet->pts <= lastCodecTime)) {
                LOG("Unexpected output order or count: %d/%d", n, queued.load());
                return false;
            }
            lastCodecTime = packet->pts;
            if (!wroteHeader && !header())
                return false;
            // B frames are disabled. Use the originating Unity timestamp instead of
            // the display queue's monotonic wall time. Never renumber a skipped frame.
            packet->pts = packet->dts = timeline[n % timeline.size()];
            packet->duration = av_rescale(1, 1000000, fps);
            av_packet_rescale_ts(packet, AVRational{1, 1000000}, stream->time_base);
            packet->stream_index = stream->index;
            int64_t start = nanoseconds();
            CHECK_AV(av_interleaved_write_frame(format, packet));
            maxWrite = std::max(maxWrite, (nanoseconds() - start) * 1e-6);
            written.store(n + 1);
        }
    }
    bool encodeLoop() {
        pthread_setname_np(pthread_self(), "MajPackets");
        int observed = 0;
        for (;;) {
            std::unique_lock<std::mutex> guard(mutex);
            changed.wait_for(guard, std::chrono::milliseconds(25),
                             [&] { return stopping || observed != queued.load(); });
            if (stopping)
                break;
            observed = queued.load();
            guard.unlock();
            if (!drain(false) || io->error < 0)
                return false;
        }
        if (!queued.load())
            return true; // Aborted during startup, before capture.
        if (!drain(false))
            return false;
        CHECK_AV(avcodec_send_frame(codec, nullptr));
        if (!drain(true) || !wroteHeader)
            return false;
        CHECK_AV(av_write_trailer(format));
        avio_flush(io);
        return io->error >= 0 && queued.load() == written.load();
    }

  public:
    Encoder() = default;
    Encoder(const Encoder&) = delete;
    Encoder& operator=(const Encoder&) = delete;
    ANativeWindow* surface() const { return window; }
    bool failed() const { return error.load(); }
    int outputCount() const { return written.load(); }
    bool open(void* output, WritePacket write, Seek seek, const char* component, bool hevc, int width, int height,
              int rate, int bitrate, bool cbr) {
        if (!output || !write || !seek || !av_bsf_get_by_name("extract_extradata"))
            return false;
        if (avcodec_version() >> 16 != LIBAVCODEC_VERSION_MAJOR ||
            avformat_version() >> 16 != LIBAVFORMAT_VERSION_MAJOR ||
            avutil_version() >> 16 != LIBAVUTIL_VERSION_MAJOR) {
            LOG("Incompatible FFmpeg library version");
            return false;
        }
        fps = rate;
        const char* wrapper = hevc ? "hevc_mediacodec" : "h264_mediacodec";
        const AVCodec* encoder = avcodec_find_encoder_by_name(wrapper);
        if (!encoder || !component || !component[0] || !(encoder->capabilities & AV_CODEC_CAP_HARDWARE))
            return false;
        AVDictionary* opts = nullptr;
        CHECK_AV(av_dict_set(&opts, "create_window", "1", 0));
        int status = av_hwdevice_ctx_create(&device, AV_HWDEVICE_TYPE_MEDIACODEC, nullptr, opts, 0);
        av_dict_free(&opts);
        CHECK_AV(status);
        auto* hw = (AVMediaCodecDeviceContext*)((AVHWDeviceContext*)device->data)->hwctx;
        window = (ANativeWindow*)hw->native_window;
        if (!window) {
            LOG("No persistent window");
            return false;
        }
        codec = avcodec_alloc_context3(encoder);
        if (!codec)
            return false;
        codec->hw_device_ctx = av_buffer_ref(device);
        if (!codec->hw_device_ctx)
            return false;
        codec->pix_fmt = AV_PIX_FMT_MEDIACODEC;
        codec->width = width;
        codec->height = height;
        codec->sample_aspect_ratio = {1, 1};
        codec->time_base = {1, 1000000};
        codec->framerate = {fps, 1};
        codec->bit_rate = bitrate;
        codec->gop_size = fps * 2;
        codec->max_b_frames = 0;
        codec->thread_count = 1;
        codec->colorspace = AVCOL_SPC_BT709;
        codec->color_primaries = AVCOL_PRI_BT709;
        codec->color_range = AVCOL_RANGE_MPEG;
        codec->color_trc = AVCOL_TRC_IEC61966_2_1;
        CHECK_AV(av_opt_set(codec->priv_data, "codec_name", component, 0));
        CHECK_AV(av_opt_set_int(codec->priv_data, "ndk_codec", 1, 0));
        CHECK_AV(av_opt_set(codec->priv_data, "bitrate_mode", cbr ? "cbr" : "vbr", 0));
        CHECK_AV(avcodec_open2(codec, encoder, nullptr));
        CHECK_AV(avformat_alloc_output_context2(&format, nullptr, "matroska", nullptr));
        constexpr int bufferSize = 65536;
        auto* buffer = static_cast<uint8_t*>(av_malloc(bufferSize));
        if (!buffer)
            return false;
        io = avio_alloc_context(buffer, bufferSize, 1, output, nullptr, write, seek);
        if (!io) {
            av_free(buffer);
            return false;
        }
        format->flags |= AVFMT_FLAG_CUSTOM_IO;
        format->pb = io;
        stream = avformat_new_stream(format, nullptr);
        if (!stream)
            return false;
        stream->time_base = {1, fps};
        stream->avg_frame_rate = {fps, 1};
        CHECK_AV(avcodec_parameters_from_context(stream->codecpar, codec));
        packet = av_packet_alloc();
        if (!packet)
            return false;
        LOG("Opened %s component=%s hardware Surface %dx%d@%d bitrate=%d B=0", wrapper, component, width, height,
            rate, bitrate);
        writer = std::thread([this] {
            if (!encodeLoop())
                error.store(true);
        });
        return true;
    }
    bool available() const { return !failed() && queued.load() - written.load() < (int)timeline.size(); }
    void notify(int64_t pts) {
        {
            std::lock_guard<std::mutex> guard(mutex);
            const int n = queued.load();
            timeline[n % timeline.size()] = pts;
            queued.store(n + 1);
        }
        changed.notify_one();
    }
    bool finish() {
        if (writer.joinable()) {
            {
                std::lock_guard<std::mutex> guard(mutex);
                stopping = true;
            }
            changed.notify_one();
            writer.join();
            LOG("Drain submitted=%d output=%d maxMuxMs=%.3f ok=%d", queued.load(), written.load(), maxWrite,
                !failed());
        }
        return !failed();
    }
    ~Encoder() {
        finish();
        av_packet_free(&packet);
        avformat_free_context(format);
        if (io) {
            av_freep(&io->buffer);
            avio_context_free(&io);
        }
        avcodec_free_context(&codec);
        av_buffer_unref(&device);
    }
};
} // namespace maj
