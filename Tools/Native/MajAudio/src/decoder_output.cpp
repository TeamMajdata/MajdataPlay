#include "decoder_output.h"

#include <cstdio>
#include <utility>

#include "decoder_resampler.h"
#include "log.h"

namespace maj_audio {
namespace {

bool IsSupported(int32_t sample_rate, int32_t channels) {
    return sample_rate >= kMinimumSampleRate && sample_rate <= kMaximumSampleRate && channels >= 1 && channels <= kMaximumChannels;
}

} // namespace

MajAudioResult ResolveOutputFormat(const MajAudioTrackInfo& info, int32_t* sample_rate, int32_t* channels) {
    *sample_rate = *sample_rate == 0 ? info.sample_rate : *sample_rate;
    *channels = *channels == 0 ? info.channels : *channels;
    return IsSupported(*sample_rate, *channels) ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_ARGUMENT;
}

MajAudioResult ConvertSampleRate(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t sample_rate, int32_t channels,
                                 std::unique_ptr<Decoder>* decoder) {
    if (sample_rate != source_rate) {
        return ResamplingDecoder::Create(std::move(source), source_rate, sample_rate, channels, decoder);
    }
    *decoder = std::move(source);
    return MAJ_AUDIO_OK;
}

MajAudioResult DescribeFormat(const PacketFormat& format, MajAudioTrackInfo* info) {
    if (!IsSupported(format.sample_rate, format.channels)) {
        Log(MAJ_AUDIO_LOG_WARNING, "Audio with %d channels at %d Hz is not supported", format.channels, format.sample_rate);
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    *info = {};
    info->struct_size = sizeof(*info);
    info->sample_rate = format.sample_rate;
    info->channels = format.channels;
    const char* codec = GetFfmpeg()->avcodec_get_name(format.parameters->codec_id);
    std::snprintf(info->codec, sizeof(info->codec), "%s", codec);
    std::snprintf(info->container, sizeof(info->container), "%s", format.container.c_str());
    return MAJ_AUDIO_OK;
}

void SetLength(int64_t frames, MajAudioTrackInfo* info) {
    info->frame_count = frames;
    info->duration_seconds = static_cast<double>(frames) / info->sample_rate;
}

} // namespace maj_audio
