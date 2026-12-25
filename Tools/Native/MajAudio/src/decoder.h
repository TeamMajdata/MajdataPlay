// Decoding of complete files and of downloads to interleaved float samples.
#pragma once

#include <cstddef>
#include <cstdint>
#include <memory>

#include "maj_audio.h"

namespace maj_audio {

// Produces interleaved float samples. One thread at a time may use a decoder.
class Decoder {
public:
    virtual ~Decoder() = default;
    // Writes up to the given number of frames. Returns the frames written, zero at the end, or a negative MajAudioResult.
    // Writes fewer frames than requested only at the end, or when Abort was called on the feed it reads.
    virtual int32_t Read(float* destination, int32_t frames) = 0;
    // Moves to an exact frame of the output format. The samples that follow equal those of a decoder that never moved.
    virtual MajAudioResult Seek(int64_t frame) = 0;
};

// An encoded file in memory. Immutable, so any number of decoders can read it at the same time.
class Track {
public:
    virtual ~Track() = default;
    static MajAudioResult Open(const void* data, size_t size, std::shared_ptr<Track>* track);

    const MajAudioTrackInfo& info() const { return info_; }
    // The length in frames at another sample rate, which is what a decoder of that rate produces.
    int64_t FrameCountAt(int32_t sample_rate) const;
    // Zero selects the track's own sample rate or channel count. The decoder keeps the track alive.
    virtual MajAudioResult CreateDecoder(int32_t sample_rate, int32_t channels, std::unique_ptr<Decoder>* decoder) = 0;

protected:
    MajAudioTrackInfo info_ {};
};

// Bytes of a file that is still being downloaded. One writer and one reader.
class Feed {
public:
    virtual ~Feed() = default;
    static std::shared_ptr<Feed> Create(int64_t content_length, int32_t capacity);

    virtual int32_t Write(const void* data, int32_t size) = 0;
    virtual void End(bool failed) = 0;
    // Wakes the reader and rejects further writes. Used when the channel that reads the feed is destroyed.
    virtual void Abort() = 0;
    // Blocks until the format is known. The decoder cannot seek, and its Read blocks while it waits for data.
    // The information has a frame count of zero when the length is unknown.
    static MajAudioResult CreateDecoder(const std::shared_ptr<Feed>& feed, int32_t sample_rate, int32_t channels,
                                        MajAudioTrackInfo* info, std::unique_ptr<Decoder>* decoder);
};

} // namespace maj_audio
