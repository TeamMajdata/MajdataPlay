#include "decoder_codec.h"

#include <algorithm>
#include <new>
#include <utility>

#include "log.h"

namespace maj_audio {
namespace {

// Added to the level of every message of a codec, which hides it. Codecs complain about each packet that they cannot decode,
// including those that a seek only feeds to restore the state.
constexpr int kSilentLogOffset = 1000;
// The converter never changes the sample rate, but FFmpeg wants to know one.
constexpr int kInternalRate = 48000;

const AVCodec* FindDecoder(AVCodecID id) {
    // FFmpeg would pick its fixed point decoders for layers I and II, and its own Opus decoder, which differs more from BASS than
    // libopus does.
    static constexpr struct {
        AVCodecID id;
        const char* name;
    } kPreferred[] = {
        { AV_CODEC_ID_MP1, "mp1float" },
        { AV_CODEC_ID_MP2, "mp2float" },
        { AV_CODEC_ID_MP3, "mp3float" },
        { AV_CODEC_ID_OPUS, "libopus" },
    };
    for (const auto& preferred : kPreferred) {
        if (preferred.id == id) {
            const AVCodec* codec = GetFfmpeg()->avcodec_find_decoder_by_name(preferred.name);
            return codec ? codec : GetFfmpeg()->avcodec_find_decoder(id);
        }
    }
    return GetFfmpeg()->avcodec_find_decoder(id);
}

AVChannelLayout MakeLayout(int channels, uint64_t mask) {
    AVChannelLayout layout {};
    if (mask != 0) {
        layout.order = AV_CHANNEL_ORDER_NATIVE;
        layout.nb_channels = channels;
        layout.u.mask = mask;
    } else {
        GetFfmpeg()->av_channel_layout_default(&layout, channels);
    }
    return layout;
}

void DuplicateMono(float* samples, int32_t frames) {
    for (int32_t frame = frames - 1; frame >= 0; --frame) {
        samples[2 * frame] = samples[2 * frame + 1] = samples[frame];
    }
}

} // namespace

MajAudioResult CodecContext::Open(const AVCodecParameters& parameters) {
    const FfmpegLibrary& ffmpeg = *GetFfmpeg();
    const AVCodec* codec = FindDecoder(parameters.codec_id);
    if (!codec) {
        Log(MAJ_AUDIO_LOG_ERROR, "FFmpeg was built without a decoder for %s", ffmpeg.avcodec_get_name(parameters.codec_id));
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    context_.reset(ffmpeg.avcodec_alloc_context3(codec));
    packet_.reset(ffmpeg.av_packet_alloc());
    frame_.reset(ffmpeg.av_frame_alloc());
    if (!context_ || !packet_ || !frame_) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    if (ffmpeg.avcodec_parameters_to_context(context_.get(), &parameters) < 0) {
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    context_->thread_count = 1;
    context_->request_sample_fmt = AV_SAMPLE_FMT_FLT;
    context_->log_level_offset = kSilentLogOffset;
    // The timeline removes the delay of the encoder, so FFmpeg must not remove it as well.
    context_->flags2 |= AV_CODEC_FLAG2_SKIP_MANUAL;
    if (ffmpeg.avcodec_open2(context_.get(), codec, nullptr) < 0) {
        Log(MAJ_AUDIO_LOG_WARNING, "The %s decoder rejects the format of the file", codec->name);
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    return MAJ_AUDIO_OK;
}

bool CodecContext::Send(const uint8_t* data, size_t size) {
    // FFmpeg copies data that has no owner, and pads the copy.
    packet_->data = const_cast<uint8_t*>(data);
    packet_->size = static_cast<int>(size);
    const int result = size > 0 ? GetFfmpeg()->avcodec_send_packet(context_.get(), packet_.get()) : AVERROR_INVALIDDATA;
    packet_->data = nullptr;
    packet_->size = 0;
    return result >= 0;
}

const AVFrame* CodecContext::Receive() {
    return GetFfmpeg()->avcodec_receive_frame(context_.get(), frame_.get()) >= 0 ? frame_.get() : nullptr;
}

bool SampleConverter::Configure(const Source& source) {
    source_ = source;
    converter_.reset();
    const bool keeps_channels = source.channels == channels_;
    // FFmpeg would lower the volume of mono audio on two speakers. BASS plays it at full volume on both, and so does Convert.
    const bool duplicates_mono = source.channels == 1 && channels_ == 2;
    const AVChannelLayout input = MakeLayout(source.channels, source.mask);
    const AVChannelLayout output = keeps_channels || duplicates_mono ? input : MakeLayout(channels_, 0);
    SwrContext* created = nullptr;
    const auto format = static_cast<AVSampleFormat>(source.format);
    if (GetFfmpeg()->swr_alloc_set_opts2(&created, &output, AV_SAMPLE_FMT_FLT, kInternalRate, &input, format, kInternalRate, 0,
                                         nullptr) < 0) {
        return false;
    }
    converter_.reset(created);
    // Lowers the volume of a downmix as far as is needed to keep the loudest possible input from clipping.
    GetFfmpeg()->av_opt_set_double(created, "rematrix_maxval", 1.0, 0);
    if (GetFfmpeg()->swr_init(created) < 0) {
        converter_.reset();
    }
    return converter_ != nullptr;
}

bool SampleConverter::Convert(const AVFrame& frame, float* destination, int32_t frames) {
    Source source;
    source.format = frame.format;
    source.channels = frame.ch_layout.nb_channels;
    source.mask = frame.ch_layout.order == AV_CHANNEL_ORDER_NATIVE ? frame.ch_layout.u.mask : 0;
    const bool changed = source.format != source_.format || source.channels != source_.channels || source.mask != source_.mask;
    if (changed && !Configure(source)) {
        Log(MAJ_AUDIO_LOG_WARNING, "Cannot convert %d channels to %d", source.channels, channels_);
    }
    if (!converter_) {
        return false;
    }
    auto* output = reinterpret_cast<uint8_t*>(destination);
    if (GetFfmpeg()->swr_convert(converter_.get(), &output, frames, frame.extended_data, frames) != frames) {
        return false;
    }
    if (source.channels == 1 && channels_ == 2) {
        DuplicateMono(destination, frames);
    }
    return true;
}

MajAudioResult PacketDecoder::Create(const AVCodecParameters& parameters, int32_t sample_rate, int32_t channels,
                                     std::unique_ptr<PacketDecoder>* decoder) {
    std::unique_ptr<PacketDecoder> created(new (std::nothrow) PacketDecoder(sample_rate, channels));
    if (!created) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    const MajAudioResult result = created->codec_.Open(parameters);
    if (result == MAJ_AUDIO_OK) {
        *decoder = std::move(created);
    }
    return result;
}

void PacketDecoder::Decode(const uint8_t* data, size_t size, float* destination, int32_t frames) {
    int32_t written = 0;
    if (codec_.Send(data, size)) {
        const AVFrame* frame = codec_.Receive();
        while (frame) {
            const int32_t count = std::min(frame->nb_samples, frames - written);
            // Audio of another sample rate would play at the wrong speed.
            const bool fits = count > 0 && frame->sample_rate == sample_rate_;
            if (fits && converter_.Convert(*frame, destination + int64_t { written } * channels_, count)) {
                written += count;
            }
            frame = codec_.Receive();
        }
    }
    std::fill(destination + int64_t { written } * channels_, destination + int64_t { frames } * channels_, 0.0f);
}

} // namespace maj_audio
