// The timeline of a stream before any change of speed: silence, then the track.
#pragma once

#include <cstdint>
#include <memory>

#include "decoder.h"

namespace maj_audio {

// Used by one thread at a time.
class StreamSource {
public:
    // The decoder produces one or two channels at its start. A track length below zero is unknown.
    StreamSource(std::unique_ptr<Decoder> decoder, int32_t decoder_channels, int32_t pre_roll, int64_t track_length, bool seekable);

    // Moves to a frame of the timeline.
    void Seek(int64_t frame);
    // Moves to the end of the pre-roll. Returns false when that would not produce any audio.
    bool Rewind();
    // Writes up to the given number of stereo frames and returns the count, which may be smaller at any time. At_end tells
    // that the track is over after these frames.
    int32_t Read(float* destination, int32_t frames, bool* at_end);
    // The timeline frame that Read continues with.
    int64_t position() const { return position_; }

private:
    void Fail(MajAudioResult result);

    const std::unique_ptr<Decoder> decoder_;
    const int32_t decoder_channels_;
    const int32_t pre_roll_;
    // The frame after the last one, or a negative value while it is unknown.
    int64_t end_;
    const bool seekable_;
    int64_t position_ = 0;
    // The track frame that the decoder continues with.
    int64_t decoder_position_ = 0;
    bool failed_ = false;
};

} // namespace maj_audio
