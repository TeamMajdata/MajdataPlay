// The sequence channel against a renderer that looks at every event for every frame.
#include <random>

#include "test_core_support.h"

using namespace test;

namespace {

struct Clip {
    std::vector<float> samples;
    int32_t frames;
    int32_t channels;
};

struct Scenario {
    std::vector<Clip> clips;
    std::vector<MajAudioSequenceEvent> events;
    int64_t frame_count;
    int64_t pre_roll;
};

// Gets one frame of the timeline: every clip plays its latest onset, and different clips add up.
void RenderFrame(const Scenario& scenario, int64_t frame, float* left, float* right) {
    *left = 0;
    *right = 0;
    const int64_t content = frame - scenario.pre_roll;
    if (content < 0 || content >= scenario.frame_count) {
        return;
    }
    for (size_t clip = 0; clip < scenario.clips.size(); ++clip) {
        int64_t start = -1;
        float volume = 0;
        for (const MajAudioSequenceEvent& event : scenario.events) {
            const int64_t onset = std::max<int64_t>(event.frame, 0);
            if (event.clip == static_cast<int32_t>(clip) && onset <= content && onset >= start) {
                start = onset;
                volume = event.volume;
            }
        }
        const Clip& source = scenario.clips[clip];
        if (start < 0 || content - start >= source.frames) {
            continue;
        }
        const auto index = static_cast<size_t>((content - start) * source.channels);
        *left += source.samples[index] * volume;
        *right += source.samples[index + static_cast<size_t>(source.channels - 1)] * volume;
    }
}

Scenario RandomScenario(std::mt19937* random) {
    const auto pick = [random](int low, int high) { return std::uniform_int_distribution<int>(low, high)(*random); };
    Scenario scenario;
    scenario.frame_count = pick(1, 40000);
    scenario.pre_roll = pick(0, 2) == 0 ? 0 : pick(1, 3000);
    const int clips = pick(1, 4);
    for (int clip = 0; clip < clips; ++clip) {
        Clip created;
        created.frames = pick(0, 5) == 0 ? pick(0, 3) : pick(1, 6000);
        created.channels = pick(1, 2);
        for (int32_t i = 0; i < created.frames * created.channels; ++i) {
            created.samples.push_back(Sample(static_cast<uint32_t>(clip + 50), i, 0));
        }
        scenario.clips.push_back(std::move(created));
    }
    // The volumes are powers of two, so that every sum stays exact.
    const float volumes[] = { 1, 0.5f, 0.25f, 0 };
    const int events = pick(0, 60);
    for (int i = 0; i < events; ++i) {
        const bool repeats = !scenario.events.empty() && pick(0, 4) == 0;
        const int64_t frame = repeats ? scenario.events.back().frame + pick(0, 1) : pick(-100, 41000);
        scenario.events.push_back({ frame, pick(0, clips - 1), volumes[pick(0, 3)] });
    }
    return scenario;
}

MajAudioChannel* Create(TestEngine* engine, const Scenario& scenario) {
    std::vector<MajAudioClip> clips;
    for (const Clip& clip : scenario.clips) {
        clips.push_back({ clip.samples.data(), clip.frames, clip.channels });
    }
    MajAudioSequenceConfig config {};
    config.struct_size = sizeof(config);
    config.clip_count = static_cast<int32_t>(clips.size());
    config.clips = clips.data();
    config.events = scenario.events.data();
    config.event_count = static_cast<int32_t>(scenario.events.size());
    config.frame_count = scenario.frame_count;
    config.pre_roll_seconds = static_cast<double>(scenario.pre_roll) / kRate;
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_ChannelCreateSequence(engine->handle, &config, &channel));
    return channel;
}

void TestAgainstReference(uint32_t seed) {
    std::mt19937 random(seed);
    const auto pick = [&random](int low, int high) { return std::uniform_int_distribution<int>(low, high)(random); };
    const Scenario scenario = RandomScenario(&random);
    const int64_t length = scenario.pre_roll + scenario.frame_count;
    TestEngine engine;
    MajAudioChannel* const channel = Create(&engine, scenario);
    double seconds = 0;
    CHECK_OK(MajAudio_ChannelGetLength(channel, &seconds));
    CHECK_NEAR(seconds * kRate, static_cast<double>(length), 1e-6);

    const bool loop = pick(0, 1) == 1;
    CHECK_OK(MajAudio_ChannelSetLoop(channel, loop));
    for (int part = 0; part < 6; ++part) {
        // Random access needs a pause, whose fade is not part of the comparison.
        CHECK_OK(MajAudio_ChannelPause(channel));
        engine.Render(kTail);
        int64_t position = part == 0 ? 0 : pick(0, static_cast<int>(length));
        CHECK_OK(MajAudio_ChannelSetPosition(channel, static_cast<double>(position) / kRate));
        CHECK_OK(MajAudio_ChannelPlay(channel, 0));
        for (int callback = 0; callback < 30; ++callback) {
            const int frames = pick(0, 3) == 0 ? pick(1, 5) : pick(1, 2000);
            const Audio actual = engine.Render(frames, frames);
            Audio expected(actual.size());
            for (int i = 0; i < frames; ++i, ++position) {
                if (position == length && loop) {
                    position = scenario.pre_roll;
                }
                RenderFrame(scenario, position, &expected[static_cast<size_t>(2 * i)], &expected[static_cast<size_t>(2 * i + 1)]);
            }
            CHECK_AUDIO(actual, expected);
        }
    }
    MajAudio_ChannelDestroy(channel);
}

void TestVolumeRamp() {
    // The ramp of the channel applies to clips that begin in its middle.
    Scenario scenario;
    scenario.clips.push_back({ std::vector<float>(2000, 0.5f), 1000, 2 });
    scenario.events = { { 0, 0, 1 }, { 300, 0, 0.5f } };
    scenario.frame_count = 48000;
    scenario.pre_roll = 0;
    TestEngine engine;
    MajAudioChannel* const channel = Create(&engine, scenario);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(200);
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 0));
    const Audio actual = engine.Render(400, 64);
    for (int i = 0; i < 400; ++i) {
        const double gain = i < 240 ? 1 - (i + 1) / 240.0 : 0;
        CHECK_NEAR(actual[static_cast<size_t>(2 * i)], gain * (i < 100 ? 0.5 : 0.25), 1e-6);
    }
    MajAudio_ChannelDestroy(channel);
}

void TestValidation() {
    TestEngine engine;
    const float samples[4] = {};
    MajAudioClip clip { samples, 2, 2 };
    MajAudioSequenceEvent event { 0, 0, 1 };
    MajAudioSequenceConfig valid {};
    valid.struct_size = sizeof(valid);
    valid.clip_count = 1;
    valid.clips = &clip;
    valid.events = &event;
    valid.event_count = 1;
    valid.frame_count = 100;
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_ChannelCreateSequence(engine.handle, &valid, &channel));
    MajAudio_ChannelDestroy(channel);

    const auto rejects = [&engine](const MajAudioSequenceConfig& config) {
        MajAudioChannel* created = nullptr;
        CHECK_EQUAL(MajAudio_ChannelCreateSequence(engine.handle, &config, &created), MAJ_AUDIO_ERROR_ARGUMENT);
        CHECK(!created);
    };
    MajAudioSequenceConfig config = valid;
    config.struct_size = 8;
    rejects(config);
    config = valid;
    config.pre_roll_seconds = -1;
    rejects(config);
    config = valid;
    config.frame_count = -1;
    rejects(config);
    for (const int32_t index : { -1, 1 }) {
        event.clip = index;
        rejects(valid);
    }
    event.clip = 0;
    event.volume = NAN;
    rejects(valid);
    event.volume = 1;
    clip.channels = 3;
    rejects(valid);
}

} // namespace

int main() {
    for (uint32_t seed = 0; seed < 60; ++seed) {
        TestAgainstReference(seed);
    }
    TestVolumeRamp();
    TestValidation();
    CheckNoErrorsLogged();
    return 0;
}
