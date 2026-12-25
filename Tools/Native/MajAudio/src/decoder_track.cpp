#include "decoder_track.h"

#include <algorithm>
#include <utility>

#include "decoder_frame_counter.h"
#include "decoder_output.h"
#include "log.h"

namespace maj_audio {
namespace {

constexpr size_t kNoPacket = ~size_t { 0 };
// No valid file is larger after the removal of its container. A damaged index may refer to the same bytes over and over again.
constexpr size_t kMaximumOverhead = 65536;

// Layer III frames may start with the unused space of earlier ones, up to this many bytes back.
constexpr size_t kReservoirBytes = 511;
// The header, the checksum and the side information, which do not belong to that space.
constexpr size_t kLayer3Overhead = 38;

// Some codecs never return to the same state after a seek. The restarts make up for that, and cost a fifth of the decoding time.
constexpr double kRestartSeconds = 2.0;
// Opus is then within -93 dB of a decoder that never restarted (measured from 16 to 160 kbit/s), and equal to it after 0.8 seconds.
constexpr double kRestartHistorySeconds = 0.4;
// AAC only needs its overlapping windows and envelopes back. Its noise is random by design and differs in any case.
constexpr double kAacHistorySeconds = 0.2;
// HE-AAC repeats the header of its high band only every half second or so, and has no high band until then: the first two seconds
// after a restart lost 30 dB there. The packets at the start of the file have the header, so a new decoder gets them first.
constexpr size_t kAacPrimerPackets = 8;

} // namespace

MajAudioResult PacketTrack::Load(const void* data, size_t size) {
    MemoryInput input(data, size);
    std::unique_ptr<PacketReader> reader;
    MajAudioResult result = OpenPackets(&input, &reader);
    if (result == MAJ_AUDIO_OK) {
        result = DescribeFormat(reader->format(), &info_);
    }
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    streams_.push_back({ 0, CopyParameters(*reader->format().parameters) });
    data_.reserve(size);
    Packet packet;
    while (packets_.size() <= size && data_.size() <= size + kMaximumOverhead && reader->Next(&packet)) {
        Append(&packet);
    }
    const auto is_missing = [](const TrackStream& stream) { return !stream.parameters; };
    if (std::any_of(streams_.begin(), streams_.end(), is_missing)) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    // Lost packets do not count when no audio follows.
    while (!packets_.empty() && packets_.back().audible == 0) {
        packets_.pop_back();
    }
    if (packets_.empty()) {
        Log(MAJ_AUDIO_LOG_WARNING, "The %s file has no audio", info_.container);
        return MAJ_AUDIO_ERROR_FORMAT;
    }
    SetLength(packets_.back().end(), &info_);
    data_.shrink_to_fit();
    packets_.shrink_to_fit();
    ChooseRestarts();
    return MAJ_AUDIO_OK;
}

void PacketTrack::Append(Packet* packet) {
    if (packet->parameters) {
        streams_.push_back({ packets_.size(), std::move(packet->parameters) });
    }
    end_ += packet->gap;
    TrackPacket entry;
    entry.position = end_;
    entry.offset = data_.size();
    entry.size = packet->data.size();
    entry.frames = packet->frames;
    entry.lead = packet->lead;
    entry.audible = packet->audible;
    data_.insert(data_.end(), packet->data.begin(), packet->data.end());
    packets_.push_back(entry);
    end_ += packet->audible;
}

void PacketTrack::ChooseRestarts() {
    const AVCodecID codec = streams_.front().parameters->codec_id;
    if (HasIndependentBlocks(codec) || codec == AV_CODEC_ID_FLAC || codec == AV_CODEC_ID_ALAC) {
        return;
    }
    if (codec == AV_CODEC_ID_VORBIS || codec == AV_CODEC_ID_MP1 || codec == AV_CODEC_ID_MP2) {
        history_packets_ = 1;
        return;
    }
    if (codec == AV_CODEC_ID_MP3) {
        history_packets_ = 1;
        history_bytes_ = kReservoirBytes;
        return;
    }
    const bool is_aac = codec == AV_CODEC_ID_AAC || codec == AV_CODEC_ID_AAC_LATM;
    const double packets_per_second = static_cast<double>(packets_.size()) / info_.duration_seconds;
    restart_interval_ = static_cast<size_t>(kRestartSeconds * packets_per_second) + 1;
    history_packets_ = static_cast<size_t>((is_aac ? kAacHistorySeconds : kRestartHistorySeconds) * packets_per_second) + 1;
    primer_packets_ = is_aac ? kAacPrimerPackets : 0;
}

const TrackStream& PacketTrack::StreamOf(size_t packet) const {
    const auto is_behind = [](size_t value, const TrackStream& stream) { return value < stream.first_packet; };
    return *std::prev(std::upper_bound(streams_.begin(), streams_.end(), packet, is_behind));
}

bool PacketTrack::IsRestart(size_t packet) const {
    const size_t index = packet - StreamOf(packet).first_packet;
    return index == 0 || (restart_interval_ > 0 && index % restart_interval_ == 0);
}

size_t PacketTrack::RestartPoint(size_t packet) const {
    const size_t start = StreamOf(packet).first_packet;
    size_t index = packet - start;
    if (restart_interval_ > 0) {
        index -= index % restart_interval_;
    }
    index -= std::min(index, history_packets_);
    for (size_t bytes = 0; index > 0 && bytes < history_bytes_; --index) {
        const size_t size = packets_[start + index - 1].size;
        bytes += size - std::min(size, kLayer3Overhead);
    }
    return start + index;
}

MajAudioResult PacketTrack::CreateDecoder(int32_t sample_rate, int32_t channels, std::unique_ptr<Decoder>* decoder) {
    const MajAudioResult result = ResolveOutputFormat(info_, &sample_rate, &channels);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    auto source = std::make_unique<TrackDecoder>(shared_from_this(), channels);
    return ConvertSampleRate(std::move(source), info_.sample_rate, sample_rate, channels, decoder);
}

TrackDecoder::TrackDecoder(std::shared_ptr<const PacketTrack> track, int32_t channels)
    : track_(std::move(track)), channels_(channels), decoded_packet_(kNoPacket) {}

int32_t TrackDecoder::Read(float* destination, int32_t frames) {
    const std::vector<TrackPacket>& packets = track_->packets();
    int32_t written = 0;
    while (written < frames) {
        while (packet_ < packets.size() && packets[packet_].end() <= position_) {
            ++packet_;
        }
        if (packet_ == packets.size()) {
            break;
        }
        const TrackPacket& packet = packets[packet_];
        float* const output = destination + int64_t { written } * channels_;
        const int64_t gap = std::max<int64_t>(0, packet.position - position_);
        const int64_t available = gap > 0 ? gap : packet.end() - position_;
        const auto count = static_cast<int32_t>(std::min<int64_t>(frames - written, available));
        if (gap > 0) {
            std::fill_n(output, int64_t { count } * channels_, 0.0f);
        } else {
            const MajAudioResult result = Decode(packet_);
            if (result != MAJ_AUDIO_OK) {
                return result;
            }
            const int64_t offset = packet.lead + position_ - packet.position;
            std::copy_n(samples_.data() + offset * channels_, int64_t { count } * channels_, output);
        }
        position_ += count;
        written += count;
    }
    return written;
}

MajAudioResult TrackDecoder::Seek(int64_t frame) {
    const std::vector<TrackPacket>& packets = track_->packets();
    position_ = std::clamp<int64_t>(frame, 0, track_->info().frame_count);
    const auto is_before = [](int64_t position, const TrackPacket& packet) { return position < packet.end(); };
    packet_ = static_cast<size_t>(std::upper_bound(packets.begin(), packets.end(), position_, is_before) - packets.begin());
    return MAJ_AUDIO_OK;
}

// Fills the samples with those of a packet.
MajAudioResult TrackDecoder::Decode(size_t index) {
    if (index == decoded_packet_) {
        return MAJ_AUDIO_OK;
    }
    if (index != next_packet_ || track_->IsRestart(index)) {
        const MajAudioResult result = Restart(index);
        if (result != MAJ_AUDIO_OK) {
            return result;
        }
    }
    DecodePacket(index);
    decoded_packet_ = index;
    next_packet_ = index + 1;
    return MAJ_AUDIO_OK;
}

// Brings a new codec into the state in which it expects a packet.
MajAudioResult TrackDecoder::Restart(size_t index) {
    decoded_packet_ = kNoPacket;
    next_packet_ = kNoPacket;
    const TrackStream& stream = track_->StreamOf(index);
    const MajAudioResult result = PacketDecoder::Create(*stream.parameters, track_->info().sample_rate, channels_, &codec_);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    const size_t start = track_->RestartPoint(index);
    for (size_t i = stream.first_packet; i < std::min(start, stream.first_packet + track_->primer_packets()); ++i) {
        DecodePacket(i);
    }
    for (size_t i = start; i < index; ++i) {
        DecodePacket(i);
    }
    return MAJ_AUDIO_OK;
}

void TrackDecoder::DecodePacket(size_t index) {
    const TrackPacket& packet = track_->packets()[index];
    samples_.resize(static_cast<size_t>(packet.frames) * static_cast<size_t>(channels_));
    codec_->Decode(track_->data(packet), packet.size, samples_.data(), packet.frames);
}

} // namespace maj_audio
