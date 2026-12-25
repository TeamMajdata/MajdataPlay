// Compressed packets with the place that each of them has on the timeline.
#pragma once

#include <cstdint>
#include <deque>
#include <memory>
#include <string>
#include <vector>

#include "decoder_input.h"
#include "ffmpeg_library.h"
#include "maj_audio.h"

namespace maj_audio {

constexpr int32_t kMinimumSampleRate = 1000;
constexpr int32_t kMaximumSampleRate = 768000;
constexpr int32_t kMaximumChannels = 8;

struct Packet {
    std::vector<uint8_t> data;
    // The frames that the codec returns for this packet. After the first of them, the lead, come the audible ones; the rest is
    // padding of the encoder.
    int32_t frames = 0;
    int32_t lead = 0;
    int32_t audible = 0;
    // The frames that got lost before this packet. They play as silence, so what follows keeps its time.
    int64_t gap = 0;
    // Set when the codec has to start again with other parameters at this packet.
    CodecParametersPointer parameters;
};

struct PacketFormat {
    CodecParametersPointer parameters;
    // The format that the codec decodes to.
    int32_t sample_rate = 0;
    int32_t channels = 0;
    std::string container;
    // The length that the header of the file promises, zero when it says nothing. Only good enough for a progress bar.
    int64_t declared_frames = 0;
};

// Reads a file packet by packet and removes the delay and the padding of the encoder from the timeline.
class PacketReader {
public:
    virtual ~PacketReader() = default;
    const PacketFormat& format() const { return format_; }
    // Returns false at the end.
    bool Next(Packet* packet);

protected:
    // Fills in the data, the frames, and as audible all frames in front of the padding that the packet itself declares.
    virtual bool ReadPacket(Packet* packet) = 0;

    PacketFormat format_;
    // The frames to remove from the packets that follow, and from the last packets of the file.
    int64_t start_trim_ = 0;
    int64_t end_trim_ = 0;

private:
    void TrimEnd();

    // The packets that may turn out to be the last ones.
    std::deque<Packet> waiting_;
    int64_t waiting_frames_ = 0;
    bool ended_ = false;
};

// Detects the format from the content and reads until the sample rate and the channel count are known. The input must outlive
// the reader.
MajAudioResult OpenPackets(Input* input, std::unique_ptr<PacketReader>* reader);

} // namespace maj_audio
