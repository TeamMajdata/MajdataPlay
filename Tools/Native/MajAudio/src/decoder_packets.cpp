#include "decoder_packets.h"

#include <algorithm>
#include <cstring>
#include <utility>

#include "decoder_container.h"
#include "decoder_mpeg.h"
#include "decoder_wave.h"
#include "log.h"

namespace maj_audio {
namespace {

constexpr size_t kSignatureSize = 16;
// How far the headers of a file are followed. Pictures and other large parts normally come later.
constexpr size_t kMaximumHeaders = 65536;

bool HasText(const uint8_t* data, const char* text) {
    return std::memcmp(data, text, 4) == 0;
}

bool IsMp4(const uint8_t* data) {
    static const char* const kAtoms[] = { "ftyp", "moov", "mdat", "free", "skip", "wide", "styp" };
    return std::any_of(std::begin(kAtoms), std::end(kAtoms), [data](const char* atom) { return HasText(data + 4, atom); });
}

// The name of the FFmpeg demuxer for the content, or null for MPEG audio and for unknown content. Asking FFmpeg itself would
// allow formats that open other files or addresses.
const char* DetectContainer(const uint8_t* data, size_t size) {
    static const uint8_t kWave64[] = { 'r', 'i', 'f', 'f', 0x2E, 0x91, 0xCF, 0x11 };
    static const uint8_t kMatroska[] = { 0x1A, 0x45, 0xDF, 0xA3 };
    if (size < kSignatureSize) {
        return nullptr;
    }
    if (HasText(data, "OggS")) {
        return "ogg";
    }
    if (HasText(data, "fLaC")) {
        return "flac";
    }
    if ((HasText(data, "RIFF") || HasText(data, "RF64") || HasText(data, "BW64")) && HasText(data + 8, "WAVE")) {
        return "wav";
    }
    if (std::memcmp(data, kWave64, sizeof(kWave64)) == 0) {
        return "w64";
    }
    if (HasText(data, "FORM") && (HasText(data + 8, "AIFF") || HasText(data + 8, "AIFC"))) {
        return "aiff";
    }
    if (HasText(data, "caff")) {
        return "caf";
    }
    if (IsMp4(data)) {
        return "mov";
    }
    if (std::memcmp(data, kMatroska, sizeof(kMatroska)) == 0) {
        return "matroska";
    }
    // Both layer bits of an MPEG audio header are zero in ADTS.
    if (data[0] == 0xFF && (data[1] & 0xF6) == 0xF0) {
        return "aac";
    }
    if (data[0] == 0x56 && (data[1] & 0xE0) == 0xE0) {
        return "loas";
    }
    return nullptr;
}

uint32_t ReadBig(const uint8_t* data) {
    return uint32_t { data[0] } << 24 | uint32_t { data[1] } << 16 | uint32_t { data[2] } << 8 | data[3];
}

// Many MP4 files have the index of their packets at the end. A download cannot play before it arrives, and FFmpeg would read all of
// the audio in search of it.
bool HasIndexAtEnd(Input* input) {
    size_t offset = 0;
    while (offset < kMaximumHeaders) {
        size_t available = 0;
        const uint8_t* data = input->Peek(offset + 8, &available);
        if (available < offset + 8 || HasText(data + offset + 4, "moov")) {
            return false;
        }
        if (HasText(data + offset + 4, "mdat")) {
            return true;
        }
        offset += std::max<size_t>(8, ReadBig(data + offset));
    }
    return false;
}

} // namespace

bool PacketReader::Next(Packet* packet) {
    // Any packet can go as long as the packets behind it can absorb the padding at the end of the file.
    while (!ended_ && (waiting_.empty() || waiting_frames_ - waiting_.front().audible < end_trim_)) {
        Packet next;
        if (!ReadPacket(&next)) {
            ended_ = true;
            TrimEnd();
            break;
        }
        const int32_t end = next.audible;
        next.lead = static_cast<int32_t>(std::min<int64_t>(start_trim_, next.frames));
        next.audible = std::max(0, end - next.lead);
        start_trim_ -= next.lead;
        waiting_frames_ += next.audible;
        waiting_.push_back(std::move(next));
    }
    if (waiting_.empty()) {
        return false;
    }
    *packet = std::move(waiting_.front());
    waiting_.pop_front();
    waiting_frames_ -= packet->audible;
    return true;
}

void PacketReader::TrimEnd() {
    for (auto packet = waiting_.rbegin(); packet != waiting_.rend() && end_trim_ > 0; ++packet) {
        const auto removed = static_cast<int32_t>(std::min<int64_t>(end_trim_, packet->audible));
        packet->audible -= removed;
        waiting_frames_ -= removed;
        end_trim_ -= removed;
    }
}

MajAudioResult OpenPackets(Input* input, std::unique_ptr<PacketReader>* reader) {
    if (!GetFfmpeg()) {
        return MAJ_AUDIO_ERROR_CODEC_LIBRARY;
    }
    SkipId3Tags(input);
    size_t available = 0;
    const uint8_t* data = input->Peek(kSignatureSize, &available);
    const char* container = DetectContainer(data, available);
    if (!container) {
        return OpenMpegAudio(input, "mpeg", reader);
    }
    if (std::strcmp(container, "wav") == 0 && HasText(data, "RIFF")) {
        return OpenWave(input, reader);
    }
    if (std::strcmp(container, "mov") == 0 && !input->CanSeek() && HasIndexAtEnd(input)) {
        Log(MAJ_AUDIO_LOG_WARNING, "This MP4 file has its index at the end, so it cannot play while it downloads");
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    return OpenContainer(input, container, reader);
}

} // namespace maj_audio
