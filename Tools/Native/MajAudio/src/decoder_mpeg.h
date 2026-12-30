// MPEG audio, layers I to III. The frames are found here and not by FFmpeg, whose parser drops up to four frames more than BASS at
// each damaged place, which would shift everything behind it.
#pragma once

#include <memory>

#include "decoder_packets.h"

namespace maj_audio {

constexpr size_t kMpegHeaderSize = 4;
// The delay of every layer III decoder. BASS removes it from every file, whether or not a tag tells the delay of the encoder.
constexpr int32_t kLayer3DecoderDelay = 529;

struct MpegHeader {
    // 1 for MPEG 1, 2 for MPEG 2, 3 for MPEG 2.5.
    int version = 0;
    int layer = 0;
    int32_t sample_rate = 0;
    int32_t channels = 0;
    int32_t frames = 0;
    size_t size = 0;
    // The size of the side information of layer III, which follows the header.
    size_t side_information = 0;
};

// Reads a header of at least four bytes. Returns false when it is invalid, or uses the free format, which has no frame size.
bool ParseMpegHeader(const uint8_t* data, MpegHeader* header);

// Starts at the current position of the input, but allows for some garbage before the first frame.
MajAudioResult OpenMpegAudio(Input* input, const char* container, std::unique_ptr<PacketReader>* reader);

} // namespace maj_audio
