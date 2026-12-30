// Runs the whole engine on the simulated OHAudio device. The music carries its own frame numbers, so the device knows which
// part of it can be heard, and the engine must say the same.
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>
#include <memory>
#include <optional>
#include <thread>

#include <dlfcn.h>

#include "decoder.h"
#include "device_test.h"
#include "engine_handles.h"
#include "fake_ohaudio/device.h"
#include "maj_audio.h"

#define MAJ_AUDIO_FAKE_OHAUDIO
#define dlopen(name, flags) (&fake::device)
#define dlsym(library, name) fake::FindSymbol(name)
#include "../src/output_ohaudio.cpp"
#undef dlopen
#undef dlsym

namespace {

using fake::device;

constexpr int64_t kMusicFrames = 60 * fake::kRate;
constexpr int64_t kDigit = 32768;

// The left sample holds the lower digit of the frame number, counted from one, and the right sample the upper digit. Both
// survive the conversion to 16 bits.
class NumberDecoder final : public maj_audio::Decoder {
public:
    int32_t Read(float* destination, int32_t frames) override {
        const auto count = static_cast<int32_t>(std::min<int64_t>(frames, kMusicFrames - frame_));
        for (int32_t index = 0; index < count; ++index) {
            const int64_t number = ++frame_;
            destination[2 * index] = static_cast<float>(number % kDigit) / 32767.0f;
            destination[2 * index + 1] = static_cast<float>(number / kDigit) / 32767.0f;
        }
        return count;
    }

    MajAudioResult Seek(int64_t frame) override {
        frame_ = frame;
        return MAJ_AUDIO_OK;
    }

private:
    int64_t frame_ = 0;
};

class NumberTrack final : public maj_audio::Track {
public:
    NumberTrack() {
        info_.struct_size = sizeof(info_);
        info_.sample_rate = fake::kRate;
        info_.channels = 2;
        info_.frame_count = kMusicFrames;
        info_.duration_seconds = static_cast<double>(kMusicFrames) / fake::kRate;
    }

    MajAudioResult CreateDecoder(int32_t, int32_t, std::unique_ptr<maj_audio::Decoder>* decoder) override {
        *decoder = std::make_unique<NumberDecoder>();
        return MAJ_AUDIO_OK;
    }
};

// Returns the frame number that these bytes of a callback contain, or zero for silence.
int64_t NumberIn(const fake::WriteRecord& record, bool is_float) {
    int64_t digits[2];
    if (is_float) {
        float samples[2];
        std::memcpy(samples, record.data.data(), sizeof(samples));
        digits[0] = std::lround(samples[0] * 32767.0f);
        digits[1] = std::lround(samples[1] * 32767.0f);
    } else {
        int16_t samples[2];
        std::memcpy(samples, record.data.data(), sizeof(samples));
        digits[0] = samples[0];
        digits[1] = samples[1];
    }
    return digits[1] * kDigit + digits[0];
}

// Returns the second of the music that leaves the device now, or nothing during silence.
std::optional<double> AudibleSecond() {
    std::optional<double> second;
    fake::WithRenderer([&](OH_AudioRenderer& renderer) {
        const int64_t position = renderer.HeardAt(maj_audio::MonotonicNow());
        const auto after = std::upper_bound(device.writes.begin(), device.writes.end(), position,
                                            [](int64_t frame, const fake::WriteRecord& record) { return frame < record.frame; });
        if (after == device.writes.begin()) {
            return;
        }
        const fake::WriteRecord& record = *(after - 1);
        const int64_t number = NumberIn(record, renderer.settings.format == AUDIOSTREAM_SAMPLE_F32LE);
        if (number > 0) {
            second = static_cast<double>(number - 1 + position - record.frame) / fake::kRate;
        }
    });
    return second;
}

void Sleep(int milliseconds) {
    std::this_thread::sleep_for(std::chrono::milliseconds(milliseconds));
}

template <typename Condition>
bool WaitFor(int64_t milliseconds, Condition condition) {
    const int64_t end = maj_audio::MonotonicNow() + milliseconds * fake::kMillisecond;
    while (!condition()) {
        if (maj_audio::MonotonicNow() > end) {
            return false;
        }
        Sleep(2);
    }
    return true;
}

void PrintLog() {
    char text[512];
    int32_t level = 0;
    while (MajAudio_ReadLog(&level, text, sizeof(text)) > 0) {
        std::printf("  %s\n", text);
    }
}

// A game that plays one piece of music.
struct Game {
    Game() {
        MajAudioEngineConfig config {};
        config.struct_size = sizeof(config);
        config.low_latency = 1;
        std::shared_ptr<maj_audio::Engine> created;
        result = maj_audio::Engine::Create(maj_audio::CreateDeviceOutput(config), fake::kRate, &created);
        if (result != MAJ_AUDIO_OK) {
            return;
        }
        engine = new MajAudioEngine { created };
        MajAudioTrack track { std::make_shared<NumberTrack>() };
        MajAudioChannelConfig channel_config {};
        channel_config.struct_size = sizeof(channel_config);
        channel_config.mode = MAJ_AUDIO_CHANNEL_STREAM;
        EXPECT(MajAudio_ChannelCreate(engine, &track, &channel_config, &music) == MAJ_AUDIO_OK, "ChannelCreate");
        EXPECT(MajAudio_ChannelPlay(music, 1) == MAJ_AUDIO_OK, "ChannelPlay");
    }

    ~Game() {
        MajAudio_ChannelDestroy(music);
        MajAudio_EngineDestroy(engine);
    }

    // Returns what the game follows: the heard second of the music, or nothing while it is unknown.
    std::optional<double> Heard() const {
        double second = 0;
        return MajAudio_ChannelGetHeardPosition(music, &second) == MAJ_AUDIO_OK ? std::optional(second) : std::nullopt;
    }

    MajAudioEngineStatus Status() const {
        MajAudioEngineStatus status {};
        status.struct_size = sizeof(status);
        EXPECT(MajAudio_EngineGetStatus(engine, &status) == MAJ_AUDIO_OK, "EngineGetStatus");
        return status;
    }

    bool HearsMusicWithin(int64_t milliseconds) const {
        return WaitFor(milliseconds, [&] { return Heard().value_or(0) > 0 && AudibleSecond(); });
    }

    MajAudioResult result = MAJ_AUDIO_OK;
    MajAudioEngine* engine = nullptr;
    MajAudioChannel* music = nullptr;
};

// Checks for a while that the game knows the position, and that it is the one that the device plays.
void CheckHeardPosition(const Game& game, int milliseconds) {
    double largest_error = 0;
    const int64_t end = maj_audio::MonotonicNow() + milliseconds * fake::kMillisecond;
    while (maj_audio::MonotonicNow() < end) {
        const std::optional<double> before = AudibleSecond();
        const std::optional<double> heard = game.Heard();
        const std::optional<double> after = AudibleSecond();
        if (!before || !heard || !after) {
            EXPECT(false, "device plays before %d and after %d, position known %d", before.has_value(), after.has_value(),
                   heard.has_value());
            return;
        }
        largest_error = std::max({ largest_error, *before - *heard, *heard - *after });
        Sleep(2);
    }
    EXPECT(largest_error < 0.001, "the position is wrong by %.1f ms", largest_error * 1000);
}

// ---------------------------------------------------------------------------------------------------------- Scenarios

void TestPlayback() {
    const Game game;
    EXPECT(game.result == MAJ_AUDIO_OK && game.HearsMusicWithin(500), "no music");
    CheckHeardPosition(game, 1500);
    const MajAudioEngineStatus status = game.Status();
    EXPECT(status.running && status.low_latency && status.reopen_count == 0, "running %d, low latency %d, %d reopens", status.running,
           status.low_latency, status.reopen_count);
}

// The device gets no callbacks for half a second and reports nothing about it.
void CheckStall(bool counts_silence) {
    device.counts_silence = counts_silence;
    const Game game;
    EXPECT(game.HearsMusicWithin(500), "no music");
    CheckHeardPosition(game, 500);
    const double lead_before = static_cast<double>(maj_audio::MonotonicNow()) / 1e9 - game.Heard().value_or(0);
    fake::Stall();
    Sleep(200);
    EXPECT(!WaitFor(300, [&] { return game.Heard().has_value(); }), "the game cannot notice the stall");
    fake::EndStall();
    EXPECT(WaitFor(600, [&] { return game.Heard().has_value(); }), "no position after the stall");
    CheckHeardPosition(game, 1000);
    const double lost = static_cast<double>(maj_audio::MonotonicNow()) / 1e9 - game.Heard().value_or(0) - lead_before;
    EXPECT(lost > 0.45 && lost < 0.8, "the music lost %.0f ms", lost * 1000);
    EXPECT(game.Status().reopen_count == (counts_silence ? 1 : 0), "%d reopens", game.Status().reopen_count);
}

void TestStall() {
    CheckStall(false);
}

void TestStallThatIsCounted() {
    CheckStall(true);
}

// A device for which one failed start used to end the search for a stream.
void TestLowLatencyPathDoesNotStart() {
    device.fast_path_starts = false;
    {
        const Game game;
        EXPECT(game.result == MAJ_AUDIO_OK, "result %d", game.result);
        if (game.result != MAJ_AUDIO_OK) {
            return;
        }
        EXPECT(game.HearsMusicWithin(500), "no music on the normal path");
        EXPECT(game.Status().running && !game.Status().low_latency && game.Status().reopen_count == 0, "wrong status");
    }
    device.fast_path_starts = true;
    const Game game;
    EXPECT(game.HearsMusicWithin(500) && game.Status().low_latency, "no low latency");
    device.fast_path_starts = false;
    fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
    EXPECT(WaitFor(500, [&] { return game.Status().reopen_count == 1; }), "not opened again on the normal path");
    EXPECT(game.HearsMusicWithin(500) && game.Status().running && !game.Status().low_latency, "no music after the error");
    CheckHeardPosition(game, 500);
}

// For example during a call. The game goes on without sound and gets it later.
void TestStartIsRefusedForNow() {
    device.failing_starts = 1000;
    const Game game;
    EXPECT(game.result == MAJ_AUDIO_OK, "result %d", game.result);
    if (game.result != MAJ_AUDIO_OK) {
        return;
    }
    const int64_t end = maj_audio::MonotonicNow() + 1000 * fake::kMillisecond;
    int failed_calls = 0;
    while (maj_audio::MonotonicNow() < end) {
        // More calls than the queue to the audio thread can hold.
        for (int call = 0; call < 50; ++call) {
            failed_calls += MajAudio_ChannelSetVolume(game.music, 1) != MAJ_AUDIO_OK;
        }
        Sleep(2);
    }
    const MajAudioEngineStatus status = game.Status();
    EXPECT(failed_calls == 0, "%d calls failed", failed_calls);
    EXPECT(!status.running && !status.low_latency && status.sample_rate == fake::kRate && status.latency_seconds < 0,
           "running %d, low latency %d, %d Hz, latency %.3f s", status.running, status.low_latency, status.sample_rate,
           status.latency_seconds);
    EXPECT(!game.Heard() && MajAudio_ChannelIsPlaying(game.music) == 1, "a position without a device");
    device.failing_starts = 0;
    EXPECT(game.HearsMusicWithin(2000), "no music after the start became possible");
    CheckHeardPosition(game, 500);
    EXPECT(game.Status().running && game.Status().low_latency && game.Status().reopen_count == 0, "wrong status");
}

void TestNoDevice() {
    device.failing_creations = 1000;
    const Game game;
    EXPECT(game.result == MAJ_AUDIO_ERROR_DEVICE, "result %d", game.result);
}

// The sanitizers see whether a late callback finds memory of the engine.
void TestCallbacksAfterDestruction() {
    device.joins_callbacks = false;
    {
        const Game game;
        EXPECT(game.HearsMusicWithin(500), "no music");
        device.failing_starts = 1;
        fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
        EXPECT(WaitFor(500, [&] { return game.Status().reopen_count == 1; }), "not opened again");
    }
    const int streams = static_cast<int>(device.stream_count());
    // The stream that was never started has no callbacks.
    EXPECT(WaitFor(1000, [&] { return device.late_callbacks == streams - 1; }), "%d late callbacks of %d streams",
           device.late_callbacks.load(), streams);
    EXPECT(device.loud_late_callbacks == 0, "%d late callbacks were not silent", device.loud_late_callbacks.load());
}

// A notification sound pauses the game and lets it go on before the monitor looks again.
void TestShortInterruption() {
    const Game game;
    EXPECT(game.HearsMusicWithin(500), "no music");
    CheckHeardPosition(game, 500);
    const double lead_before = static_cast<double>(maj_audio::MonotonicNow()) / 1e9 - game.Heard().value_or(0);
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_RESUME);
    EXPECT(WaitFor(200, [&] { return !game.Heard().has_value(); }), "the game cannot notice the interruption");
    EXPECT(WaitFor(400, [&] { return game.Heard().has_value(); }), "the interruption did not end");
    CheckHeardPosition(game, 500);
    const double lost = static_cast<double>(maj_audio::MonotonicNow()) / 1e9 - game.Heard().value_or(0) - lead_before;
    EXPECT(lost < 0.2, "the music lost %.0f ms", lost * 1000);
}

constexpr Scenario kScenarios[] = {
    { "playback", TestPlayback },
    { "stall", TestStall },
    { "stall that is counted", TestStallThatIsCounted },
    { "low-latency path does not start", TestLowLatencyPathDoesNotStart },
    { "start is refused for now", TestStartIsRefusedForNow },
    { "no device", TestNoDevice },
    { "callbacks after the destruction", TestCallbacksAfterDestruction },
    { "short interruption", TestShortInterruption },
};

} // namespace

int main() {
    return RunScenarios(kScenarios, PrintLog);
}
