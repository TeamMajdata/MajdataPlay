#include "decoder_wave.h"

#include <algorithm>
#include <bitset>
#include <cstring>
#include <utility>

#include "decoder_container.h"
#include "decoder_mpeg.h"

namespace maj_audio {
namespace {

constexpr const char* kContainer = "wav";
// Files with more in front of the audio, such as pictures, are left to FFmpeg.
constexpr size_t kMaximumHeaders = 65536;
constexpr size_t kChunkHeader = 8;
constexpr size_t kPlainFormatSize = 16;
constexpr size_t kExtensibleFormatSize = 40;
constexpr int32_t kPacketFrames = 1024;

constexpr uint32_t kPcmTag = 0x0001;
constexpr uint32_t kFloatTag = 0x0003;
constexpr uint32_t kMpegTag = 0x0050;
constexpr uint32_t kLayer3Tag = 0x0055;
constexpr uint32_t kExtensibleTag = 0xFFFE;

struct WaveHeader {
    uint32_t tag = 0;
    uint32_t channels = 0;
    uint32_t sample_rate = 0;
    uint32_t block_size = 0;
    uint32_t bits = 0;
    // The positions of the speakers, zero when they are unknown.
    uint32_t mask = 0;
    size_t data_offset = 0;
    uint32_t data_size = 0;
};

uint32_t ReadLittle(const uint8_t* data, int size) {
    uint32_t value = 0;
    for (int i = size - 1; i >= 0; --i) {
        value = value << 8 | data[i];
    }
    return value;
}

void ParseFormat(const uint8_t* data, size_t size, WaveHeader* header) {
    header->tag = ReadLittle(data, 2);
    header->channels = ReadLittle(data + 2, 2);
    header->sample_rate = ReadLittle(data + 4, 4);
    header->block_size = ReadLittle(data + 12, 2);
    header->bits = ReadLittle(data + 14, 2);
    if (header->tag == kExtensibleTag && size >= kExtensibleFormatSize) {
        header->mask = ReadLittle(data + 20, 4);
        header->tag = ReadLittle(data + 24, 2);
    }
}

// Reads up to the start of the audio and consumes nothing. Returns false when the header is damaged or too long.
bool ParseHeader(Input* input, WaveHeader* header) {
    constexpr size_t kFirstChunk = 12;
    size_t offset = kFirstChunk;
    while (offset < kMaximumHeaders) {
        size_t available = 0;
        const uint8_t* chunk = input->Peek(offset + kChunkHeader, &available) + offset;
        if (available < offset + kChunkHeader) {
            return false;
        }
        const size_t size = ReadLittle(chunk + 4, 4);
        if (std::memcmp(chunk, "data", 4) == 0) {
            header->data_offset = offset + kChunkHeader;
            header->data_size = static_cast<uint32_t>(size);
            return header->tag != 0;
        }
        if (std::memcmp(chunk, "fmt ", 4) == 0) {
            const size_t wanted = std::min(size, kExtensibleFormatSize);
            chunk = input->Peek(offset + kChunkHeader + wanted, &available) + offset;
            if (wanted < kPlainFormatSize || available < offset + kChunkHeader + wanted) {
                return false;
            }
            ParseFormat(chunk + kChunkHeader, wanted, header);
        }
        offset += kChunkHeader + size + (size & 1);
    }
    return false;
}

// Returns no codec for packed or padded samples and for everything that is not PCM.
AVCodecID FindPcmCodec(const WaveHeader& header) {
    if (header.channels == 0 || header.block_size * 8 != header.channels * header.bits) {
        return AV_CODEC_ID_NONE;
    }
    if (header.tag == kFloatTag) {
        return header.bits == 32 ? AV_CODEC_ID_PCM_F32LE : header.bits == 64 ? AV_CODEC_ID_PCM_F64LE : AV_CODEC_ID_NONE;
    }
    if (header.tag != kPcmTag) {
        return AV_CODEC_ID_NONE;
    }
    switch (header.bits) {
        case 8:
            return AV_CODEC_ID_PCM_U8;
        case 16:
            return AV_CODEC_ID_PCM_S16LE;
        case 24:
            return AV_CODEC_ID_PCM_S24LE;
        case 32:
            return AV_CODEC_ID_PCM_S32LE;
        default:
            return AV_CODEC_ID_NONE;
    }
}

class PcmReader : public PacketReader {
public:
    explicit PcmReader(Input* input) : input_(input) {}
    MajAudioResult Open(const WaveHeader& header, AVCodecID codec);

protected:
    bool ReadPacket(Packet* packet) override;

private:
    Input* const input_;
    size_t block_size_ = 0;
    size_t bytes_left_ = 0;
};

MajAudioResult PcmReader::Open(const WaveHeader& header, AVCodecID codec) {
    format_.parameters.reset(GetFfmpeg()->avcodec_parameters_alloc());
    if (!format_.parameters) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    const auto channels = static_cast<int32_t>(header.channels);
    AVCodecParameters& parameters = *format_.parameters;
    parameters.codec_type = AVMEDIA_TYPE_AUDIO;
    parameters.codec_id = codec;
    parameters.sample_rate = static_cast<int>(std::min<uint32_t>(header.sample_rate, INT32_MAX));
    parameters.bits_per_coded_sample = static_cast<int>(header.bits);
    parameters.block_align = static_cast<int>(header.block_size);
    if (std::bitset<32>(header.mask).count() == header.channels) {
        parameters.ch_layout.order = AV_CHANNEL_ORDER_NATIVE;
        parameters.ch_layout.nb_channels = channels;
        parameters.ch_layout.u.mask = header.mask;
    } else {
        GetFfmpeg()->av_channel_layout_default(&parameters.ch_layout, channels);
    }
    format_.sample_rate = parameters.sample_rate;
    format_.channels = channels;
    format_.container = kContainer;
    block_size_ = header.block_size;
    // Recorders that were stopped the hard way leave zero or a number that is too large. The size of the whole file in front of it
    // is wrong even more often, and nobody needs it.
    bytes_left_ = header.data_size == 0 ? SIZE_MAX : header.data_size;
    input_->Skip(header.data_offset);
    int64_t bytes = header.data_size;
    if (input_->size() > 0) {
        const int64_t rest = std::max<int64_t>(0, input_->size() - input_->position());
        bytes = bytes == 0 ? rest : std::min(bytes, rest);
    }
    // The largest numbers stand for an unknown size.
    format_.declared_frames = bytes < INT32_MAX ? bytes / static_cast<int64_t>(block_size_) : 0;
    return MAJ_AUDIO_OK;
}

bool PcmReader::ReadPacket(Packet* packet) {
    const size_t wanted = std::min(bytes_left_, kPacketFrames * block_size_);
    size_t available = 0;
    const uint8_t* data = input_->Peek(wanted, &available);
    const size_t frames = std::min(wanted, available) / block_size_;
    const size_t size = frames * block_size_;
    if (frames == 0) {
        return false;
    }
    packet->data.assign(data, data + size);
    packet->frames = static_cast<int32_t>(frames);
    packet->audible = packet->frames;
    input_->Skip(size);
    bytes_left_ -= size;
    return true;
}

} // namespace

MajAudioResult OpenWave(Input* input, std::unique_ptr<PacketReader>* reader) {
    WaveHeader header;
    if (!ParseHeader(input, &header)) {
        return OpenContainer(input, kContainer, reader);
    }
    if (header.tag == kMpegTag || header.tag == kLayer3Tag) {
        // BASS treats the content like an MP3 file, with the same tags and delays.
        input->Skip(header.data_offset);
        return OpenMpegAudio(input, kContainer, reader);
    }
    const AVCodecID codec = FindPcmCodec(header);
    if (codec == AV_CODEC_ID_NONE) {
        return OpenContainer(input, kContainer, reader);
    }
    auto created = std::make_unique<PcmReader>(input);
    const MajAudioResult result = created->Open(header, codec);
    if (result == MAJ_AUDIO_OK) {
        *reader = std::move(created);
    }
    return result;
}

} // namespace maj_audio
