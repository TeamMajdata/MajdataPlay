// Start, restart, pause, seek, loop, volume and groups of memory clips and streams, compared sample by sample.
#include "test_core_support.h"

using namespace test;

namespace {

Audio Silence(int64_t frames) {
    return Audio(static_cast<size_t>(2 * frames), 0.0f);
}

void TestStartIsExact(int32_t mode) {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 3, 1000 }, mode);
    CHECK_AUDIO(engine.Render(500), Silence(500));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    Audio expected = Silence(1500);
    AddTrack(&expected, 0, 3, 0, 1000);
    CHECK_AUDIO(engine.Render(1500), expected);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_NEAR(Position(channel), 1000, 1e-6);
    // Another start of an ended channel begins at the start.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_NEAR(Position(channel), 0, 0);
    CHECK_AUDIO(engine.Render(1500), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestMono(int32_t mode) {
    TestEngine engine;
    TrackOptions options { 5, 700 };
    options.channels = 1;
    MajAudioChannel* const channel = engine.Create(options, mode);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    Audio expected = Silence(1000);
    for (int64_t i = 0; i < 700; ++i) {
        expected[static_cast<size_t>(2 * i)] = expected[static_cast<size_t>(2 * i + 1)] = Sample(5, i, 0);
    }
    CHECK_AUDIO(engine.Render(1000), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestRetrigger() {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 7, 5000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    Audio expected = Silence(960);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    Audio actual = engine.Render(240);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    const Audio second = engine.Render(720);
    actual.insert(actual.end(), second.begin(), second.end());
    AddTrack(&expected, 0, 7, 0, 240);
    // The new start is complete from its first frame; the old audio fades below it.
    AddTrack(&expected, 240, 7, 0, 720);
    AddTail(&expected, 240, 7, 240, 5000);
    CHECK_AUDIO_NEAR(actual, expected, 1e-6f);

    // Two starts in one callback sound like one, and fades of quick restarts add up.
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    actual = engine.Render(48);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    const Audio rest = engine.Render(200);
    actual.insert(actual.end(), rest.begin(), rest.end());
    expected = Silence(248);
    AddTail(&expected, 0, 7, 720, 5000);
    AddTrack(&expected, 0, 7, 0, 48);
    AddTail(&expected, 48, 7, 48, 5000);
    AddTrack(&expected, 48, 7, 0, 200);
    CHECK_AUDIO_NEAR(actual, expected, 1e-6f);
    MajAudio_ChannelDestroy(channel);
}

void TestPauseAndStop(int32_t mode) {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 9, 5000 }, mode);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(1000, 200);
    CHECK_OK(MajAudio_ChannelPause(channel));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    Audio expected = Silence(480);
    AddTail(&expected, 0, 9, 1000, 5000);
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-6f);
    CHECK_NEAR(Position(channel), 1000, 0);
    CHECK_EQUAL(engine.Status().active_channels, 0);

    // Nothing is lost by the pause, although the fade already played the following frames.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    expected = Silence(480);
    AddTrack(&expected, 0, 9, 1000, 480);
    CHECK_AUDIO(engine.Render(480), expected);

    CHECK_OK(MajAudio_ChannelStop(channel));
    CHECK_NEAR(Position(channel), 0, 0);
    expected = Silence(480);
    AddTail(&expected, 0, 9, 1480, 5000);
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-6f);
    CHECK_NEAR(Position(channel), 0, 0);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    expected = Silence(480);
    AddTrack(&expected, 0, 9, 0, 480);
    CHECK_AUDIO(engine.Render(480), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestSeek(int32_t mode) {
    TestEngine engine;
    const double pre_roll = 1000.0 / kRate;
    MajAudioChannel* const channel = engine.Create({ 11, 30000 }, mode, pre_roll);
    double length = 0;
    CHECK_OK(MajAudio_ChannelGetLength(channel, &length));
    CHECK_NEAR(length * kRate, 31000, 1e-6);

    const auto timeline = [](Audio* expected, int64_t from) {
        const auto frames = static_cast<int64_t>(expected->size() / 2);
        for (int64_t i = 0; i < frames; ++i) {
            if (from + i >= 1000 && from + i < 31000) {
                AddTrack(expected, i, 11, from + i - 1000, 1);
            }
        }
    };
    // While stopped: into the track, into the silence, and to its last frame.
    for (const int64_t target : { 12345, 400, 999, 1000, 30999, 0 }) {
        CHECK_OK(MajAudio_ChannelSetPosition(channel, static_cast<double>(target) / kRate));
        CHECK_NEAR(Position(channel), static_cast<double>(target), 1e-6);
        CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
        engine.Render(240);
        CHECK_NEAR(Position(channel), static_cast<double>(target), 1e-6);
        CHECK_OK(MajAudio_ChannelPlay(channel, 0));
        Audio expected = Silence(1500);
        timeline(&expected, target);
        CHECK_AUDIO(engine.Render(1500, 333), expected);
        CHECK_OK(MajAudio_ChannelPause(channel));
        engine.Render(240);
    }
    // While playing, the channel goes on from the new place, and the old audio fades out.
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 5000.0 / kRate));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(480);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 20000.0 / kRate));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    CHECK_NEAR(Position(channel), 20000, 1e-6);
    Audio expected = Silence(960);
    timeline(&expected, 20000);
    AddTail(&expected, 0, 11, 4480, 30000);
    CHECK_AUDIO_NEAR(engine.Render(960), expected, 1e-6f);
    CHECK_NEAR(Position(channel), 20960, 1e-6);

    // Positions are clamped to the timeline, and playing from its end ends at once.
    CHECK_OK(MajAudio_ChannelPause(channel));
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 1e6));
    CHECK_NEAR(Position(channel), 31000, 1e-6);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, -1));
    CHECK_NEAR(Position(channel), 0, 0);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 1e6));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(960);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_EQUAL(MajAudio_ChannelSetPosition(channel, std::nan("")), MAJ_AUDIO_ERROR_ARGUMENT);
    MajAudio_ChannelDestroy(channel);
}

void TestLoop(int32_t mode, int64_t frames, int64_t pre_roll) {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 13, frames }, mode, static_cast<double>(pre_roll) / kRate);
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
    int32_t loop = 0;
    CHECK_OK(MajAudio_ChannelGetLoop(channel, &loop));
    CHECK_EQUAL(loop, 1);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    const int64_t total = pre_roll + 5 * frames + frames / 2;
    Audio expected = Silence(total);
    for (int64_t pass = 0; pass < 6; ++pass) {
        AddTrack(&expected, pre_roll + pass * frames, 13, 0, frames);
    }
    CHECK_AUDIO(engine.Render(total, 197), expected);
    CHECK_NEAR(Position(channel), static_cast<double>(pre_roll + frames / 2), 1e-6);

    // Without the loop the channel ends at the next seam, even when more passes were already decoded.
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 0));
    expected = Silence(frames + 1000);
    AddTrack(&expected, 0, 13, frames / 2, frames - frames / 2);
    CHECK_AUDIO(engine.Render(frames + 1000, 197), expected);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);

    // A loop that is turned on close to the end still takes effect.
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    engine.Render(pre_roll + frames - 100, 197);
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
    expected = Silence(600);
    AddTrack(&expected, 0, 13, frames - 100, 100);
    AddTrack(&expected, 100, 13, 0, 500);
    CHECK_AUDIO(engine.Render(600, 197), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestEmptyTrack(int32_t mode) {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 1, 0 }, mode);
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_AUDIO(engine.Render(960), Silence(960));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    MajAudio_ChannelDestroy(channel);
}

void TestVolume() {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 15, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    // Before the start, a new volume counts from the first frame.
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 0.5f));
    float volume = 0;
    CHECK_OK(MajAudio_ChannelGetVolume(channel, &volume));
    CHECK_EQUAL(volume, 0.5f);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    Audio expected = Silence(480);
    AddTrack(&expected, 0, 15, 0, 480, 0.5f);
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-7f);

    // While it sounds, the volume changes linearly over 240 frames, whatever the size of the callbacks is.
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 1.0f));
    expected = Silence(500);
    for (int64_t i = 0; i < 500; ++i) {
        const float gain = i < 240 ? 0.5f + 0.5f * static_cast<float>(i + 1) / 240 : 1.0f;
        AddTrack(&expected, i, 15, 480 + i, 1, gain);
    }
    CHECK_AUDIO_NEAR(engine.Render(500, 100), expected, 1e-6f);

    // A restart begins at the new volume, because a ramp would soften the attack. The old audio fades from its own volume.
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 0.25f));
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    expected = Silence(480);
    AddTrack(&expected, 0, 15, 0, 480, 0.25f);
    AddTail(&expected, 0, 15, 980, 48000);
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-6f);

    CHECK_EQUAL(MajAudio_ChannelSetVolume(channel, -1), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK_EQUAL(MajAudio_ChannelSetVolume(channel, NAN), MAJ_AUDIO_ERROR_ARGUMENT);
    MajAudio_ChannelDestroy(channel);
}

void TestMasterAndMatrix() {
    TestEngine engine;
    // Both apply at once while nothing plays.
    CHECK_OK(MajAudio_EngineSetMasterVolume(engine.handle, 0.5f));
    const float swap[] = { 0, 1, 0.5f, 0 };
    CHECK_OK(MajAudio_EngineSetOutputMatrix(engine.handle, swap));
    MajAudioChannel* const channel = engine.Create({ 17, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    Audio expected = Silence(480);
    for (int64_t i = 0; i < 480; ++i) {
        expected[static_cast<size_t>(2 * i)] = 0.5f * Sample(17, i, 1);
        expected[static_cast<size_t>(2 * i + 1)] = 0.25f * Sample(17, i, 0);
    }
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-7f);

    const float identity[] = { 1, 0, 0, 1 };
    CHECK_OK(MajAudio_EngineSetOutputMatrix(engine.handle, identity));
    expected = Silence(480);
    for (int64_t i = 0; i < 480; ++i) {
        const float part = i < 240 ? static_cast<float>(i + 1) / 240 : 1.0f;
        const float left = Sample(17, 480 + i, 0);
        const float right = Sample(17, 480 + i, 1);
        expected[static_cast<size_t>(2 * i)] = 0.5f * (left * part + right * (1 - part));
        expected[static_cast<size_t>(2 * i + 1)] = 0.5f * (left * 0.5f * (1 - part) + right * part);
    }
    CHECK_AUDIO_NEAR(engine.Render(480, 100), expected, 1e-6f);
    MajAudio_ChannelDestroy(channel);
}

void TestClamp() {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 19, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 1000));
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    int limited = 0;
    for (const float sample : engine.Render(4800)) {
        CHECK(sample >= -1 && sample <= 1);
        limited += std::abs(sample) == 1 ? 1 : 0;
    }
    CHECK(limited > 9000);
    MajAudio_ChannelDestroy(channel);
}

void TestManyChannels() {
    TestEngine engine;
    std::vector<MajAudioChannel*> channels;
    Audio expected = Silence(2000);
    for (uint32_t i = 0; i < 300; ++i) {
        channels.push_back(engine.Create({ 100 + i, 1000 + i }, MAJ_AUDIO_CHANNEL_MEMORY));
        CHECK_OK(MajAudio_ChannelPlay(channels.back(), 1));
        AddTrack(&expected, 0, 100 + i, 0, 1000 + i);
    }
    for (float& sample : expected) {
        sample = std::clamp(sample, -1.0f, 1.0f);
    }
    Audio actual = engine.Render(240);
    CHECK_EQUAL(engine.Status().active_channels, 300);
    const Audio rest = engine.Render(1760);
    actual.insert(actual.end(), rest.begin(), rest.end());
    CHECK_AUDIO(actual, expected);
    CHECK_EQUAL(engine.Status().active_channels, 0);
    for (MajAudioChannel* const channel : channels) {
        MajAudio_ChannelDestroy(channel);
    }
}

// Renders a device until something is heard, and returns the callback in which that happens.
Audio PullUntilSound(TestEngine* engine) {
    for (int i = 0; i < 5000; ++i) {
        Audio audio = engine->Render(kCallback);
        if (std::any_of(audio.begin(), audio.end(), [](float sample) { return sample != 0; })) {
            return audio;
        }
        SleepMs(1);
    }
    CHECK(!"nothing was heard");
    return {};
}

void TestGroupWaitsForSlowDecoder() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions slow { 21, 48000 };
    slow.gate = std::make_shared<std::atomic<bool>>(true);
    MajAudioChannel* const stream = engine.Create(slow, MAJ_AUDIO_CHANNEL_STREAM);
    MajAudioChannel* const clip = engine.Create({ 22, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const other = engine.Create({ 23, 480 }, MAJ_AUDIO_CHANNEL_MEMORY);

    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelPlay(clip, 1));
    CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelPlay(stream, 1));
    // Nothing is submitted before the outermost end.
    CHECK_AUDIO(engine.Render(480), Silence(480));
    CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    CHECK_EQUAL(MajAudio_EngineEndGroup(engine.handle), MAJ_AUDIO_ERROR_ARGUMENT);

    CHECK_AUDIO(engine.Render(4800), Silence(4800));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(clip), 1);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(stream), 1);
    CHECK_NEAR(Position(clip), 0, 0);
    // A channel outside the group does not wait.
    CHECK_OK(MajAudio_ChannelPlay(other, 1));
    Audio expected = Silence(480);
    AddTrack(&expected, 0, 23, 0, 480);
    CHECK_AUDIO(engine.Render(480), expected);

    slow.gate->store(false);
    expected = Silence(kCallback);
    AddTrack(&expected, 0, 21, 0, kCallback);
    AddTrack(&expected, 0, 22, 0, kCallback);
    CHECK_AUDIO(PullUntilSound(&engine), expected);
    CHECK_EQUAL(engine.Status().starvations, 0);
    MajAudio_ChannelDestroy(stream);
    MajAudio_ChannelDestroy(clip);
    MajAudio_ChannelDestroy(other);
}

void TestGroupSurvivesLeavingMembers() {
    enum { kPause, kStop, kDestroy, kSeek, kLeaveCount };
    for (int leave = 0; leave < kLeaveCount; ++leave) {
        TestOutput* output = nullptr;
        TestEngine engine(&output);
        TrackOptions slow { 25, 48000 };
        slow.gate = std::make_shared<std::atomic<bool>>(true);
        MajAudioChannel* stream = engine.Create(slow, MAJ_AUDIO_CHANNEL_STREAM);
        MajAudioChannel* const clip = engine.Create({ 26, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
        CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
        CHECK_OK(MajAudio_ChannelPlay(stream, 1));
        CHECK_OK(MajAudio_ChannelPlay(clip, 1));
        CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
        CHECK_AUDIO(engine.Render(480), Silence(480));

        Audio expected = Silence(kCallback);
        AddTrack(&expected, 0, 26, 0, kCallback);
        if (leave == kPause) {
            CHECK_OK(MajAudio_ChannelPause(stream));
        } else if (leave == kStop) {
            CHECK_OK(MajAudio_ChannelStop(stream));
        } else if (leave == kDestroy) {
            // Destroying does not wait for the blocked decoder.
            MajAudio_ChannelDestroy(stream);
            stream = nullptr;
        } else {
            CHECK_OK(MajAudio_ChannelSetPosition(stream, 0.25));
            CHECK_AUDIO(engine.Render(480), Silence(480));
            slow.gate->store(false);
            AddTrack(&expected, 0, 25, 12000, kCallback);
        }
        CHECK_AUDIO(leave == kSeek ? PullUntilSound(&engine) : engine.Render(kCallback), expected);
        slow.gate->store(false);
        MajAudio_ChannelDestroy(stream);
        MajAudio_ChannelDestroy(clip);
    }
}

void TestGroupOfEverything() {
    // All commands of a group take effect in one callback, in their order.
    TestEngine engine;
    MajAudioChannel* const first = engine.Create({ 27, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const second = engine.Create({ 28, 48000 }, MAJ_AUDIO_CHANNEL_STREAM);
    CHECK_OK(MajAudio_ChannelPlay(first, 0));
    engine.Render(480);
    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelPause(first));
    CHECK_OK(MajAudio_ChannelSetPosition(second, 0.5));
    CHECK_OK(MajAudio_ChannelSetVolume(second, 0.25f));
    CHECK_OK(MajAudio_ChannelPlay(second, 0));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(first), 0);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(second), 1);
    CHECK_NEAR(Position(second), 24000, 0);
    Audio expected = Silence(240);
    AddTrack(&expected, 0, 27, 480, 240);
    CHECK_AUDIO(engine.Render(240), expected);
    CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    expected = Silence(480);
    AddTail(&expected, 0, 27, 720, 48000);
    AddTrack(&expected, 0, 28, 24000, 480, 0.25f);
    CHECK_AUDIO_NEAR(engine.Render(480), expected, 1e-6f);
    MajAudio_ChannelDestroy(first);
    MajAudio_ChannelDestroy(second);
}

void TestQueueOverflow() {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 29, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const other = engine.Create({ 30, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    const int capacity = maj_audio::CommandQueue::kCapacity;
    for (int i = 0; i < capacity - 1; ++i) {
        CHECK_OK(MajAudio_ChannelSetVolume(channel, i % 2 == 0 ? 0.5f : 0.25f));
    }
    // Of a group that does not fit completely, nothing is applied and nothing is reported.
    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelSetVolume(channel, 0.75f));
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 0.5));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_OK(MajAudio_ChannelPlay(other, 0));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    CHECK_EQUAL(MajAudio_EngineEndGroup(engine.handle), MAJ_AUDIO_ERROR_BUSY);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(other), 0);
    CHECK_NEAR(Position(channel), 0, 0);
    float volume = 0;
    CHECK_OK(MajAudio_ChannelGetVolume(channel, &volume));
    CHECK_EQUAL(volume, 0.5f);

    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_EQUAL(MajAudio_ChannelPlay(other, 0), MAJ_AUDIO_ERROR_BUSY);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(other), 0);
    Audio expected = Silence(240);
    AddTrack(&expected, 0, 29, 0, 240, 0.5f);
    CHECK_AUDIO_NEAR(engine.Render(240), expected, 1e-7f);
    CHECK_OK(MajAudio_ChannelPlay(other, 0));
    MajAudio_ChannelDestroy(channel);
    MajAudio_ChannelDestroy(other);
}

void TestLog() {
    char text[16];
    int32_t level = 0;
    CheckNoErrorsLogged();
    CHECK_EQUAL(MajAudio_ReadLog(&level, text, sizeof(text)), 0);
    maj_audio::Log(MAJ_AUDIO_LOG_WARNING, "%s", "abcdefghijklmn\xC3\xA9");
    maj_audio::Log(MAJ_AUDIO_LOG_INFO, "second %d", 2);
    // The two bytes of the last character do not fit together, so both are cut.
    CHECK_EQUAL(MajAudio_ReadLog(&level, text, sizeof(text)), 14);
    CHECK_EQUAL(level, MAJ_AUDIO_LOG_WARNING);
    CHECK_EQUAL(text[14], '\0');
    CHECK_EQUAL(MajAudio_ReadLog(&level, text, sizeof(text)), 8);
    CHECK_EQUAL(level, MAJ_AUDIO_LOG_INFO);
    for (int i = 0; i < 1000; ++i) {
        maj_audio::Log(MAJ_AUDIO_LOG_DEBUG, "%d", i);
    }
    CHECK_EQUAL(MajAudio_ReadLog(&level, text, sizeof(text)), 3);
    CHECK_EQUAL(std::atoi(text), 1000 - 256);
    while (MajAudio_ReadLog(&level, text, sizeof(text)) > 0) {
    }
}

} // namespace

int main() {
    for (const int32_t mode : { MAJ_AUDIO_CHANNEL_MEMORY, MAJ_AUDIO_CHANNEL_STREAM }) {
        TestStartIsExact(mode);
        TestMono(mode);
        TestPauseAndStop(mode);
        TestSeek(mode);
        TestLoop(mode, 3000, 0);
        TestLoop(mode, 10000, 700);
        TestLoop(mode, 30001, 0);
        TestEmptyTrack(mode);
    }
    TestLoop(MAJ_AUDIO_CHANNEL_MEMORY, 7 * 100, 5);
    TestRetrigger();
    TestVolume();
    TestMasterAndMatrix();
    TestClamp();
    TestManyChannels();
    TestGroupWaitsForSlowDecoder();
    TestGroupSurvivesLeavingMembers();
    TestGroupOfEverything();
    TestQueueOverflow();
    TestLog();
    CheckNoErrorsLogged();
    CHECK_EQUAL(live_decoders.load(), 0);
    return 0;
}
