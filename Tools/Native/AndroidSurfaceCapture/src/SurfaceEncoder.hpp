#pragma once
#include <android/native_window.h>
#include "CaptureDiagnostics.hpp"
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
#define CHECK_AV(reason, call)                                                                                    \
    do {                                                                                                          \
        int code_ = (call);                                                                                       \
        if (code_ < 0)                                                                                            \
            return avFailure(SurfaceError::reason, #call, code_);                                                 \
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
    bool muxFailed = false;
    std::array<int64_t, 128> timeline{};
    int64_t lastCodecTime = AV_NOPTS_VALUE;
    int fps = 0;
    AVIOContext* io = nullptr;
    std::mutex mutex;
    std::condition_variable changed;
    bool stopping = false;
    std::thread writer;
    std::atomic<int> queued{0}, written{0};
    CaptureFailure& failure;
    double maxWrite = 0;
    bool avFailure(SurfaceError reason, const char* stage, int code) {
        if (io && io->error < 0) {
            code = io->error;
            reason = SurfaceError::OutputIo;
        }
        char text[128]{};
        av_strerror(code, text, sizeof(text));
        return failure.fail(reason, stage, code, text);
    }
    bool header() {
        // Surface mode supplies VPS/SPS/PPS in the first access unit.
        AVBSFContext* bsf = nullptr;
        const auto* filter = av_bsf_get_by_name("extract_extradata");
        if (!filter)
            return failure.fail(SurfaceError::Extract, "missing extract_extradata");
        CHECK_AV(Extract, av_bsf_alloc(filter, &bsf));
        int rc = avcodec_parameters_from_context(bsf->par_in, codec);
        bsf->time_base_in = codec->time_base;
        if (rc >= 0)
            rc = av_bsf_init(bsf);
        if (rc >= 0)
            rc = av_bsf_send_packet(bsf, packet);
        if (rc >= 0)
            rc = av_bsf_receive_packet(bsf, packet);
        av_bsf_free(&bsf);
        if (rc < 0)
            return avFailure(SurfaceError::Extract, "extract_extradata", rc);
        size_t size = 0;
        auto data = av_packet_get_side_data(packet, AV_PKT_DATA_NEW_EXTRADATA, &size);
        if (!data || !size || size > 1024 * 1024) {
            return failure.fail(SurfaceError::ParameterSets, "missing or invalid first packet parameter sets");
        }
        auto params = stream->codecpar;
        av_freep(&params->extradata);
        params->extradata = (uint8_t*)av_mallocz(size + AV_INPUT_BUFFER_PADDING_SIZE);
        if (!params->extradata)
            return failure.fail(SurfaceError::Allocation, "parameter set storage");
        params->extradata_size = (int)size;
        memcpy(params->extradata, data, size);
        av_packet_free_side_data(packet);
        CHECK_AV(Header, avformat_write_header(format, nullptr));
        wroteHeader = true;
        return true;
    }

    bool drain(bool eof) {
        for (;;) {
            if (!eof && written.load() == queued.load())
                return true;
            int result = avcodec_receive_packet(codec, packet);
            if (result == AVERROR(EAGAIN))
                return !eof || failure.fail(SurfaceError::Drain, "end of stream not acknowledged", result);
            if (result == AVERROR_EOF)
                return eof || failure.fail(SurfaceError::Receive, "premature end of stream", result);
            if (result < 0)
                return avFailure(SurfaceError::Receive, "avcodec_receive_packet", result);
            int n = written.load();
            if (n >= queued.load())
                return failure.fail(SurfaceError::PacketCount, "unexpected extra packet", n);
            if (n > 0 && packet->pts <= lastCodecTime)
                return failure.fail(SurfaceError::PacketOrder, "non-increasing hardware PTS", n);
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
            result = av_interleaved_write_frame(format, packet);
            if (result < 0) {
                muxFailed = true;
                return avFailure(SurfaceError::Mux, "av_interleaved_write_frame", result);
            }
            if (!n) {
                avio_flush(io);
                if (io->error < 0)
                    return avFailure(SurfaceError::OutputIo, "flush first header", io->error);
                LOG("First output accepted: header=%d parameterBytes=%d", wroteHeader, stream->codecpar->extradata_size);
            }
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
            if (!drain(false))
                return false;
            if (io->error < 0)
                return avFailure(SurfaceError::OutputIo, "packet output", io->error);
        }
        if (!queued.load())
            return true; // Aborted during startup, before capture.
        if (!drain(false))
            return false;
        CHECK_AV(SignalEnd, avcodec_send_frame(codec, nullptr));
        if (!drain(true))
            return false;
        if (!wroteHeader)
            return failure.fail(SurfaceError::NoOutput, "no packet header");
        if (queued.load() != written.load())
            return failure.fail(SurfaceError::PacketCount, "incomplete drain", queued.load() - written.load());
        return true;
    }

    void writePackets() {
        if (!encodeLoop())
            failure.fail(SurfaceError::Drain, "packet worker");

        // Matroska can hold a whole cluster even after AVIO has flushed the header.
        // Finalize accepted packets once, including after a codec or timestamp fault.
        // Never retry a broken muxer or write through a failed output stream.
        if (!wroteHeader || muxFailed)
            return;
        if (io->error < 0) {
            avFailure(SurfaceError::OutputIo, "before trailer", io->error);
            return;
        }
        int result = av_write_trailer(format);
        avio_flush(io);
        if (result < 0 || io->error < 0)
            avFailure(SurfaceError::Trailer, "av_write_trailer", result);
        else if (failed())
            LOG("Finalized partial video packets=%d", written.load());
    }

  public:
    explicit Encoder(CaptureFailure& failure) : failure(failure) {}
    Encoder(const Encoder&) = delete;
    Encoder& operator=(const Encoder&) = delete;
    ANativeWindow* surface() const { return window; }
    bool failed() const { return failure.code() != 0; }
    int outputCount() const { return written.load(); }
    bool open(void* output, WritePacket write, Seek seek, const char* component, bool hevc, int width, int height,
              int rate, int bitrate, bool cbr) {
        if (!output || !write || !seek || !av_bsf_get_by_name("extract_extradata"))
            return failure.fail(SurfaceError::Configuration, "output callbacks or extract_extradata");
        if (avcodec_version() >> 16 != LIBAVCODEC_VERSION_MAJOR ||
            avformat_version() >> 16 != LIBAVFORMAT_VERSION_MAJOR ||
            avutil_version() >> 16 != LIBAVUTIL_VERSION_MAJOR) {
            return failure.fail(SurfaceError::LibraryVersion, "FFmpeg library version");
        }
        fps = rate;
        const char* wrapper = hevc ? "hevc_mediacodec" : "h264_mediacodec";
        const AVCodec* encoder = avcodec_find_encoder_by_name(wrapper);
        if (!encoder || !component || !component[0] || !(encoder->capabilities & AV_CODEC_CAP_HARDWARE))
            return failure.fail(SurfaceError::CodecUnavailable, "hardware encoder lookup");
        AVDictionary* opts = nullptr;
        CHECK_AV(CodecSetup, av_dict_set(&opts, "create_window", "1", 0));
        int status = av_hwdevice_ctx_create(&device, AV_HWDEVICE_TYPE_MEDIACODEC, nullptr, opts, 0);
        av_dict_free(&opts);
        if (status < 0)
            return avFailure(SurfaceError::CodecSetup, "create MediaCodec device", status);
        auto* hw = (AVMediaCodecDeviceContext*)((AVHWDeviceContext*)device->data)->hwctx;
        window = (ANativeWindow*)hw->native_window;
        if (!window) {
            return failure.fail(SurfaceError::NoWindow, "persistent input surface");
        }
        codec = avcodec_alloc_context3(encoder);
        if (!codec)
            return failure.fail(SurfaceError::Allocation, "encoder context");
        codec->hw_device_ctx = av_buffer_ref(device);
        if (!codec->hw_device_ctx)
            return failure.fail(SurfaceError::Allocation, "device reference");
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
        CHECK_AV(CodecSetup, av_opt_set(codec->priv_data, "codec_name", component, 0));
        CHECK_AV(CodecSetup, av_opt_set_int(codec->priv_data, "ndk_codec", 1, 0));
        CHECK_AV(CodecSetup, av_opt_set(codec->priv_data, "bitrate_mode", cbr ? "cbr" : "vbr", 0));
        CHECK_AV(CodecOpen, avcodec_open2(codec, encoder, nullptr));
        CHECK_AV(CodecSetup, avformat_alloc_output_context2(&format, nullptr, "matroska", nullptr));
        constexpr int bufferSize = 65536;
        auto* buffer = static_cast<uint8_t*>(av_malloc(bufferSize));
        if (!buffer)
            return failure.fail(SurfaceError::Allocation, "output buffer");
        io = avio_alloc_context(buffer, bufferSize, 1, output, nullptr, write, seek);
        if (!io) {
            av_free(buffer);
            return failure.fail(SurfaceError::Allocation, "AVIO context");
        }
        format->flags |= AVFMT_FLAG_CUSTOM_IO;
        format->pb = io;
        stream = avformat_new_stream(format, nullptr);
        if (!stream)
            return failure.fail(SurfaceError::Allocation, "output stream");
        stream->time_base = {1, fps};
        stream->avg_frame_rate = {fps, 1};
        CHECK_AV(CodecSetup, avcodec_parameters_from_context(stream->codecpar, codec));
        packet = av_packet_alloc();
        if (!packet)
            return failure.fail(SurfaceError::Allocation, "output packet");
        LOG("Opened %s component=%s hardware Surface %dx%d@%d bitrate=%d B=0", wrapper, component, width, height,
            rate, bitrate);
        writer = std::thread([this] { writePackets(); });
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
