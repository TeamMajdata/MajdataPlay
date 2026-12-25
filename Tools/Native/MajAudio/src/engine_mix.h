// The arithmetic of the mixer. All audio is interleaved stereo.
#pragma once

#include <cstdint>

namespace maj_audio {

constexpr int32_t kStereo = 2;

// A gain that changes linearly, so that a new volume does not click.
class GainRamp {
public:
    explicit GainRamp(float value) : current_(value), target_(value) {}

    float current() const { return current_; }
    // Takes a value at once, which is right while nothing is heard.
    void Set(float value);
    // Reaches the value after the given number of frames.
    void Approach(float value, int32_t frames);
    // Ends the current change at once.
    void Finish() { Set(target_); }

    // Adds scaled source frames. The offset is the number of frames between the current gain and the first frame. Several
    // sources may use the same frames of the ramp, so this does not advance it.
    void Mix(float* destination, const float* source, int32_t frames, int32_t offset, float scale) const;
    // Scales frames in place, starting at the current gain.
    void Scale(float* samples, int32_t frames) const;
    void Advance(int32_t frames);

private:
    int32_t RampFrames(int32_t frames, int32_t offset) const;

    float current_;
    float target_;
    float step_ = 0;
    int32_t remaining_ = 0;
};

// The gains from the mixed to the output channels, in the order of MajAudio_EngineSetOutputMatrix.
class OutputMatrix {
public:
    void Set(const float* gains);
    void Approach(const float* gains, int32_t frames);
    // Transforms the frames in place and advances the ramp.
    void Apply(float* samples, int32_t frames);

private:
    float current_[4] = { 1, 0, 0, 1 };
    float target_[4] = { 1, 0, 0, 1 };
    float step_[4] = {};
    int32_t remaining_ = 0;
};

// Limits samples to the range from -1 to 1.
void Clamp(float* samples, int32_t frames);

} // namespace maj_audio
