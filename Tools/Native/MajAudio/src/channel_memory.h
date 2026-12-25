// Channels whose audio is completely in memory, so that they can start at any frame at once.
#pragma once

#include <cstdint>
#include <memory>

#include "channel.h"
#include "decoder.h"

namespace maj_audio {

// Interleaved stereo samples whose allocation can fail without exceptions.
class SampleBuffer {
public:
    SampleBuffer() = default;
    ~SampleBuffer();
    SampleBuffer(SampleBuffer&& other) noexcept;
    SampleBuffer& operator=(SampleBuffer&&) = delete;

    // Keeps the samples that fit. Returns false when there is not enough memory.
    bool Resize(int64_t frames);
    float* data() { return samples_; }
    const float* data() const { return samples_; }
    int64_t frames() const { return frames_; }

private:
    float* samples_ = nullptr;
    int64_t frames_ = 0;
};

// Repeats the samples of the left channel in the right one. The mono samples are at the start of the buffer.
void DuplicateMono(float* samples, int64_t frames);

// A timeline with silence at its start, followed by content that a subclass renders.
class MemoryChannel : public Channel {
public:
    MemoryChannel(int32_t pre_roll, int64_t content_frames);

    int64_t length() const override { return length_; }
    bool Ready() override { return true; }

protected:
    // Adds the content of a range of frames, counted from the end of the pre-roll.
    virtual void MixContent(float* destination, int64_t frame, int32_t frames, const GainRamp& gain, int32_t gain_offset) = 0;
    // Prepares MixContent for a range that does not follow the previous one.
    virtual void SeekContent(int64_t) {}

    bool Reposition(int64_t frame, uint64_t serial, bool requested) override;
    double position() const override { return static_cast<double>(position_); }
    void MixAudio(float* destination, int32_t frames, int64_t first_frame) override;
    void Peek(float* destination, int32_t frames) override;

private:
    void MoveTo(int64_t frame);
    // Adds frames that lie within the timeline, and returns how many of them could be added in one piece.
    int32_t MixPiece(float* destination, int32_t frames, const GainRamp& gain, int32_t gain_offset, int64_t position);

    const int64_t length_;
    int64_t position_ = 0;
};

// Plays one clip from the start to the end.
class ClipChannel : public MemoryChannel {
public:
    // Decodes the whole track.
    static MajAudioResult Create(Track* track, int32_t sample_rate, int32_t pre_roll, std::unique_ptr<Channel>* channel);

protected:
    void MixContent(float* destination, int64_t frame, int32_t frames, const GainRamp& gain, int32_t gain_offset) override;

private:
    ClipChannel(SampleBuffer samples, int32_t pre_roll);
    static MajAudioResult DecodeAll(Track* track, int32_t sample_rate, SampleBuffer* samples);

    const SampleBuffer samples_;
};

} // namespace maj_audio
