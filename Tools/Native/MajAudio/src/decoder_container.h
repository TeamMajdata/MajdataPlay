// Reads the packets of every container but plain MPEG audio through libavformat.
#pragma once

#include <memory>

#include "decoder_packets.h"

namespace maj_audio {

// The format is the name of an FFmpeg demuxer.
MajAudioResult OpenContainer(Input* input, const char* format, std::unique_ptr<PacketReader>* reader);

} // namespace maj_audio
