// Test doubles and helpers for the tests of the engine.
#pragma once

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <functional>
#include <memory>
#include <thread>
#include <utility>
#include <vector>

#include "decoder.h"
#include "engine_handles.h"
#include "log.h"
#include "maj_audio.h"
#include "output.h"

#define CHECK(condition)                                                                     \
    do {                                                                                     \
        if (!(condition)) {                                                                  \
            std::printf("%s:%d: failed: %s\n", __FILE__, __LINE__, #condition);              \
            std::exit(1);                                                                    \
        }                                                                                    \
    } while (false)

#define CHECK_OK(call) CHECK_EQUAL(call, MAJ_AUDIO_OK)

#define CHECK_EQUAL(actual, expected)                                                        \
    do {                                                                                     \
        const auto actual_value = (actual);                                                  \
        const auto expected_value = (expected);                                              \
        if (!(actual_value == expected_value)) {                                             \
            std::printf("%s:%d: %s is %.9g, expected %.9g\n", __FILE__, __LINE__, #actual,   \
                        static_cast<double>(actual_value), static_cast<double>(expected_value)); \
            std::exit(1);                                                                    \
        }                                                                                    \
    } while (false)

#define CHECK_NEAR(actual, expected, tolerance)                                              \
    do {                                                                                     \
        const double actual_value = (actual);                                                \
        const double expected_value = (expected);                                            \
        if (!(std::abs(actual_value - expected_value) <= (tolerance))) {                     \
            std::printf("%s:%d: %s is %.9g, expected %.9g\n", __FILE__, __LINE__, #actual,   \
                        actual_value, expected_value);                                       \
            std::exit(1);                                                                    \
        }                                                                                    \
    } while (false)

namespace test {

constexpr int32_t kRate = 48000;
constexpr int32_t kCallback = 240;
constexpr int32_t kTail = 96;

// A sample that differs for every frame, channel and seed, and is never zero. Its few bits make sums of hundreds of samples
// exact, so mixes can be compared for equality.
inline float Sample(uint32_t seed, int64_t frame, int32_t channel) {
    uint32_t hash = seed * 2654435761u ^ static_cast<uint32_t>(frame) * 2246822519u ^ static_cast<uint32_t>(channel) * 3266489917u;
    hash ^= hash >> 15;
    hash *= 2246822519u;
    hash ^= hash >> 13;
    const int32_t value = static_cast<int32_t>(hash % 8192) - 4096;
    return static_cast<float>(value >= 0 ? value + 1 : value) / 65536.0f;
}

inline void SleepMs(int milliseconds) {
    std::this_thread::sleep_for(std::chrono::milliseconds(milliseconds));
}

// Waits for something that another thread does; fails after ten seconds.
inline void WaitUntil(const std::function<bool()>& condition) {
    for (int i = 0; i < 100000; ++i) {
        if (condition()) {
            return;
        }
        std::this_thread::sleep_for(std::chrono::microseconds(100));
    }
    CHECK(!"the condition never became true");
}

struct TrackOptions {
    uint32_t seed = 1;
    int64_t frames = 48000;
    int32_t channels = 2;
    // The length that the file claims to have, if it differs.
    int64_t claimed_frames = -1;
    // Read fails from this frame on.
    int64_t fail_at = -1;
    int read_delay_us = 0;
    // Read and Seek wait while this is set.
    std::shared_ptr<std::atomic<bool>> gate = nullptr;
    // Produces a smooth ramp instead of noise, which makes the position audible: the left sample is frame / 2^24.
    bool counts_frames = false;
};

inline std::atomic<int> live_decoders { 0 };
inline std::atomic<int> decoder_seeks { 0 };

class TestDecoder : public maj_audio::Decoder {
public:
    TestDecoder(const TrackOptions& options, int32_t channels) : options_(options), channels_(channels) { ++live_decoders; }
    ~TestDecoder() override { --live_decoders; }

    int32_t Read(float* destination, int32_t frames) override {
        CHECK(!busy_.exchange(true));
        if (options_.read_delay_us > 0) {
            std::this_thread::sleep_for(std::chrono::microseconds(options_.read_delay_us));
        }
        WaitForGate();
        int32_t result = 0;
        if (options_.fail_at >= 0 && position_ >= options_.fail_at) {
            result = MAJ_AUDIO_ERROR_DECODE;
        } else {
            const int64_t end = options_.fail_at >= 0 ? options_.fail_at : options_.frames;
            result = static_cast<int32_t>(std::clamp<int64_t>(end - position_, 0, frames));
            for (int32_t i = 0; i < result; ++i) {
                for (int32_t channel = 0; channel < channels_; ++channel) {
                    destination[channels_ * i + channel] = options_.counts_frames
                        ? static_cast<float>(position_ + i) / 16777216.0f
                        : Sample(options_.seed, position_ + i, channel);
                }
            }
            position_ += result;
        }
        busy_.store(false);
        return result;
    }

    MajAudioResult Seek(int64_t frame) override {
        CHECK(!busy_.load());
        ++decoder_seeks;
        WaitForGate();
        position_ = frame;
        return MAJ_AUDIO_OK;
    }

private:
    void WaitForGate() const {
        while (options_.gate && options_.gate->load()) {
            SleepMs(1);
        }
    }

    const TrackOptions options_;
    const int32_t channels_;
    int64_t position_ = 0;
    std::atomic<bool> busy_ { false };
};

class TestTrack : public maj_audio::Track {
public:
    explicit TestTrack(const TrackOptions& options) : options_(options) {
        info_.struct_size = sizeof(info_);
        info_.sample_rate = kRate;
        info_.channels = options.channels;
        info_.frame_count = options.claimed_frames >= 0 ? options.claimed_frames : options.frames;
        info_.duration_seconds = static_cast<double>(info_.frame_count) / kRate;
    }

    MajAudioResult CreateDecoder(int32_t, int32_t channels, std::unique_ptr<maj_audio::Decoder>* decoder) override {
        decoder->reset(new TestDecoder(options_, channels));
        return MAJ_AUDIO_OK;
    }

private:
    const TrackOptions options_;
};

// A device whose callbacks the test makes itself, with a clock that the test controls.
class TestOutput : public maj_audio::Output {
public:
    MajAudioResult Start(maj_audio::OutputSource* source) override {
        source_ = source;
        return MAJ_AUDIO_OK;
    }
    void Stop() override { source_ = nullptr; }
    void SetSuspended(bool suspended) override { suspended_ = suspended; }
    bool GetClock(maj_audio::OutputClock* clock) const override {
        clock->frame = clock_frame.load();
        clock->time_ns = clock_time_ns.load();
        return clock_known.load();
    }
    maj_audio::OutputStatus GetStatus() const override { return { !suspended_, true, kRate, kCallback, 0, 0 }; }

    void Pull(float* destination, int32_t frames, int64_t gap = 0) {
        source_->Render(destination, frames, next_frame, gap);
        next_frame += frames;
    }

    std::atomic<bool> clock_known { false };
    std::atomic<double> clock_frame { 0 };
    std::atomic<int64_t> clock_time_ns { 0 };
    int64_t next_frame = 0;

private:
    maj_audio::OutputSource* source_ = nullptr;
    std::atomic<bool> suspended_ { false };
};

using Audio = std::vector<float>;

// Lets a test reach a private member, which an explicit instantiation of this template may name. The tag declares the function.
template <typename Tag, auto Pointer>
struct PrivateMember {
    friend typename Tag::Type& Get(Tag, typename Tag::Owner& owner) { return owner.*Pointer; }
};

struct EngineMixing {
    using Owner = maj_audio::Engine;
    using Type = std::atomic<bool>;
    friend Type& Get(EngineMixing, Owner&);
};
template struct PrivateMember<EngineMixing, &maj_audio::Engine::mixing_>;

// Stands in for a control thread that applies commands because no callbacks arrive. A callback meanwhile cannot mix.
class BusyMixer {
public:
    explicit BusyMixer(MajAudioEngine* engine) : mixing_(Get(EngineMixing(), *engine->engine)) { CHECK(!mixing_.exchange(true)); }
    ~BusyMixer() { mixing_.store(false); }
    BusyMixer(const BusyMixer&) = delete;
    BusyMixer& operator=(const BusyMixer&) = delete;

private:
    std::atomic<bool>& mixing_;
};

class TestEngine {
public:
    // An offline engine.
    explicit TestEngine(int32_t latency_frames = 0) {
        MajAudioEngineConfig config {};
        config.struct_size = sizeof(config);
        config.output = MAJ_AUDIO_OUTPUT_OFFLINE;
        config.offline_latency_frames = latency_frames;
        CHECK_OK(MajAudio_EngineCreate(&config, &handle));
    }

    // An engine that plays through a test output, which gets no help against slow decoders.
    explicit TestEngine(TestOutput** output) {
        auto* const created = new TestOutput;
        device_ = *output = created;
        std::shared_ptr<maj_audio::Engine> engine;
        CHECK_OK(maj_audio::Engine::Create(std::unique_ptr<maj_audio::Output>(created), kRate, &engine));
        handle = new MajAudioEngine { std::move(engine) };
    }

    ~TestEngine() { Destroy(); }

    void Destroy() {
        MajAudio_EngineDestroy(handle);
        handle = nullptr;
    }

    void Pull(float* destination, int32_t frames) {
        if (device_) {
            device_->Pull(destination, frames);
        } else {
            CHECK_OK(MajAudio_EngineRender(handle, destination, frames));
        }
    }

    // Renders in callbacks of the given size.
    Audio Render(int64_t frames, int32_t callback = kCallback) {
        Audio audio(static_cast<size_t>(2 * frames), 7.0f);
        for (int64_t done = 0; done < frames; done += callback) {
            Pull(audio.data() + 2 * done, static_cast<int32_t>(std::min<int64_t>(callback, frames - done)));
        }
        return audio;
    }

    MajAudioChannel* Create(const TrackOptions& options, int32_t mode, double pre_roll = 0, bool speed = false) {
        MajAudioTrack track { std::make_shared<TestTrack>(options) };
        MajAudioChannelConfig config {};
        config.struct_size = sizeof(config);
        config.mode = mode;
        config.enable_speed = speed;
        config.pre_roll_seconds = pre_roll;
        MajAudioChannel* channel = nullptr;
        CHECK_OK(MajAudio_ChannelCreate(handle, &track, &config, &channel));
        return channel;
    }

    MajAudioEngineStatus Status() const {
        MajAudioEngineStatus status {};
        status.struct_size = sizeof(status);
        CHECK_OK(MajAudio_EngineGetStatus(handle, &status));
        return status;
    }

    MajAudioEngine* handle = nullptr;

private:
    TestOutput* device_ = nullptr;
};

inline double Position(MajAudioChannel* channel) {
    double seconds = -1;
    CHECK_OK(MajAudio_ChannelGetPosition(channel, &seconds));
    return seconds * kRate;
}

inline double Heard(MajAudioChannel* channel) {
    double seconds = -1;
    CHECK_OK(MajAudio_ChannelGetHeardPosition(channel, &seconds));
    return seconds * kRate;
}

// Adds frames of a test track to the expected output.
inline void AddTrack(Audio* expected, int64_t at, uint32_t seed, int64_t from, int64_t frames, float gain = 1) {
    for (int64_t i = 0; i < frames && at + i < static_cast<int64_t>(expected->size() / 2); ++i) {
        for (int32_t channel = 0; channel < 2; ++channel) {
            (*expected)[static_cast<size_t>(2 * (at + i) + channel)] += gain * Sample(seed, from + i, channel);
        }
    }
}

// Adds the fade of audio that is cut off before this frame of the track.
inline void AddTail(Audio* expected, int64_t at, uint32_t seed, int64_t from, int64_t end, float gain = 1) {
    for (int64_t i = 0; i < kTail && from + i < end; ++i) {
        const float fade = gain * static_cast<float>(kTail - i) / static_cast<float>(kTail + 1);
        AddTrack(expected, at + i, seed, from + i, 1, fade);
    }
}

inline void CheckAudio(const Audio& actual, const Audio& expected, float tolerance, const char* file, int line) {
    if (actual.size() != expected.size()) {
        std::printf("%s:%d: got %zu samples, expected %zu\n", file, line, actual.size(), expected.size());
        std::exit(1);
    }
    for (size_t i = 0; i < actual.size(); ++i) {
        if (!(std::abs(actual[i] - expected[i]) <= tolerance)) {
            std::printf("%s:%d: frame %zu, channel %zu is %.9g, expected %.9g\n", file, line, i / 2, i % 2,
                        static_cast<double>(actual[i]), static_cast<double>(expected[i]));
            std::exit(1);
        }
    }
}

#define CHECK_AUDIO(actual, expected) test::CheckAudio(actual, expected, 0, __FILE__, __LINE__)
#define CHECK_AUDIO_NEAR(actual, expected, tolerance) test::CheckAudio(actual, expected, tolerance, __FILE__, __LINE__)

// Prints the errors that the engine logged, which no test expects unless it reads them itself.
inline void CheckNoErrorsLogged() {
    char text[512];
    int32_t level = 0;
    while (MajAudio_ReadLog(&level, text, sizeof(text)) > 0) {
        if (level == MAJ_AUDIO_LOG_ERROR) {
            std::printf("logged: %s\n", text);
            std::exit(1);
        }
    }
}

} // namespace test
