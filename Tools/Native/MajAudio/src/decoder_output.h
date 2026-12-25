// What the decoders of files and of downloads have in common.
#pragma once

#include <cstdint>
#include <memory>

#include "decoder.h"
#include "decoder_packets.h"

namespace maj_audio {

// Replaces zeros by the format of the file, and rejects a format that cannot be converted to.
MajAudioResult ResolveOutputFormat(const MajAudioTrackInfo& info, int32_t* sample_rate, int32_t* channels);

// Puts a resampler behind a decoder when its sample rate differs from the wanted one.
MajAudioResult ConvertSampleRate(std::unique_ptr<Decoder> source, int32_t source_rate, int32_t sample_rate, int32_t channels,
                                 std::unique_ptr<Decoder>* decoder);

// Fails when the format is out of the supported range. The length is left out.
MajAudioResult DescribeFormat(const PacketFormat& format, MajAudioTrackInfo* info);
void SetLength(int64_t frames, MajAudioTrackInfo* info);

} // namespace maj_audio
