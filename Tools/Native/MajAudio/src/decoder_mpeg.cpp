#include "decoder_mpeg.h"

#include <algorithm>
#include <cstring>
#include <utility>

#include "log.h"

namespace maj_audio {
namespace {

constexpr int64_t kMaximumGarbage = 65536;

constexpr int kBitRates[2][3][15] = {
    { { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 },
      { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 },
      { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 } },
    { { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 },
      { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 },
      { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 } },
};
constexpr int32_t kSampleRates[3] = { 44100, 48000, 32000 };

uint32_t ReadBig(const uint8_t* data, int size) {
    uint32_t value = 0;
    for (int i = 0; i < size; ++i) {
        value = value << 8 | data[i];
    }
    return value;
}

// BASS stops at a frame that differs in any of these from the first one, so later frames of another format do not count.
bool SameFormat(const MpegHeader& first, const MpegHeader& second) {
    return first.version == second.version && first.layer == second.layer && first.sample_rate == second.sample_rate &&
           first.channels == second.channels;
}

// What the first frame of a layer III file can say about the whole file.
struct FileTag {
    // The frame holds only the tag, no audio.
    bool replaces_audio = false;
    int64_t frame_count = 0;
    int64_t byte_count = 0;
    bool has_delays = false;
    int32_t encoder_delay = 0;
    int32_t padding = 0;
};

FileTag ParseXingTag(const uint8_t* data, const uint8_t* end) {
    constexpr uint32_t kHasFrames = 1;
    constexpr uint32_t kHasBytes = 2;
    constexpr uint32_t kHasSeekTable = 4;
    constexpr uint32_t kHasQuality = 8;
    constexpr size_t kSeekTableSize = 100;
    // The encoder's name is followed by other fields, and at this offset from its start by two numbers of 12 bits.
    constexpr size_t kDelaysOffset = 21;
    FileTag tag;
    tag.replaces_audio = true;
    if (end - data < 8) {
        return tag;
    }
    const uint32_t flags = ReadBig(data + 4, 4);
    data += 8;
    if (flags & kHasFrames && end - data >= 4) {
        tag.frame_count = ReadBig(data, 4);
        data += 4;
    }
    if (flags & kHasBytes && end - data >= 4) {
        tag.byte_count = ReadBig(data, 4);
        data += 4;
    }
    const size_t skipped = (flags & kHasSeekTable ? kSeekTableSize : 0) + (flags & kHasQuality ? 4 : 0);
    if (static_cast<size_t>(end - data) < skipped + kDelaysOffset + 3) {
        return tag;
    }
    data += skipped;
    // Any encoder counts, not only LAME.
    tag.has_delays = data[0] != 0;
    const uint32_t delays = ReadBig(data + kDelaysOffset, 3);
    tag.encoder_delay = static_cast<int32_t>(delays >> 12);
    tag.padding = static_cast<int32_t>(delays & 0xFFF);
    return tag;
}

FileTag ParseFileTag(const uint8_t* data, const MpegHeader& header) {
    constexpr size_t kFraunhoferOffset = kMpegHeaderSize + 32;
    const uint8_t* const end = data + header.size;
    const size_t offset = kMpegHeaderSize + header.side_information;
    if (header.layer == 3 && header.size >= offset + 4 &&
        (std::memcmp(data + offset, "Xing", 4) == 0 || std::memcmp(data + offset, "Info", 4) == 0)) {
        return ParseXingTag(data + offset, end);
    }
    FileTag tag;
    if (header.layer == 3 && header.size >= kFraunhoferOffset + 8 && std::memcmp(data + kFraunhoferOffset, "VBRI", 4) == 0) {
        tag.encoder_delay = static_cast<int32_t>(ReadBig(data + kFraunhoferOffset + 6, 2));
    }
    return tag;
}

class MpegReader : public PacketReader {
public:
    explicit MpegReader(Input* input) : input_(input) {}
    MajAudioResult Open(const char* container);

protected:
    bool ReadPacket(Packet* packet) override;

private:
    bool FindFirstFrame();
    bool IsConfirmed(const MpegHeader& header);
    void ApplyFileTag();

    Input* const input_;
    MpegHeader first_;
    // The next frame is expected exactly at the current position.
    bool in_sync_ = true;
};

MajAudioResult MpegReader::Open(const char* container) {
    if (!FindFirstFrame()) {
        Log(MAJ_AUDIO_LOG_WARNING, "The content is no known audio format");
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    static const AVCodecID kCodecs[] = { AV_CODEC_ID_MP1, AV_CODEC_ID_MP2, AV_CODEC_ID_MP3 };
    format_.parameters.reset(GetFfmpeg()->avcodec_parameters_alloc());
    if (!format_.parameters) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    format_.parameters->codec_type = AVMEDIA_TYPE_AUDIO;
    format_.parameters->codec_id = kCodecs[first_.layer - 1];
    format_.parameters->sample_rate = first_.sample_rate;
    GetFfmpeg()->av_channel_layout_default(&format_.parameters->ch_layout, first_.channels);
    format_.sample_rate = first_.sample_rate;
    format_.channels = first_.channels;
    format_.container = container;
    if (first_.layer == 3) {
        ApplyFileTag();
    }
    return MAJ_AUDIO_OK;
}

bool MpegReader::FindFirstFrame() {
    for (int64_t skipped = 0; skipped < kMaximumGarbage; ++skipped) {
        size_t available = 0;
        const uint8_t* data = input_->Peek(kMpegHeaderSize, &available);
        if (available < kMpegHeaderSize) {
            return false;
        }
        if (ParseMpegHeader(data, &first_)) {
            input_->Peek(first_.size + 1, &available);
            const bool is_whole_file = skipped == 0 && available == first_.size;
            if (is_whole_file || IsConfirmed(first_)) {
                return true;
            }
        }
        input_->Skip(1);
    }
    return false;
}

// The bits of a header also occur by chance, so a frame whose place is unknown needs another one right behind it.
bool MpegReader::IsConfirmed(const MpegHeader& header) {
    size_t available = 0;
    const uint8_t* data = input_->Peek(header.size + kMpegHeaderSize, &available);
    MpegHeader next;
    return available >= header.size + kMpegHeaderSize && ParseMpegHeader(data + header.size, &next) && SameFormat(header, next);
}

// The rules of BASS 2.4.18 on macOS and Linux and of 2.4.17 on Windows, which agree. Measured as offsets into everything that the
// codec returns:
//   without a tag         starts at 529, plays to the end                       (all bundled sounds)
//   LAME, 576 and 1009    starts at 1105, ends 480 early                        (delay + 529 and padding - 529)
//   0 and 1000            starts at 529, ends 471 early
//   576 and 100           starts at 1105, plays to the end
//   VBRI, delay 1160      starts at 1160 counted from the VBRI frame, which plays as silence
// The count of frames in the tag has no influence. When the count of bytes differs by more than one percent from the size of the
// file, the file was cut or joined, and BASS ignores the delays: it uses them with 836 of 100727 bytes missing and ignores them
// with 1254 bytes missing.
void MpegReader::ApplyFileTag() {
    size_t available = 0;
    const uint8_t* data = input_->Peek(first_.size, &available);
    const FileTag tag = available >= first_.size ? ParseFileTag(data, first_) : FileTag {};
    const int64_t bytes = input_->size() - input_->position();
    const int64_t difference = std::abs(tag.byte_count - bytes);
    const bool is_complete = tag.byte_count == 0 || input_->size() == 0 || difference <= bytes / 100;
    if (!tag.replaces_audio) {
        start_trim_ = std::max(kLayer3DecoderDelay, tag.encoder_delay);
        return;
    }
    input_->Skip(first_.size);
    start_trim_ = kLayer3DecoderDelay;
    if (tag.has_delays && is_complete) {
        start_trim_ += tag.encoder_delay;
        end_trim_ = std::max(0, tag.padding - kLayer3DecoderDelay);
    }
    format_.declared_frames = std::max<int64_t>(0, tag.frame_count * first_.frames - start_trim_ - end_trim_);
}

bool MpegReader::ReadPacket(Packet* packet) {
    for (;;) {
        size_t available = 0;
        const uint8_t* data = input_->Peek(kMpegHeaderSize, &available);
        if (available < kMpegHeaderSize) {
            return false;
        }
        MpegHeader header;
        if (ParseMpegHeader(data, &header) && SameFormat(first_, header) && (in_sync_ || IsConfirmed(header))) {
            data = input_->Peek(header.size, &available);
            const size_t size = std::min(available, header.size);
            packet->data.assign(data, data + size);
            packet->frames = header.frames;
            packet->audible = header.frames;
            input_->Skip(size);
            in_sync_ = true;
            return true;
        }
        if (in_sync_) {
            // Joined files have a tag here.
            in_sync_ = false;
            const int64_t position = input_->position();
            SkipId3Tags(input_);
            if (input_->position() != position) {
                continue;
            }
        }
        input_->Skip(1);
    }
}

} // namespace

bool ParseMpegHeader(const uint8_t* data, MpegHeader* header) {
    const int version_bits = data[1] >> 3 & 3;
    const int layer_bits = data[1] >> 1 & 3;
    const int bit_rate_index = data[2] >> 4;
    const int sample_rate_index = data[2] >> 2 & 3;
    const bool has_sync = data[0] == 0xFF && (data[1] & 0xE0) == 0xE0;
    const bool has_bit_rate = bit_rate_index != 0 && bit_rate_index != 15;
    if (!has_sync || version_bits == 1 || layer_bits == 0 || !has_bit_rate || sample_rate_index == 3) {
        return false;
    }
    header->version = version_bits == 3 ? 1 : version_bits == 2 ? 2 : 3;
    header->layer = 4 - layer_bits;
    header->sample_rate = kSampleRates[sample_rate_index] >> (header->version - 1);
    header->channels = data[3] >> 6 == 3 ? 1 : 2;
    const bool low_rate = header->version != 1;
    const int bit_rate = kBitRates[low_rate ? 1 : 0][header->layer - 1][bit_rate_index] * 1000;
    const int padding = data[2] >> 1 & 1;
    if (header->layer == 1) {
        header->frames = 384;
        header->size = static_cast<size_t>((12 * bit_rate / header->sample_rate + padding) * 4);
    } else {
        header->frames = header->layer == 3 && low_rate ? 576 : 1152;
        header->size = static_cast<size_t>(header->frames / 8 * bit_rate / header->sample_rate + padding);
    }
    const bool mono = header->channels == 1;
    header->side_information = low_rate ? (mono ? 9 : 17) : (mono ? 17 : 32);
    return true;
}

MajAudioResult OpenMpegAudio(Input* input, const char* container, std::unique_ptr<PacketReader>* reader) {
    auto created = std::make_unique<MpegReader>(input);
    const MajAudioResult result = created->Open(container);
    if (result == MAJ_AUDIO_OK) {
        *reader = std::move(created);
    }
    return result;
}

} // namespace maj_audio
