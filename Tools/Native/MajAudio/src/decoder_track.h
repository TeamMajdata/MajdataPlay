// A file in memory as compressed packets, each with its place on the timeline.
#pragma once

#include <cstddef>
#include <cstdint>
#include <memory>
#include <vector>

#include "decoder.h"
#include "decoder_codec.h"
#include "decoder_packets.h"

namespace maj_audio {

struct TrackPacket {
    // The place of the first audible frame. Whatever no packet covers is silence.
    int64_t position = 0;
    size_t offset = 0;
    size_t size = 0;
    int32_t frames = 0;
    int32_t lead = 0;
    int32_t audible = 0;

    int64_t end() const { return position + audible; }
};

// Packets that one instance of a codec can decode one after the other. Only joined files have more than one stream.
struct TrackStream {
    size_t first_packet = 0;
    CodecParametersPointer parameters;
};

class PacketTrack : public Track, public std::enable_shared_from_this<PacketTrack> {
public:
    MajAudioResult Load(const void* data, size_t size);
    MajAudioResult CreateDecoder(int32_t sample_rate, int32_t channels, std::unique_ptr<Decoder>* decoder) override;

    const std::vector<TrackPacket>& packets() const { return packets_; }
    const uint8_t* data(const TrackPacket& packet) const { return data_.data() + packet.offset; }
    const TrackStream& StreamOf(size_t packet) const;
    // Whether a codec starts anew at a packet even when it has just decoded the one before.
    bool IsRestart(size_t packet) const;
    // The packet from which a new codec has to decode, so that it returns the right samples for the given packet.
    size_t RestartPoint(size_t packet) const;
    // The packets at the start of a stream that a new codec needs in addition.
    size_t primer_packets() const { return primer_packets_; }

private:
    void Append(Packet* packet);
    void ChooseRestarts();

    std::vector<uint8_t> data_;
    std::vector<TrackPacket> packets_;
    std::vector<TrackStream> streams_;
    int64_t end_ = 0;
    // The number of packets that restore the state of the codec, and the bytes that they must have at least.
    size_t history_packets_ = 0;
    size_t history_bytes_ = 0;
    size_t primer_packets_ = 0;
    // Nonzero for codecs whose state never becomes the same again after a seek. They restart after every so many packets, during
    // normal reading as well, which makes every sample independent of the way that led to it.
    size_t restart_interval_ = 0;
};

// Decodes at the sample rate of the track.
class TrackDecoder : public Decoder {
public:
    TrackDecoder(std::shared_ptr<const PacketTrack> track, int32_t channels);
    int32_t Read(float* destination, int32_t frames) override;
    MajAudioResult Seek(int64_t frame) override;

private:
    MajAudioResult Decode(size_t index);
    MajAudioResult Restart(size_t index);
    void DecodePacket(size_t index);

    const std::shared_ptr<const PacketTrack> track_;
    const int32_t channels_;
    std::unique_ptr<PacketDecoder> codec_;
    // The packet that the codec expects next.
    size_t next_packet_ = 0;
    // All frames of one packet.
    std::vector<float> samples_;
    size_t decoded_packet_;
    // The first packet that ends behind the position.
    size_t packet_ = 0;
    int64_t position_ = 0;
};

} // namespace maj_audio
