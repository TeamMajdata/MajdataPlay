// WAVE files. FFmpeg reads the unusual kinds, but searches 64 kB of every PCM file for S/PDIF data before it returns the first
// sample, which would delay the start of a download.
#pragma once

#include <memory>

#include "decoder_packets.h"

namespace maj_audio {

MajAudioResult OpenWave(Input* input, std::unique_ptr<PacketReader>* reader);

} // namespace maj_audio
