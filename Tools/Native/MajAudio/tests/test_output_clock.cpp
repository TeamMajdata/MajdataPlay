// Feeds simulated device reports into the clock filter and compares the resulting clock with the true one.
#include <algorithm>
#include <atomic>
#include <cmath>
#include <functional>
#include <random>
#include <thread>
#include <vector>

#include "device_test.h"
#include "output_clock.h"

using namespace maj_audio;

namespace {

constexpr int32_t kRate = 48000;
constexpr double kFramesPerMillisecond = kRate / 1000.0;
constexpr int64_t kMillisecond = 1'000'000;
constexpr int64_t kSecond = 1'000'000'000;
constexpr int64_t kStart = 123'456 * kSecond;

struct Report {
    double frame;
    int64_t time_ns;
};

struct Quality {
    // The error of the clock against the true position after it settled, in milliseconds.
    double mean_error = 0;
    double largest_deviation = 0;
    double most_backward_step = 0;
    int64_t ready_after_ns = -1;
};

using Truth = std::function<double(int64_t elapsed_ns)>;
using Device = std::function<Report(int64_t elapsed_ns)>;

// Samples the device like the monitor thread does, and reads the clock every 0.7 ms like a caller that extrapolates.
Quality Simulate(const Truth& truth, const Device& device, int64_t duration_ns, int64_t settled_ns) {
    ClockFilter filter(kRate);
    std::mt19937 random(7);
    std::uniform_int_distribution<int64_t> interval(18 * kMillisecond, 38 * kMillisecond);
    ClockLine line {};
    Quality quality;
    std::vector<double> errors;
    double previous = -1e18;
    int64_t next_report = 0;
    for (int64_t now = 0; now < duration_ns; now += 700'000) {
        if (now >= next_report) {
            const Report report = device(now);
            filter.Add(report.frame, report.time_ns);
            if (filter.ready()) {
                line = filter.Follow(kStart + now);
                if (quality.ready_after_ns < 0) {
                    quality.ready_after_ns = now;
                }
            }
            next_report = now + interval(random);
        }
        if (quality.ready_after_ns < 0) {
            continue;
        }
        const double frame = line.FrameAt(kStart + now);
        quality.most_backward_step = std::max(quality.most_backward_step, previous - frame);
        previous = frame;
        if (now >= settled_ns) {
            errors.push_back((frame - truth(now)) / kFramesPerMillisecond);
        }
    }
    for (const double error : errors) {
        quality.mean_error += error / static_cast<double>(errors.size());
    }
    for (const double error : errors) {
        quality.largest_deviation = std::max(quality.largest_deviation, std::abs(error - quality.mean_error));
    }
    return quality;
}

Truth Steady(double drift) {
    return [drift](int64_t elapsed) { return 100'000 + static_cast<double>(elapsed) * kRate / kSecond * (1 + drift); };
}

void Print(const char* name, const Quality& quality) {
    std::printf("%-34s error %+.3f ms, deviation %.3f ms, backward %.6f frames, ready after %.0f ms\n", name, quality.mean_error,
                quality.largest_deviation, quality.most_backward_step, static_cast<double>(quality.ready_after_ns) / kMillisecond);
}

void TestJitterAndDrift() {
    for (const double drift : { 0.0, 200e-6, -200e-6 }) {
        std::mt19937 random(1);
        std::normal_distribution<double> jitter(0, 0.3 * kFramesPerMillisecond);
        const Truth truth = Steady(drift);
        const Quality quality = Simulate(
            truth, [&](int64_t now) { return Report { truth(now) + jitter(random), kStart + now }; }, 60 * kSecond, 10 * kSecond);
        Print("jitter of 0.3 ms with drift", quality);
        EXPECT(std::abs(quality.mean_error) < 0.05, "drift %g, error %g ms", drift, quality.mean_error);
        EXPECT(quality.largest_deviation < 0.3, "drift %g, deviation %g ms", drift, quality.largest_deviation);
        EXPECT(quality.most_backward_step <= 0, "drift %g, step %g", drift, quality.most_backward_step);
        EXPECT(quality.ready_after_ns < 200 * kMillisecond, "ready after %lld ns", static_cast<long long>(quality.ready_after_ns));
    }
}

// The position advances one burst at a time and the time stamp is the time of the call.
void TestQuantization() {
    for (const int burst : { 240, 960 }) {
        const Truth truth = Steady(200e-6);
        const Quality quality = Simulate(
            truth, [&](int64_t now) { return Report { std::floor(truth(now) / burst) * burst, kStart + now }; }, 90 * kSecond,
            30 * kSecond);
        Print(burst == 240 ? "bursts of 5 ms" : "bursts of 20 ms", quality);
        // A position that is rounded down lags by half a burst on average; only the variation matters.
        EXPECT(std::abs(quality.mean_error + burst / 2 / kFramesPerMillisecond) < 0.5, "error %g ms", quality.mean_error);
        EXPECT(quality.largest_deviation < (burst == 240 ? 0.5 : 1.2), "deviation %g ms", quality.largest_deviation);
        EXPECT(quality.most_backward_step <= 0, "step %g", quality.most_backward_step);
    }
}

// The device updates its pair of position and time only every 100 ms and repeats it in between.
void TestRepeatedStamps() {
    const Truth truth = Steady(200e-6);
    const Quality quality = Simulate(
        truth,
        [&](int64_t now) {
            const int64_t updated = now / (100 * kMillisecond) * (100 * kMillisecond);
            return Report { truth(updated), kStart + updated };
        },
        60 * kSecond, 20 * kSecond);
    Print("stamps repeated for 100 ms", quality);
    EXPECT(std::abs(quality.mean_error) < 0.05, "error %g ms", quality.mean_error);
    EXPECT(quality.largest_deviation < 0.1, "deviation %g ms", quality.largest_deviation);
    EXPECT(quality.most_backward_step <= 0, "step %g", quality.most_backward_step);
}

void TestWildReports() {
    const Truth truth = Steady(0);
    int count = 0;
    const Quality quality = Simulate(
        truth,
        [&](int64_t now) {
            const double error = ++count % 9 == 0 ? (count % 2 == 0 ? 90 : -300) * kFramesPerMillisecond : 0;
            return Report { truth(now) + error, kStart + now };
        },
        30 * kSecond, 2 * kSecond);
    Print("wild reports", quality);
    EXPECT(quality.largest_deviation < 0.05, "deviation %g ms", quality.largest_deviation);
    EXPECT(quality.most_backward_step <= 0, "step %g", quality.most_backward_step);
}

// The device loses or skips audio after 10 seconds, so the true position jumps.
void TestJumps() {
    for (const double jump : { -40.0, -8.0, 8.0, 150.0 }) {
        const Truth steady = Steady(0);
        const Truth truth = [&](int64_t now) { return steady(now) + (now >= 10 * kSecond ? jump * kFramesPerMillisecond : 0); };
        const Quality quality = Simulate(
            truth, [&](int64_t now) { return Report { truth(now), kStart + now }; }, 20 * kSecond, 12 * kSecond);
        Print("jump", quality);
        EXPECT(std::abs(quality.mean_error) < 0.1, "jump %g ms, error %g ms", jump, quality.mean_error);
        EXPECT(quality.largest_deviation < 0.2, "jump %g ms, deviation %g ms", jump, quality.largest_deviation);
        EXPECT(quality.most_backward_step <= 0, "jump %g ms, step %g", jump, quality.most_backward_step);
    }
}

// The noise grows in the middle of a stream, as after a route change. The filter must not lock on to its old line.
void TestGrowingNoise() {
    std::mt19937 random(3);
    std::uniform_real_distribution<double> jitter(-10 * kFramesPerMillisecond, 10 * kFramesPerMillisecond);
    const Truth steady = Steady(0);
    const Truth truth = [&](int64_t now) { return steady(now) - (now >= 10 * kSecond ? 30 * kFramesPerMillisecond : 0); };
    const Quality quality = Simulate(
        truth, [&](int64_t now) { return Report { truth(now) + (now >= 10 * kSecond ? jitter(random) : 0), kStart + now }; },
        40 * kSecond, 16 * kSecond);
    Print("growing noise", quality);
    EXPECT(std::abs(quality.mean_error) < 0.5, "error %g ms", quality.mean_error);
    EXPECT(quality.largest_deviation < 3, "deviation %g ms", quality.largest_deviation);
    EXPECT(quality.most_backward_step <= 0, "step %g", quality.most_backward_step);
}

void TestReset() {
    ClockFilter filter(kRate);
    for (int index = 0; index < 20; ++index) {
        filter.Add(index * 480.0, kStart + index * 10 * kMillisecond);
    }
    EXPECT(filter.ready(), "after 20 reports");
    filter.Follow(kStart + 200 * kMillisecond);
    filter.Reset();
    EXPECT(!filter.ready(), "after a reset");
    // The next stream may report earlier times and any frame, and its line does not start at the old one.
    for (int index = 0; index < 20; ++index) {
        filter.Add(5000 + index * 480.0, kStart + index * 10 * kMillisecond);
    }
    const double frame = filter.Follow(kStart + 190 * kMillisecond).FrameAt(kStart + 190 * kMillisecond);
    EXPECT(std::abs(frame - (5000 + 19 * 480)) < 1, "frame %g", frame);
}

// A reader must never see values of two different lines.
void TestPublishedClock() {
    PublishedClock clock;
    ClockLine line {};
    EXPECT(!clock.Read(&line), "before the first line");
    std::atomic<bool> stopping { false };
    std::atomic<int64_t> torn { 0 };
    std::vector<std::thread> readers;
    for (int reader = 0; reader < 3; ++reader) {
        readers.emplace_back([&] {
            ClockLine seen {};
            int64_t newest = 0;
            while (!stopping.load()) {
                if (!clock.Read(&seen)) {
                    continue;
                }
                const double value = static_cast<double>(seen.time_ns);
                const bool consistent = seen.frame == value && seen.frames_per_ns == value && seen.correction == value
                                        && seen.correction_ns == value && seen.time_ns >= newest;
                newest = seen.time_ns;
                if (!consistent) {
                    ++torn;
                }
            }
        });
    }
    for (int64_t value = 1; value <= 300'000; ++value) {
        const double number = static_cast<double>(value);
        clock.Publish({ value, number, number, number, number });
    }
    stopping = true;
    for (std::thread& reader : readers) {
        reader.join();
    }
    EXPECT(torn == 0, "%lld torn reads", static_cast<long long>(torn));
    clock.Clear();
    EXPECT(!clock.Read(&line), "after clearing");
}

} // namespace

int main() {
    TestJitterAndDrift();
    TestQuantization();
    TestRepeatedStamps();
    TestWildReports();
    TestJumps();
    TestGrowingNoise();
    TestReset();
    TestPublishedClock();
    return failure_count == 0 ? 0 : 1;
}
