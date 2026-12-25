// Runs the OpenHarmony output against a simulated OHAudio library. Every scenario has a process of its own, because the
// simulated device is global and runs in real time.
#include <algorithm>
#include <atomic>
#include <cmath>
#include <limits>
#include <mutex>
#include <random>
#include <string>
#include <thread>
#include <vector>

#include <dlfcn.h>
#include <sys/wait.h>
#include <unistd.h>

#include "device_test.h"
#include "fake_ohaudio/device.h"
#include "log.h"

#define MAJ_AUDIO_FAKE_OHAUDIO
#define dlopen(name, flags) (&fake::device)
#define dlsym(library, name) fake::FindSymbol(name)
#include "../src/output_ohaudio.cpp"
#undef dlopen
#undef dlsym

namespace maj_audio {

int64_t MonotonicNow() {
    timespec time {};
    clock_gettime(CLOCK_MONOTONIC, &time);
    return static_cast<int64_t>(time.tv_sec) * 1'000'000'000 + time.tv_nsec;
}

namespace {

std::mutex log_mutex;
std::vector<std::string> log_lines;

bool Logged(const char* text) {
    const std::lock_guard<std::mutex> lock(log_mutex);
    return std::any_of(log_lines.begin(), log_lines.end(),
                       [&](const std::string& line) { return line.find(text) != std::string::npos; });
}

} // namespace

void Log(MajAudioLogLevel, const char* format, ...) {
    char text[512];
    va_list arguments;
    va_start(arguments, format);
    std::vsnprintf(text, sizeof(text), format, arguments);
    va_end(arguments);
    const std::lock_guard<std::mutex> lock(log_mutex);
    log_lines.emplace_back(text);
}

namespace {

using fake::device;

struct Gap {
    int64_t frames;
    // The time since the previous audio ended, as the source saw it.
    double expected_frames;
};

// Checks that every callback continues where the previous one ended.
class TestSource final : public OutputSource {
public:
    void Render(float* destination, int32_t frames, int64_t first_frame, int64_t gap_frames) override {
        const int64_t now = MonotonicNow();
        if (rendering_.exchange(true)) {
            ++overlaps;
        }
        if (first_frame != next_frame) {
            ++jumps;
        }
        const bool new_stream = device.starts != stream_number_;
        if (new_stream) {
            stream_number_ = device.starts.load();
            const std::lock_guard<std::mutex> lock(mutex_);
            stream_first_frame_ = first_frame;
            gaps_.push_back({ gap_frames, static_cast<double>(now - end_ns_) * fake::kRate / 1e9 });
        } else if (gap_frames != 0) {
            ++misplaced_gaps;
        }
        for (int32_t index = 0; index < frames * 2; ++index) {
            const size_t sample = static_cast<size_t>(first_frame * 2 + index);
            destination[index] = sample < pattern.size() ? pattern[sample] : 0.0f;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(render_ms));
        end_ns_ = now + frames * 1'000'000'000LL / fake::kRate;
        next_frame = first_frame + frames;
        largest_part = std::max<int32_t>(largest_part, frames);
        ++callbacks;
        rendering_ = false;
    }

    int64_t stream_first_frame() {
        const std::lock_guard<std::mutex> lock(mutex_);
        return stream_first_frame_;
    }

    std::vector<Gap> gaps() {
        const std::lock_guard<std::mutex> lock(mutex_);
        return gaps_;
    }

    bool rendering() const { return rendering_; }

    std::vector<float> pattern;
    std::atomic<int> render_ms { 0 };
    std::atomic<int64_t> next_frame { 0 };
    std::atomic<int32_t> largest_part { 0 };
    std::atomic<int> callbacks { 0 };
    std::atomic<int> overlaps { 0 };
    std::atomic<int> jumps { 0 };
    std::atomic<int> misplaced_gaps { 0 };

private:
    std::atomic<int> stream_number_ { 0 };
    std::atomic<bool> rendering_ { false };
    std::atomic<int64_t> end_ns_ { 0 };
    std::mutex mutex_;
    int64_t stream_first_frame_ = 0;
    std::vector<Gap> gaps_;
};

struct Player {
    explicit Player(bool low_latency = true, int32_t callback_frames = 0) {
        MajAudioEngineConfig config {};
        config.low_latency = low_latency;
        config.callback_frames = callback_frames;
        output = CreateDeviceOutput(config);
    }

    ~Player() {
        output->Stop();
        const int callbacks = source.callbacks;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
        EXPECT(source.callbacks == callbacks, "callbacks after Stop");
        EXPECT(source.overlaps == 0, "%d overlapping callbacks", source.overlaps.load());
        EXPECT(source.jumps == 0, "%d discontinuities of first_frame", source.jumps.load());
        EXPECT(source.misplaced_gaps == 0, "%d gaps within a stream", source.misplaced_gaps.load());
        EXPECT(source.gaps().empty() || source.gaps().front().frames == 0, "a gap before the first stream");
        EXPECT(device.living_renderers == 0, "%d renderers were not released", device.living_renderers.load());
        OutputClock clock;
        EXPECT(!output->GetClock(&clock), "a clock after Stop");
        EXPECT(!output->GetStatus().running, "running after Stop");
    }

    TestSource source;
    std::unique_ptr<Output> output;
};

template <typename Condition>
bool WaitFor(int64_t milliseconds, Condition condition) {
    const int64_t end = MonotonicNow() + milliseconds * fake::kMillisecond;
    while (!condition()) {
        if (MonotonicNow() > end) {
            return false;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(2));
    }
    return true;
}

void Sleep(int milliseconds) {
    std::this_thread::sleep_for(std::chrono::milliseconds(milliseconds));
}

bool HasClock(const Player& player) {
    OutputClock clock;
    return player.output->GetClock(&clock);
}

bool ReopensTo(Player& player, int count, int64_t milliseconds) {
    return WaitFor(milliseconds, [&] { return player.output->GetStatus().reopen_count == count && HasClock(player); });
}

// Compares the clock with what the simulated device really plays, and checks that it never runs backwards. When a busy
// computer delays a callback, the device cannot play more than was rendered before.
void CheckClock(Player& player, int milliseconds) {
    double largest_error = 0;
    double previous = 0;
    int backward_steps = 0;
    const int64_t end = MonotonicNow() + milliseconds * fake::kMillisecond;
    while (MonotonicNow() < end) {
        OutputClock clock {};
        const auto rendered_before = static_cast<double>(player.source.next_frame);
        if (!player.output->GetClock(&clock)) {
            EXPECT(false, "the clock got lost");
            return;
        }
        const auto rendered_after = static_cast<double>(player.source.next_frame);
        fake::WithRenderer([&](OH_AudioRenderer& renderer) {
            const double truth = static_cast<double>(player.source.stream_first_frame())
                                 + static_cast<double>(clock.time_ns - renderer.count_from_ns) * fake::kRate / 1e9;
            const double too_early = clock.frame - std::min(truth, rendered_after);
            const double too_late = std::min(truth, rendered_before) - clock.frame;
            largest_error = std::max({ largest_error, too_early / 48, too_late / 48 });
        });
        backward_steps += clock.frame < previous;
        previous = clock.frame;
        Sleep(1);
    }
    EXPECT(largest_error < 0.5, "the clock is wrong by %.3f ms", largest_error);
    EXPECT(backward_steps == 0, "%d backward steps", backward_steps);
}

void CheckLastGap(Player& player, double shortest_ms, double longest_ms) {
    const std::vector<Gap> gaps = player.source.gaps();
    EXPECT(!gaps.empty(), "no gap was reported");
    if (gaps.empty()) {
        return;
    }
    const double gap_ms = static_cast<double>(gaps.back().frames) / 48;
    EXPECT(std::abs(static_cast<double>(gaps.back().frames) - gaps.back().expected_frames) < 48, "gap %.1f ms instead of %.1f ms", gap_ms,
           gaps.back().expected_frames / 48);
    EXPECT(gap_ms >= shortest_ms && gap_ms <= longest_ms, "gap of %.1f ms, expected %.0f to %.0f", gap_ms, shortest_ms, longest_ms);
}

// ---------------------------------------------------------------------------------------------------------- Scenarios

void TestFastPath() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    EXPECT(WaitFor(300, [&] { return HasClock(player); }), "no clock after 300 ms");
    Sleep(300);
    const OutputStatus status = player.output->GetStatus();
    EXPECT(status.running && status.low_latency, "running %d, low latency %d", status.running, status.low_latency);
    EXPECT(status.sample_rate == 48000 && status.callback_frames == 240, "%d Hz, %d frames", status.sample_rate, status.callback_frames);
    EXPECT(device.streams.size() == 1 && device.streams[0].format == AUDIOSTREAM_SAMPLE_S16LE, "%zu streams", device.streams.size());
    fake::WithRenderer([](OH_AudioRenderer& renderer) { renderer.underflows = 3; });
    CheckClock(player, 1000);
    // One callback that takes longer than the device can bridge.
    player.source.render_ms = 40;
    Sleep(10);
    player.source.render_ms = 0;
    CheckClock(player, 500);
    EXPECT(player.output->GetStatus().underruns == 3, "%d underruns", player.output->GetStatus().underruns);
    EXPECT(player.output->GetStatus().reopen_count == 0, "reopened %d times", player.output->GetStatus().reopen_count);
    EXPECT(Logged("S16LE, 48000 Hz, latency mode fast, fast status fast, 240 frames"), "the stream is not described");
}

// The oldest supported system: neither float samples nor any of the newer functions.
void TestOldSystem() {
    device.api_level = 13;
    device.supports_float = false;
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(600);
    EXPECT(player.output->GetStatus().low_latency, "low latency");
    CheckClock(player, 500);
    fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
    EXPECT(ReopensTo(player, 1, 1000), "not opened again after an error");
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
    EXPECT(WaitFor(500, [&] { return !player.output->GetStatus().running; }), "running while interrupted");
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_RESUME);
    EXPECT(WaitFor(500, [&] { return player.output->GetStatus().running; }), "not running after the interruption");
    device.has_fast_path = false;
    fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
    EXPECT(ReopensTo(player, 2, 2000), "not opened again after a second error");
    EXPECT(!player.output->GetStatus().low_latency, "low latency without a low-latency path");
}

void TestNoFastPath() {
    device.has_fast_path = false;
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(1500);
    const OutputStatus status = player.output->GetStatus();
    EXPECT(status.running && !status.low_latency, "running %d, low latency %d", status.running, status.low_latency);
    EXPECT(status.callback_frames == 240 && status.reopen_count == 0, "%d frames, %d reopens", status.callback_frames, status.reopen_count);
    EXPECT(device.streams.back().format == AUDIOSTREAM_SAMPLE_F32LE, "format %d", device.streams.back().format);
    CheckClock(player, 300);
}

// The system claims the low-latency mode at first and refuses it later.
void TestLateRefusal() {
    device.has_fast_path = false;
    device.mode_is_honest = false;
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    EXPECT(ReopensTo(player, 1, 1000), "not opened again");
    Sleep(2500);
    const OutputStatus status = player.output->GetStatus();
    EXPECT(!status.low_latency && status.reopen_count == 1, "low latency %d, %d reopens", status.low_latency, status.reopen_count);
    EXPECT(device.stream_count() == 2 && device.streams.back().format == AUDIOSTREAM_SAMPLE_F32LE, "%zu streams", device.stream_count());
}

void TestNormalPathRequested() {
    Player player(false, 480);
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(1200);
    const OutputStatus status = player.output->GetStatus();
    EXPECT(!status.low_latency && status.callback_frames == 480, "low latency %d, %d frames", status.low_latency, status.callback_frames);
    EXPECT(device.stream_count() == 1 && device.streams[0].requested_mode == AUDIOSTREAM_LATENCY_MODE_NORMAL
               && device.streams[0].format == AUDIOSTREAM_SAMPLE_F32LE,
           "%zu streams", device.stream_count());
}

void TestStartFailures() {
    device.failing_creations = 100;
    {
        Player player;
        EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_ERROR_DEVICE, "creation failed");
    }
    device.failing_creations = 0;
    device.failing_starts = 1;
    {
        Player player;
        EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_ERROR_DEVICE, "start failed");
    }
}

void TestErrorCallback() {
    device.creation_ms = 80;
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(700);
    fake::WithRenderer([](OH_AudioRenderer& renderer) { renderer.underflows = 2; });
    Sleep(100);
    fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
    EXPECT(ReopensTo(player, 1, 1000), "not opened again");
    CheckLastGap(player, 75, 200);
    CheckClock(player, 700);
    fake::WithRenderer([](OH_AudioRenderer& renderer) { renderer.underflows = 5; });
    Sleep(100);
    EXPECT(player.output->GetStatus().underruns == 7, "%d underruns", player.output->GetStatus().underruns);
}

void TestStalledCallbacks() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(500);
    fake::Stall();
    Sleep(700);
    EXPECT(player.output->GetStatus().reopen_count == 0, "opened again too early");
    OutputClock clock {};
    EXPECT(player.output->GetClock(&clock) && clock.frame <= static_cast<double>(player.source.next_frame),
           "frame %.0f is heard, but only %lld were rendered", clock.frame, static_cast<long long>(player.source.next_frame));
    EXPECT(ReopensTo(player, 1, 1000), "not opened again");
    CheckLastGap(player, 950, 1200);
}

// The device disappears for a while: the attempts get rarer but never end.
void TestRepeatedFailures() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(400);
    device.attempts_ns.clear();
    device.failing_creations = 4 * 3; // Three formats are tried each time.
    fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
    EXPECT(WaitFor(6000, [&] { return device.failing_creations == 0; }), "gave up after %zu creations", device.attempts_ns.size());
    EXPECT(ReopensTo(player, 1, 3500), "not opened again");
    const std::lock_guard<std::mutex> lock(device.mutex);
    const std::vector<int64_t>& attempts = device.attempts_ns;
    EXPECT(attempts.size() == 13, "%zu creations", attempts.size());
    const double expected_ms[] = { 250, 500, 1000, 2000 };
    for (size_t round = 1; round < 5 && round * 3 < attempts.size(); ++round) {
        const double delay_ms = static_cast<double>(attempts[round * 3] - attempts[round * 3 - 1]) / 1e6;
        EXPECT(std::abs(delay_ms - expected_ms[round - 1]) < 60, "attempt %zu came after %.0f ms", round, delay_ms);
    }
}

void TestInterruption() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(400);
    // Only a suggestion, which the game does not follow.
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
    Sleep(100);
    EXPECT(player.output->GetStatus().running, "paused by a suggestion");
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
    Sleep(1500);
    EXPECT(!player.output->GetStatus().running && !HasClock(player), "running while interrupted");
    EXPECT(device.stream_count() == 1, "%zu streams while interrupted", device.stream_count());
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_RESUME);
    EXPECT(ReopensTo(player, 0, 500), "not running after the interruption");
    CheckLastGap(player, 1450, 1700);
    fake::Interrupt(AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_STOP);
    Sleep(600);
    EXPECT(!player.output->GetStatus().running, "running right after a stop");
    EXPECT(ReopensTo(player, 0, 1000), "not running after a stop");
    CheckLastGap(player, 950, 1200);
}

void TestDeviceChanges() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(1300);
    // The same path on another device needs no new stream.
    fake::ChangeDevice(true);
    Sleep(300);
    EXPECT(player.output->GetStatus().reopen_count == 0 && player.output->GetStatus().low_latency, "reopened without a reason");
    fake::ChangeDevice(false);
    EXPECT(ReopensTo(player, 1, 1000), "kept a stream that lost the low-latency path");
    EXPECT(!player.output->GetStatus().low_latency, "low latency on a route without it");
    // The new stream reports the route that it got.
    fake::ChangeDevice(false);
    Sleep(2500);
    EXPECT(player.output->GetStatus().reopen_count == 1, "%d reopens", player.output->GetStatus().reopen_count);
    fake::ChangeDevice(true);
    EXPECT(ReopensTo(player, 2, 1000), "not opened again for a better route");
    Sleep(300);
    EXPECT(player.output->GetStatus().low_latency, "no low latency on a route with it");
    CheckClock(player, 300);
}

// Without a new device the path that the system chose is accepted.
void TestLostFastStatus() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(1300);
    fake::WithRenderer([](OH_AudioRenderer& renderer) {
        renderer.fast = false;
        renderer.settings.fast_status(&renderer, renderer.settings.user_data, AUDIOSTREAM_FASTSTATUS_NORMAL);
    });
    EXPECT(WaitFor(200, [&] { return !player.output->GetStatus().low_latency; }), "still reported as low latency");
    Sleep(300);
    EXPECT(player.output->GetStatus().reopen_count == 0, "%d reopens", player.output->GetStatus().reopen_count);
}

void TestPositionReset() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(1000);
    fake::ResetPosition();
    EXPECT(ReopensTo(player, 1, 1000), "kept a stream with an unknown position");
    CheckClock(player, 500);
}

void TestSuspension() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(400);
    for (int round = 0; round < 3; ++round) {
        player.output->SetSuspended(true);
        EXPECT(WaitFor(200, [&] { return device.living_renderers == 0; }), "the stream is still open");
        const int callbacks = player.source.callbacks;
        Sleep(400);
        EXPECT(player.source.callbacks == callbacks && !HasClock(player), "playing while suspended");
        player.output->SetSuspended(false);
        EXPECT(ReopensTo(player, 0, 500), "not running after the suspension");
        CheckLastGap(player, 380, 600);
        CheckClock(player, 300);
    }
}

// The release of a stream does not wait for its callbacks, so the output must do that itself.
void TestCallbacksOutliveRelease() {
    device.joins_callbacks = false;
    Player player;
    player.source.render_ms = 20;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    for (int round = 0; round < 5; ++round) {
        Sleep(50);
        player.output->SetSuspended(true);
        EXPECT(WaitFor(200, [] { return device.living_renderers == 0; }), "the stream is still open");
        EXPECT(!player.source.rendering(), "a stream was released while the source renders");
        player.output->SetSuspended(false);
        EXPECT(WaitFor(500, [&] { return player.output->GetStatus().running; }), "not running after the suspension");
    }
    EXPECT(device.late_callbacks >= 4, "only %d late callbacks", device.late_callbacks.load());
    EXPECT(device.loud_late_callbacks == 0, "%d late callbacks were not silent", device.loud_late_callbacks.load());
}

void TestConversion() {
    device.callback_frames = 5000;
    Player player;
    player.source.pattern = { 0.0f, 1.0f, -1.0f, 0.5f, -0.5f, 2.0f, -2.0f, 1e-5f, 2e-5f, -2e-5f, std::numeric_limits<float>::infinity() };
    const std::vector<int16_t> expected = { 0, 32767, -32767, 16384, -16384, 32767, -32767, 0, 1, -1, 32767 };
    // A value in the last part shows that the parts follow each other without gaps.
    player.source.pattern.resize(9999);
    player.source.pattern.back() = 0.25f;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    Sleep(200);
    const std::lock_guard<std::mutex> lock(device.mutex);
    EXPECT(device.first_data.size() == 5000 * 4, "%zu bytes", device.first_data.size());
    const auto* samples = reinterpret_cast<const int16_t*>(device.first_data.data());
    for (size_t index = 0; index < expected.size(); ++index) {
        EXPECT(samples[index] == expected[index], "sample %zu is %d instead of %d", index, samples[index], expected[index]);
    }
    EXPECT(samples[9998] == 8192, "last sample %d", samples[9998]);
    EXPECT(player.source.largest_part <= 1024, "%d frames at once", player.source.largest_part.load());
}

// Everything at once, for the thread sanitizer.
void TestStress() {
    Player player;
    EXPECT(player.output->Start(&player.source) == MAJ_AUDIO_OK, "Start");
    std::atomic<bool> stopping { false };
    std::thread reader([&] {
        while (!stopping) {
            OutputClock clock;
            player.output->GetClock(&clock);
            player.output->GetStatus();
            std::this_thread::yield();
        }
    });
    std::minstd_rand random(11);
    const int64_t end = MonotonicNow() + 6000 * fake::kMillisecond;
    while (MonotonicNow() < end) {
        switch (random() % 8) {
        case 0:
            player.output->SetSuspended(true);
            break;
        case 1:
            fake::Fail(AUDIOSTREAM_ERROR_SYSTEM);
            break;
        case 2:
            fake::ChangeDevice(random() % 2 == 0);
            break;
        case 3:
            fake::Interrupt(AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
            break;
        case 4:
            fake::Interrupt(AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_RESUME);
            break;
        case 5:
            fake::ResetPosition();
            break;
        default:
            player.output->SetSuspended(false);
            break;
        }
        Sleep(static_cast<int>(random() % 40));
    }
    stopping = true;
    reader.join();
}

struct Scenario {
    const char* name;
    void (*run)();
};

constexpr Scenario kScenarios[] = {
    { "fast path", TestFastPath },
    { "old system", TestOldSystem },
    { "no fast path", TestNoFastPath },
    { "late refusal", TestLateRefusal },
    { "normal path requested", TestNormalPathRequested },
    { "start failures", TestStartFailures },
    { "error callback", TestErrorCallback },
    { "stalled callbacks", TestStalledCallbacks },
    { "repeated failures", TestRepeatedFailures },
    { "interruption", TestInterruption },
    { "device changes", TestDeviceChanges },
    { "lost fast status", TestLostFastStatus },
    { "position reset", TestPositionReset },
    { "suspension", TestSuspension },
    { "callbacks outlive the release", TestCallbacksOutliveRelease },
    { "conversion", TestConversion },
    { "stress", TestStress },
};

} // namespace
} // namespace maj_audio

int main() {
    using namespace maj_audio;
    std::vector<pid_t> children;
    for (const Scenario& scenario : kScenarios) {
        const pid_t child = fork();
        if (child == 0) {
            scenario.run();
            if (failure_count > 0) {
                std::printf("scenario \"%s\" failed; its log:\n", scenario.name);
                for (const std::string& line : log_lines) {
                    std::printf("  %s\n", line.c_str());
                }
            }
            std::exit(failure_count == 0 ? 0 : 1);
        }
        children.push_back(child);
    }
    int failed = 0;
    for (size_t index = 0; index < children.size(); ++index) {
        int status = 0;
        waitpid(children[index], &status, 0);
        if (status != 0) {
            ++failed;
            std::printf("scenario \"%s\" ended with status %d\n", kScenarios[index].name, status);
        }
    }
    return failed == 0 ? 0 : 1;
}
