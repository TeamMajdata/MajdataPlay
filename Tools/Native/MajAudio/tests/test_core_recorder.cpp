// Recorders: what they capture, gaps, a slow reader, and the time at which the capture was heard.
#include "test_core_support.h"

using namespace test;

namespace {

class TestRecorder {
public:
    TestRecorder(const TestEngine& engine, int32_t capacity) { CHECK_OK(MajAudio_RecorderCreate(engine.handle, capacity, &handle)); }
    ~TestRecorder() { MajAudio_RecorderDestroy(handle); }

    Audio Read(int32_t frames = 100000) {
        Audio audio(static_cast<size_t>(2 * frames));
        const int32_t count = MajAudio_RecorderRead(handle, audio.data(), frames);
        CHECK(count >= 0);
        audio.resize(static_cast<size_t>(2 * count));
        return audio;
    }

    MajAudioRecorderStatus Status() const {
        MajAudioRecorderStatus status {};
        status.struct_size = sizeof(status);
        CHECK_OK(MajAudio_RecorderGetStatus(handle, &status));
        return status;
    }

    MajAudioRecorder* handle = nullptr;
};

Audio Track(int64_t from, int64_t frames) {
    Audio audio(static_cast<size_t>(2 * frames));
    AddTrack(&audio, 0, 1, from, frames);
    return audio;
}

void Append(Audio* audio, const Audio& other) {
    audio->insert(audio->end(), other.begin(), other.end());
}

void TestCapture() {
    TestEngine engine(700);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    TestRecorder first(engine, 5000);
    TestRecorder second(engine, 5000);
    CHECK_EQUAL(first.Status().recording, 0);
    CHECK_OK(MajAudio_RecorderStart(first.handle));
    CHECK_OK(MajAudio_RecorderStart(first.handle));
    CHECK_EQUAL(first.Status().recording, 1);
    CHECK_NEAR(first.Status().playback_delay_seconds, 0, 0);
    // The recorders get the mix before the master volume.
    CHECK_OK(MajAudio_EngineSetMasterVolume(engine.handle, 0.25f));
    engine.Render(480);
    CHECK_OK(MajAudio_RecorderStart(second.handle));
    engine.Render(480);
    CHECK_AUDIO(first.Read(100), Track(0, 100));
    CHECK_AUDIO(first.Read(), Track(100, 860));
    CHECK_AUDIO(first.Read(), Audio());
    CHECK_AUDIO(second.Read(), Track(480, 480));
    // The first captured frame is heard after the latency.
    CHECK_NEAR(first.Status().playback_delay_seconds * kRate, 700, 1e-3);
    CHECK_NEAR(second.Status().playback_delay_seconds * kRate, 700, 1e-3);

    // What was captured stays readable after the stop, until the next start discards it.
    engine.Render(240);
    CHECK_OK(MajAudio_RecorderStop(first.handle));
    CHECK_EQUAL(first.Status().recording, 0);
    engine.Render(240);
    CHECK_AUDIO(first.Read(), Track(960, 240));
    CHECK_OK(MajAudio_RecorderStop(second.handle));
    CHECK_OK(MajAudio_RecorderStart(second.handle));
    CHECK_AUDIO(second.Read(), Audio());
    engine.Render(240);
    CHECK_AUDIO(second.Read(), Track(1440, 240));
    MajAudio_ChannelDestroy(channel);
}

void TestMatrixAndSilence() {
    TestEngine engine;
    TestRecorder recorder(engine, 5000);
    const float swap[] = { 0, 1, 1, 0 };
    CHECK_OK(MajAudio_EngineSetOutputMatrix(engine.handle, swap));
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    CHECK_AUDIO(engine.Render(240), Audio(480));
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(240);
    Audio expected(480);
    Audio swapped = Track(0, 240);
    for (size_t i = 0; i < swapped.size(); i += 2) {
        std::swap(swapped[i], swapped[i + 1]);
    }
    Append(&expected, swapped);
    CHECK_AUDIO(recorder.Read(), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestGaps() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TestRecorder recorder(engine, 5000);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    Audio unused(2 * kCallback);
    // A gap before the first captured frame lies before the recording.
    output->Pull(unused.data(), kCallback, 333);
    output->Pull(unused.data(), kCallback, 1000);
    output->Pull(unused.data(), kCallback);
    Audio expected = Track(0, kCallback);
    Append(&expected, Audio(2000));
    Append(&expected, Track(kCallback, 2 * kCallback));
    CHECK_AUDIO(recorder.Read(), expected);
    CHECK_EQUAL(recorder.Status().silent_frames, 1000);
    CHECK_EQUAL(recorder.Status().dropped_frames, 0);
    MajAudio_ChannelDestroy(channel);
}

void TestGapsWhileTheMixerIsBusy() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TestRecorder recorder(engine, 5000);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    engine.Render(kCallback);
    Audio silence(2 * kCallback, 7.0f);
    {
        // Two callbacks that report gaps cannot mix. What they lost is silence in the recording, as it was in the output.
        const BusyMixer busy(engine.handle);
        output->Pull(silence.data(), kCallback, 1000);
        CHECK_AUDIO(silence, Audio(silence.size()));
        output->Pull(silence.data(), kCallback, 300);
        CHECK_AUDIO(silence, Audio(silence.size()));
    }
    engine.Render(2 * kCallback);
    Audio expected = Track(0, kCallback);
    Append(&expected, Audio(2 * (1300 + 2 * kCallback)));
    Append(&expected, Track(kCallback, 2 * kCallback));
    CHECK_AUDIO(recorder.Read(), expected);
    CHECK_EQUAL(recorder.Status().silent_frames, 1300 + 2 * kCallback);
    CHECK_EQUAL(recorder.Status().dropped_frames, 0);
    MajAudio_ChannelDestroy(channel);
}

void TestSlowReader() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TestRecorder recorder(engine, 1000);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    // Four callbacks fit, the others are lost as a whole.
    engine.Render(6 * kCallback);
    CHECK_EQUAL(recorder.Status().dropped_frames, 2 * kCallback);
    CHECK_AUDIO(recorder.Read(4 * kCallback), Track(0, 4 * kCallback));
    // Silence takes their place, so later frames are where they belong.
    engine.Render(kCallback);
    Audio expected(2 * 2 * kCallback);
    Append(&expected, Track(6 * kCallback, kCallback));
    CHECK_AUDIO(recorder.Read(), expected);
    CHECK_EQUAL(recorder.Status().dropped_frames, 2 * kCallback);
    CHECK_EQUAL(recorder.Status().silent_frames, 0);

    // A gap that exceeds the buffer is delivered in parts.
    Audio unused(2 * kCallback);
    output->Pull(unused.data(), kCallback, 2500);
    CHECK_AUDIO(recorder.Read(), Audio(2000));
    output->Pull(unused.data(), kCallback);
    CHECK_AUDIO(recorder.Read(), Audio(2000));
    output->Pull(unused.data(), kCallback);
    CHECK_AUDIO(recorder.Read(), Audio(2 * (500 + 2 * kCallback)));
    output->Pull(unused.data(), kCallback);
    expected = Audio(2 * kCallback);
    Append(&expected, Track(10 * kCallback, kCallback));
    CHECK_AUDIO(recorder.Read(), expected);

    // The next start clears the counters.
    CHECK_OK(MajAudio_RecorderStop(recorder.handle));
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    CHECK_EQUAL(recorder.Status().dropped_frames, 0);
    engine.Render(kCallback);
    CHECK_EQUAL(recorder.Status().dropped_frames, 0);
    CHECK_AUDIO(recorder.Read(), Track(11 * kCallback, kCallback));
    MajAudio_ChannelDestroy(channel);
}

void TestDelayWithLateClock() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TestRecorder recorder(engine, 48000);
    engine.Render(480);
    const int64_t before = maj_audio::MonotonicNow();
    CHECK_OK(MajAudio_RecorderStart(recorder.handle));
    const int64_t after = maj_audio::MonotonicNow();
    SleepMs(10);
    engine.Render(kCallback);
    // Without a clock, the delay covers the wait for the first callback.
    const double provisional = recorder.Status().playback_delay_seconds;
    CHECK(provisional >= 0.009 && provisional <= static_cast<double>(maj_audio::MonotonicNow() - before) / 1e9);
    engine.Render(kCallback);
    CHECK_NEAR(recorder.Status().playback_delay_seconds, provisional, 0);
    Audio unused(2 * kCallback);
    output->Pull(unused.data(), kCallback, 1000);
    {
        // The output counts the frames of a callback that cannot mix, but not the gap that this callback reports.
        const BusyMixer busy(engine.handle);
        output->Pull(unused.data(), kCallback, 500);
    }

    // Frame 1440 is heard 100 ms after the start. The capture began at frame 480, and 1500 frames were lost in between.
    output->clock_frame = 1440;
    output->clock_time_ns = after + 100000000;
    output->clock_known = true;
    engine.Render(kCallback);
    const double expected = 0.1 - (960.0 + 1500.0) / kRate;
    const double delay = recorder.Status().playback_delay_seconds;
    CHECK(delay >= expected - 1e-9 && delay <= expected + static_cast<double>(after - before) / 1e9 + 1e-9);
    // Stable from then on, whatever the clock says.
    output->clock_time_ns = after + 200000000;
    engine.Render(kCallback);
    CHECK_NEAR(recorder.Status().playback_delay_seconds, delay, 0);
}

} // namespace

int main() {
    TestCapture();
    TestMatrixAndSilence();
    TestGaps();
    TestGapsWhileTheMixerIsBusy();
    TestSlowReader();
    TestDelayWithLateClock();
    return 0;
}
