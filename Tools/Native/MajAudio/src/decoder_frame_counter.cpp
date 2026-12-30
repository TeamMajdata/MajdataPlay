#include "decoder_frame_counter.h"

#include "decoder_mpeg.h"

namespace maj_audio {
namespace {

// Lets no damaged packet make up more than some seconds.
constexpr int32_t kMaximumFrames = 1 << 20;

// RFC 6716, section 3.1.
int32_t CountOpus(const uint8_t* data, size_t size) {
    constexpr int32_t kMaximumOpusFrames = 5760;
    if (size < 1) {
        return 0;
    }
    const int configuration = data[0] >> 3;
    int32_t length = 0;
    if (configuration < 12) {
        static constexpr int32_t kSilkLengths[] = { 480, 960, 1920, 2880 };
        length = kSilkLengths[configuration & 3];
    } else if (configuration < 16) {
        length = configuration & 1 ? 960 : 480;
    } else {
        length = 120 << (configuration & 3);
    }
    const int code = data[0] & 3;
    int32_t count = code == 0 ? 1 : 2;
    if (code == 3) {
        count = size > 1 ? data[1] & 0x3F : 0;
    }
    return length * count <= kMaximumOpusFrames ? length * count : 0;
}

// RFC 9639, section 9.1.
int32_t CountFlac(const uint8_t* data, size_t size) {
    constexpr size_t kNumberOffset = 4;
    constexpr size_t kLongestHeader = 13;
    if (size < kLongestHeader || data[0] != 0xFF || (data[1] & 0xFC) != 0xF8) {
        return 0;
    }
    const int code = data[2] >> 4;
    if (code == 1) {
        return 192;
    }
    if (code >= 2 && code <= 5) {
        return 576 << (code - 2);
    }
    if (code >= 8) {
        return 256 << (code - 8);
    }
    // The length follows the frame number, which is coded like a character of UTF-8.
    size_t offset = kNumberOffset + 1;
    while (offset < kNumberOffset + 7 && (data[offset] & 0xC0) == 0x80) {
        ++offset;
    }
    if (code == 6) {
        return data[offset] + 1;
    }
    return code == 7 ? (data[offset] << 8 | data[offset + 1]) + 1 : 0;
}

// The last packet of a file states its length, the others have the one from the extradata, which holds an "alac" atom.
int32_t CountAlac(const uint8_t* data, size_t size, const AVCodecParameters& parameters) {
    constexpr int kExtradataSize = 36;
    constexpr size_t kShortestPacket = 7;
    if (size < kShortestPacket || parameters.extradata_size < kExtradataSize) {
        return 0;
    }
    const uint8_t* length = parameters.extradata + 12;
    const bool has_length = data[2] & 0x10;
    if (!has_length) {
        return length[0] || length[1] ? 0 : length[2] << 8 | length[3];
    }
    // 32 bits, which start with the last bit of the third byte.
    const uint32_t high = uint32_t { data[2] } << 24 | uint32_t { data[3] } << 16 | uint32_t { data[4] } << 8 | data[5];
    const uint32_t frames = high << 7 | data[6] >> 1;
    return frames <= static_cast<uint32_t>(kMaximumFrames) ? static_cast<int32_t>(frames) : 0;
}

int32_t CountMpeg(const uint8_t* data, size_t size) {
    MpegHeader header;
    return size >= kMpegHeaderSize && ParseMpegHeader(data, &header) ? header.frames : 0;
}

} // namespace

bool HasIndependentBlocks(AVCodecID codec) {
    const bool is_pcm = codec >= AV_CODEC_ID_FIRST_AUDIO && codec < AV_CODEC_ID_ADPCM_IMA_QT;
    return is_pcm || codec == AV_CODEC_ID_ADPCM_MS || codec == AV_CODEC_ID_ADPCM_IMA_WAV;
}

bool IsSupportedCodec(AVCodecID codec) {
    switch (codec) {
        case AV_CODEC_ID_MP1:
        case AV_CODEC_ID_MP2:
        case AV_CODEC_ID_MP3:
        case AV_CODEC_ID_AAC:
        case AV_CODEC_ID_AAC_LATM:
        case AV_CODEC_ID_VORBIS:
        case AV_CODEC_ID_OPUS:
        case AV_CODEC_ID_FLAC:
        case AV_CODEC_ID_ALAC:
            return true;
        default:
            return HasIndependentBlocks(codec);
    }
}

MajAudioResult FrameCounter::Open(const AVCodecParameters& parameters, int32_t packet_length) {
    packet_length_ = packet_length;
    parameters_ = CopyParameters(parameters);
    if (!parameters_) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    if (parameters.codec_id == AV_CODEC_ID_VORBIS) {
        vorbis_.reset(GetFfmpeg()->av_vorbis_parse_init(parameters.extradata, parameters.extradata_size));
        return vorbis_ ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_FORMAT;
    }
    return MAJ_AUDIO_OK;
}

int32_t FrameCounter::Count(const uint8_t* data, size_t size) {
    int32_t frames = 0;
    switch (parameters_->codec_id) {
        case AV_CODEC_ID_MP1:
        case AV_CODEC_ID_MP2:
        case AV_CODEC_ID_MP3:
            frames = CountMpeg(data, size);
            break;
        case AV_CODEC_ID_VORBIS:
            frames = GetFfmpeg()->av_vorbis_parse_frame(vorbis_.get(), data, static_cast<int>(size));
            break;
        case AV_CODEC_ID_OPUS:
            frames = CountOpus(data, size);
            break;
        case AV_CODEC_ID_FLAC:
            frames = CountFlac(data, size);
            break;
        case AV_CODEC_ID_AAC:
        case AV_CODEC_ID_AAC_LATM:
            frames = packet_length_;
            break;
        case AV_CODEC_ID_ALAC:
            frames = CountAlac(data, size, *parameters_);
            break;
        default:
            frames = GetFfmpeg()->av_get_audio_frame_duration2(parameters_.get(), static_cast<int>(size));
            break;
    }
    return frames > 0 && frames <= kMaximumFrames ? frames : 0;
}

} // namespace maj_audio
