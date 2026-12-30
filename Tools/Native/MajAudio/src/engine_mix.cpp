#include "engine_mix.h"

#include <algorithm>
#include <cstring>

namespace maj_audio {
namespace {

// The restrict qualifiers and the single induction variables let the compiler vectorize these loops.

void AddScaled(float* __restrict destination, const float* __restrict source, int32_t samples, float gain) {
    for (int32_t i = 0; i < samples; ++i) {
        destination[i] += source[i] * gain;
    }
}

void AddRamped(float* __restrict destination, const float* __restrict source, int32_t frames, float gain, float step) {
    for (int32_t i = 0; i < frames; ++i) {
        const float value = gain + step * static_cast<float>(i);
        destination[2 * i] += source[2 * i] * value;
        destination[2 * i + 1] += source[2 * i + 1] * value;
    }
}

void ScaleBy(float* samples, int32_t count, float gain) {
    for (int32_t i = 0; i < count; ++i) {
        samples[i] *= gain;
    }
}

void ScaleRamped(float* samples, int32_t frames, float gain, float step) {
    for (int32_t i = 0; i < frames; ++i) {
        const float value = gain + step * static_cast<float>(i);
        samples[2 * i] *= value;
        samples[2 * i + 1] *= value;
    }
}

void Transform(float* samples, int32_t frames, const float* gains) {
    const float left_left = gains[0];
    const float right_left = gains[1];
    const float left_right = gains[2];
    const float right_right = gains[3];
    for (int32_t i = 0; i < frames; ++i) {
        const float left = samples[2 * i];
        const float right = samples[2 * i + 1];
        samples[2 * i] = left * left_left + right * right_left;
        samples[2 * i + 1] = left * left_right + right * right_right;
    }
}

} // namespace

void GainRamp::Set(float value) {
    current_ = value;
    target_ = value;
    step_ = 0;
    remaining_ = 0;
}

void GainRamp::Approach(float value, int32_t frames) {
    target_ = value;
    step_ = (value - current_) / static_cast<float>(frames);
    remaining_ = frames;
}

int32_t GainRamp::RampFrames(int32_t frames, int32_t offset) const {
    return std::clamp(remaining_ - offset, 0, frames);
}

void GainRamp::Mix(float* destination, const float* source, int32_t frames, int32_t offset, float scale) const {
    const int32_t ramp = RampFrames(frames, offset);
    if (ramp > 0) {
        const float first = current_ + step_ * static_cast<float>(offset + 1);
        AddRamped(destination, source, ramp, first * scale, step_ * scale);
    }
    if (ramp < frames && target_ * scale != 0) {
        AddScaled(destination + kStereo * ramp, source + kStereo * ramp, kStereo * (frames - ramp), target_ * scale);
    }
}

void GainRamp::Scale(float* samples, int32_t frames) const {
    const int32_t ramp = RampFrames(frames, 0);
    if (ramp > 0) {
        ScaleRamped(samples, ramp, current_ + step_, step_);
    }
    if (ramp < frames && target_ != 1) {
        ScaleBy(samples + kStereo * ramp, kStereo * (frames - ramp), target_);
    }
}

void GainRamp::Advance(int32_t frames) {
    if (remaining_ == 0) {
        return;
    }
    if (frames >= remaining_) {
        Set(target_);
        return;
    }
    current_ += step_ * static_cast<float>(frames);
    remaining_ -= frames;
}

void OutputMatrix::Set(const float* gains) {
    std::memcpy(current_, gains, sizeof(current_));
    std::memcpy(target_, gains, sizeof(target_));
    remaining_ = 0;
}

void OutputMatrix::Approach(const float* gains, int32_t frames) {
    std::memcpy(target_, gains, sizeof(target_));
    for (int i = 0; i < 4; ++i) {
        step_[i] = (target_[i] - current_[i]) / static_cast<float>(frames);
    }
    remaining_ = frames;
}

void OutputMatrix::Apply(float* samples, int32_t frames) {
    int32_t done = 0;
    for (; done < frames && remaining_ > 0; ++done, --remaining_) {
        for (int i = 0; i < 4; ++i) {
            current_[i] += step_[i];
        }
        Transform(samples + kStereo * done, 1, current_);
    }
    if (done == frames) {
        return;
    }
    std::memcpy(current_, target_, sizeof(current_));
    const bool identity = target_[0] == 1 && target_[1] == 0 && target_[2] == 0 && target_[3] == 1;
    if (!identity) {
        Transform(samples + kStereo * done, frames - done, target_);
    }
}

void Clamp(float* samples, int32_t frames) {
    for (int32_t i = 0; i < kStereo * frames; ++i) {
        const float value = samples[i];
        const float upper = value < 1.0f ? value : 1.0f;
        samples[i] = upper > -1.0f ? upper : -1.0f;
    }
}

} // namespace maj_audio
