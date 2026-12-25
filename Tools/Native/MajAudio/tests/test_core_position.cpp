// The position clock: requested, mixed and heard positions.
#include "engine_history.h"
#include "test_core_support.h"

using namespace test;

namespace {

constexpr int32_t kLatency = 1000;

void TestHeardPosition(int32_t mode) {
    TestEngine engine(kLatency);
    MajAudioChannel* const channel = engine.Create({ 1, 20000 }, mode);
    CHECK_NEAR(Heard(channel), 0, 0);
    engine.Render(2400);
    CHECK_NEAR(engine.Status().latency_seconds * kRate, kLatency, 1e-3);

    // The start: heard as position zero until the latency has passed.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_NEAR(Heard(channel), 0, 0);
    CHECK_NEAR(Position(channel), 0, 0);
    for (int64_t mixed = 240; mixed <= 4800; mixed += 240) {
        engine.Render(240);
        CHECK_NEAR(Position(channel), static_cast<double>(mixed), 1e-6);
        CHECK_NEAR(Heard(channel), static_cast<double>(std::max<int64_t>(mixed - kLatency, 0)), 1e-6);
    }

    // The pause: the sound goes on for the latency, and then the position settles.
    CHECK_OK(MajAudio_ChannelPause(channel));
    for (int64_t since = 240; since <= 2400; since += 240) {
        engine.Render(240);
        CHECK_NEAR(Position(channel), 4800, 1e-6);
        CHECK_NEAR(Heard(channel), static_cast<double>(4800 - std::max<int64_t>(kLatency - since, 0)), 1e-6);
    }
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(480);
    CHECK_NEAR(Heard(channel), 4800, 1e-6);
    engine.Render(960);
    CHECK_NEAR(Heard(channel), 4800 + 1440 - kLatency, 1e-6);

    // A seek while playing follows the sound; the requested position shows at once elsewhere.
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 10000.0 / kRate));
    CHECK_NEAR(Position(channel), 10000, 1e-6);
    CHECK_NEAR(Heard(channel), 6240 - kLatency, 1e-6);
    engine.Render(480);
    CHECK_NEAR(Heard(channel), 6240 - kLatency + 480, 1e-6);
    engine.Render(960);
    CHECK_NEAR(Heard(channel), 10000 + 1440 - kLatency, 1e-6);

    // A restart is not preceded by positions of the old playback.
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    CHECK_NEAR(Heard(channel), 0, 0);
    engine.Render(480);
    CHECK_NEAR(Heard(channel), 0, 0);
    engine.Render(960);
    CHECK_NEAR(Heard(channel), 1440 - kLatency, 1e-6);

    // The end.
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 19900.0 / kRate));
    engine.Render(960);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_NEAR(Position(channel), 20000, 1e-6);
    engine.Render(80);
    CHECK_NEAR(Heard(channel), 19940, 1e-6);
    engine.Render(960);
    CHECK_NEAR(Heard(channel), 20000, 1e-6);
    MajAudio_ChannelDestroy(channel);
}

void TestHeardLoop(int32_t mode) {
    TestEngine engine(kLatency);
    MajAudioChannel* const channel = engine.Create({ 1, 5000 }, mode, 700.0 / kRate);
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    for (int64_t mixed = 250; mixed < 30000; mixed += 250) {
        engine.Render(250, 250);
        const auto on_timeline = [](int64_t frame) {
            return static_cast<double>(frame < 5700 ? frame : 700 + (frame - 700) % 5000);
        };
        CHECK_NEAR(Position(channel), on_timeline(mixed), 1e-6);
        CHECK_NEAR(Heard(channel), on_timeline(std::max<int64_t>(mixed - kLatency, 0)), 1e-6);
    }
    MajAudio_ChannelDestroy(channel);
}

void TestRequestedState() {
    TestEngine engine(kLatency);
    MajAudioChannel* const channel = engine.Create({ 1, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    // Several requests before any callback: the latest ones count.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 0.5));
    CHECK_NEAR(Heard(channel), 24000, 1e-6);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    CHECK_OK(MajAudio_ChannelPause(channel));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    CHECK_NEAR(Position(channel), 24000, 1e-6);
    CHECK_OK(MajAudio_ChannelStop(channel));
    CHECK_NEAR(Position(channel), 0, 0);
    engine.Render(240);
    CHECK_NEAR(Position(channel), 0, 0);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);

    // A seek back that is requested while the last frames are mixed does not stop the channel.
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 47900.0 / kRate));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(50, 50);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 0.25));
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    engine.Render(240);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    CHECK_NEAR(Position(channel), 12240, 1e-6);
    MajAudio_ChannelDestroy(channel);
}

// The channel ends after the caller looked at it, but before the command arrives. A group makes that moment reproducible.
void TestCommandsAfterTheEnd(int32_t mode) {
    TestEngine engine(kLatency);
    MajAudioChannel* const channel = engine.Create({ 1, 3000 }, mode);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(480);
    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 1000.0 / kRate));
    engine.Render(4800);
    CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    Audio expected(2 * 480);
    AddTrack(&expected, 0, 1, 1000, 480);
    CHECK_AUDIO(engine.Render(480), expected);
    CHECK_NEAR(Position(channel), 1480, 1e-6);

    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(4800);
    CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    expected.assign(expected.size(), 0);
    AddTrack(&expected, 0, 1, 0, 480);
    CHECK_AUDIO(engine.Render(480), expected);
    CHECK_NEAR(Position(channel), 480, 1e-6);
    // Later commands still work after the audio thread restarted the channel on its own.
    CHECK_OK(MajAudio_ChannelStop(channel));
    engine.Render(480);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_AUDIO(engine.Render(480), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestDeviceClock() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    double seconds = 0;
    CHECK_EQUAL(MajAudio_ChannelGetHeardPosition(channel, &seconds), MAJ_AUDIO_ERROR_UNAVAILABLE);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(48000);
    CHECK_EQUAL(MajAudio_ChannelGetHeardPosition(channel, &seconds), MAJ_AUDIO_ERROR_UNAVAILABLE);
    CHECK(engine.Status().latency_seconds < 0);

    // The clock is extrapolated to now.
    const int64_t reference = maj_audio::MonotonicNow();
    output->clock_frame = 10000;
    output->clock_time_ns = reference;
    output->clock_known = true;
    SleepMs(20);
    const double before = 10000 + static_cast<double>(maj_audio::MonotonicNow() - reference) * kRate / 1e9;
    const double heard = Heard(channel);
    const double after = 10000 + static_cast<double>(maj_audio::MonotonicNow() - reference) * kRate / 1e9;
    CHECK(heard >= before - 1e-3 && heard <= after + 1e-3);
    // But never beyond what was rendered.
    output->clock_time_ns = reference - 10000000000;
    CHECK_NEAR(Heard(channel), 48000, 1e-6);
    MajAudio_ChannelDestroy(channel);
}

void TestCallbackAfterSkippedFrames() {
    // An output that skips frames must not shift the positions.
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(480);
    output->next_frame += 1000;
    Audio expected(960);
    AddTrack(&expected, 0, 1, 480, 480);
    CHECK_AUDIO(engine.Render(480), expected);
    CHECK_NEAR(Position(channel), 960, 1e-6);
    MajAudio_ChannelDestroy(channel);
}

void TestCallbackWhileTheMixerIsBusy() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(480);
    // A time to come stops the clock at the frames that the test sets.
    output->clock_time_ns = maj_audio::MonotonicNow() + 3600000000000;
    output->clock_known = true;
    {
        const BusyMixer busy(engine.handle);
        Audio unused(2 * kCallback);
        output->Pull(unused.data(), kCallback, 48000);
        CHECK_NEAR(Position(channel), 480, 1e-6);
        output->clock_frame = 600;
        CHECK_NEAR(Heard(channel), 480, 1e-6);
    }
    Audio expected(2 * 480);
    AddTrack(&expected, 0, 1, 480, 480);
    CHECK_AUDIO(engine.Render(480), expected);
    CHECK_NEAR(Position(channel), 960, 1e-6);
    // The position rests while the frames of the silent callback are heard: 480 to 720.
    const double heard[][2] = { { 400, 400 }, { 480, 480 }, { 600, 480 }, { 719, 480 }, { 720, 480 }, { 800, 560 }, { 1200, 960 } };
    for (const auto& [frame, position] : heard) {
        output->clock_frame = frame;
        CHECK_NEAR(Heard(channel), position, 1e-6);
    }
    MajAudio_ChannelDestroy(channel);
}

void TestHistoryIsNeverTorn() {
    // For one distant frame, entry i gives the position i, but any mixture of two entries gives something absurd.
    constexpr int64_t kDistantFrame = int64_t { 1 } << 30;
    // A short history is overwritten all the time.
    maj_audio::PositionHistory history(2);
    std::atomic<int64_t> newest { 0 };
    std::atomic<bool> stop { false };
    std::atomic<int64_t> lookups { 0 };
    history.Push(0, 0, 0, false);
    std::vector<std::thread> readers;
    for (int i = 0; i < 3; ++i) {
        readers.emplace_back([&] {
            while (!stop.load()) {
                const int64_t low = newest.load();
                const double position = history.PositionAt(static_cast<double>(kDistantFrame));
                CHECK(position >= static_cast<double>(low) && position <= static_cast<double>(newest.load() + 1));
                ++lookups;
            }
        });
    }
    for (int64_t i = 1; i < 2000000 || lookups.load() < 1000; ++i) {
        const auto rate = static_cast<double>(1 + i % 7);
        history.Push(i, static_cast<double>(i) - static_cast<double>(kDistantFrame - i) * rate, rate, false);
        newest.store(i);
    }
    stop.store(true);
    for (std::thread& reader : readers) {
        reader.join();
    }
}

} // namespace

int main() {
    for (const int32_t mode : { MAJ_AUDIO_CHANNEL_MEMORY, MAJ_AUDIO_CHANNEL_STREAM }) {
        TestHeardPosition(mode);
        TestHeardLoop(mode);
    }
    TestCommandsAfterTheEnd(MAJ_AUDIO_CHANNEL_MEMORY);
    TestCommandsAfterTheEnd(MAJ_AUDIO_CHANNEL_STREAM);
    TestRequestedState();
    TestDeviceClock();
    TestCallbackAfterSkippedFrames();
    TestCallbackWhileTheMixerIsBusy();
    TestHistoryIsNeverTorn();
    CheckNoErrorsLogged();
    return 0;
}
