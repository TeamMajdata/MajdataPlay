// Checks the quality, the timing and the exact bookkeeping of the tempo stretcher with generated signals.
#include <algorithm>
#include <chrono>
#include <cmath>
#include <random>
#include <vector>

#include "device_test.h"
#include "tempo.h"

using namespace maj_audio;

namespace {

constexpr int32_t kRate = 48000;
constexpr double kPi = 3.14159265358979323846;
constexpr double kSpeeds[] = { 0.5, 0.75, 0.9, 1.1, 1.25, 1.5, 2 };

using Signal = std::vector<float>; // Interleaved stereo.

int64_t FrameCount(const Signal& signal) {
    return static_cast<int64_t>(signal.size() / 2);
}

Signal Stretch(const Signal& input, double speed) {
    TempoStretcher stretcher(kRate, 2);
    stretcher.SetSpeed(speed);
    stretcher.Write(input.data(), static_cast<int32_t>(FrameCount(input)));
    stretcher.Finish();
    Signal output(static_cast<size_t>(stretcher.available()) * 2);
    double position = -1;
    const int32_t frames = stretcher.Read(output.data(), static_cast<int32_t>(FrameCount(output)), &position);
    EXPECT(frames == FrameCount(output) && position == 0, "%d frames from %g", frames, position);
    EXPECT(stretcher.Read(output.data(), 1, &position) == 0 && stretcher.available() == 0, "audio after the end");
    return output;
}

// Feeds and reads the way a decoder thread does, and checks the position of every read.
Signal StretchInChunks(const Signal& input, double speed, uint32_t seed, int32_t largest_chunk) {
    TempoStretcher stretcher(kRate, 2);
    stretcher.SetSpeed(speed);
    std::minstd_rand random(seed);
    Signal output;
    std::vector<float> chunk(static_cast<size_t>(largest_chunk) * 2);
    int64_t written = 0;
    bool finished = false;
    double largest_error = 0;
    while (true) {
        if (!finished && (stretcher.wanted() > 0 || random() % 4 == 0)) {
            const int64_t frames = std::min<int64_t>(1 + random() % largest_chunk, FrameCount(input) - written);
            stretcher.Write(input.data() + written * 2, static_cast<int32_t>(frames));
            written += frames;
            if (written == FrameCount(input)) {
                stretcher.Finish();
                finished = true;
            }
        }
        const int32_t available = random() % 2 == 0 ? stretcher.available() : -1;
        const int32_t wanted = static_cast<int32_t>(1 + random() % largest_chunk);
        double position = 0;
        const int32_t frames = stretcher.Read(chunk.data(), wanted, &position);
        EXPECT(available < 0 || frames == std::min(available, wanted), "%d of %d frames, %d available", frames, wanted, available);
        if (frames > 0) {
            largest_error = std::max(largest_error, std::abs(position - static_cast<double>(FrameCount(output)) * speed));
            output.insert(output.end(), chunk.begin(), chunk.begin() + frames * 2);
        } else if (finished) {
            break;
        }
    }
    EXPECT(largest_error < 1e-3, "speed %g: the position is off by %g frames", speed, largest_error);
    return output;
}

Signal Tones(std::initializer_list<double> frequencies, double seconds, double amplitude) {
    Signal signal(static_cast<size_t>(seconds * kRate) * 2);
    for (int64_t frame = 0; frame < FrameCount(signal); ++frame) {
        double value = 0;
        for (const double frequency : frequencies) {
            value += amplitude * std::sin(2 * kPi * frequency * static_cast<double>(frame) / kRate);
        }
        signal[static_cast<size_t>(frame * 2)] = static_cast<float>(value);
        signal[static_cast<size_t>(frame * 2 + 1)] = static_cast<float>(value * 0.5);
    }
    return signal;
}

Signal Noise(double seconds, uint32_t seed) {
    std::mt19937 random(seed);
    std::normal_distribution<float> normal(0, 0.1f);
    Signal signal(static_cast<size_t>(seconds * kRate) * 2);
    for (int64_t frame = 0; frame < FrameCount(signal); ++frame) {
        const float middle = normal(random);
        signal[static_cast<size_t>(frame * 2)] = middle + 0.3f * normal(random);
        signal[static_cast<size_t>(frame * 2 + 1)] = middle + 0.3f * normal(random);
    }
    return signal;
}

// Adds a decaying burst of noise, like a hit on a drum.
void AddHit(Signal* signal, int64_t frame, double decay_seconds, float amplitude, std::mt19937* random) {
    std::uniform_real_distribution<float> uniform(-1, 1);
    const int64_t length = static_cast<int64_t>(decay_seconds * 5 * kRate);
    for (int64_t index = 0; index < length && frame + index < FrameCount(*signal); ++index) {
        const float level = amplitude * static_cast<float>(std::exp(-static_cast<double>(index) / (decay_seconds * kRate)));
        const float value = index == 0 ? level : level * uniform(*random);
        (*signal)[static_cast<size_t>((frame + index) * 2)] += value;
        (*signal)[static_cast<size_t>((frame + index) * 2 + 1)] += value;
    }
}

double Level(const Signal& signal, double from_seconds, double to_seconds) {
    double sum = 0;
    const auto from = static_cast<size_t>(from_seconds * kRate) * 2;
    const auto to = std::min(signal.size(), static_cast<size_t>(to_seconds * kRate) * 2);
    for (size_t index = from; index < to; ++index) {
        sum += static_cast<double>(signal[index]) * signal[index];
    }
    return std::sqrt(sum / static_cast<double>(to - from));
}

double Seconds(const Signal& signal) {
    return static_cast<double>(FrameCount(signal)) / kRate;
}

// The amplitude of a frequency in the left channel, measured with a window that has low side lobes.
double AmplitudeAt(const Signal& signal, double frequency) {
    const int64_t start = kRate / 2;
    const int64_t length = FrameCount(signal) - kRate;
    double real = 0;
    double imaginary = 0;
    double weight = 0;
    for (int64_t index = 0; index < length; ++index) {
        const double window = 0.5 - 0.5 * std::cos(2 * kPi * static_cast<double>(index) / static_cast<double>(length));
        const double phase = 2 * kPi * frequency * static_cast<double>(index) / kRate;
        const double value = signal[static_cast<size_t>((start + index) * 2)] * window;
        real += value * std::cos(phase);
        imaginary += value * std::sin(phase);
        weight += window;
    }
    return 2 * std::hypot(real, imaginary) / weight;
}

// ------------------------------------------------------------------------------------------------------------ Properties

void TestUnchangedSpeed() {
    const Signal input = Noise(2, 1);
    EXPECT(Stretch(input, 1) == input, "speed 1 changes the audio");
    EXPECT(StretchInChunks(input, 1, 1, 999) == input, "speed 1 changes the audio in chunks");
}

void TestPitch() {
    for (const double frequency : { 82.4, 440.0, 1234.5 }) {
        const Signal input = Tones({ frequency }, 4, 0.5);
        for (const double speed : kSpeeds) {
            const Signal output = Stretch(input, speed);
            // The strongest frequency nearby. The steps are finer than the resolution of the measurement.
            double best_frequency = 0;
            double best_amplitude = 0;
            for (int step = -10; step <= 10; ++step) {
                const double candidate = frequency + step * 0.05;
                const double amplitude = AmplitudeAt(output, candidate);
                if (amplitude > best_amplitude) {
                    best_amplitude = amplitude;
                    best_frequency = candidate;
                }
            }
            EXPECT(std::abs(best_frequency / frequency - 1) < 0.0005, "%g Hz becomes %g Hz at speed %g", frequency, best_frequency, speed);
            std::printf("%g Hz at speed %g: %+.2f Hz, amplitude %.3f of 0.5\n", frequency, speed, best_frequency - frequency, best_amplitude);
            const double total = Level(output, 0.5, Seconds(output) - 0.5) / std::sqrt((1 + 0.25) / 4.0);
            EXPECT(best_amplitude > 0.485, "%g Hz at speed %g: only %.3f of 0.5 stays at the pitch", frequency, speed, best_amplitude);
            EXPECT(std::abs(20 * std::log10(total / 0.5)) < 0.3, "%g Hz at speed %g: level %.3f", frequency, speed, total);
        }
    }
}

void TestChunks() {
    for (uint32_t seed = 0; seed < 30; ++seed) {
        std::mt19937 random(seed);
        Signal input = Noise(2, seed);
        for (int64_t frame = 5000; frame < FrameCount(input); frame += 500 + static_cast<int64_t>(random() % 9000)) {
            AddHit(&input, frame, 0.03, 0.8f, &random);
        }
        const double speeds[] = { 0.25, 0.5, 0.9, 1.25, 2.0, 4.0 };
        const int32_t chunks[] = { 7, 480, 4000, 20000 };
        const double speed = speeds[seed % 6];
        const int32_t largest_chunk = chunks[seed % 4];
        const Signal whole = Stretch(input, speed);
        const Signal parts = StretchInChunks(input, speed, seed, largest_chunk);
        const auto difference = std::mismatch(whole.begin(), whole.end(), parts.begin(), parts.end()).first - whole.begin();
        EXPECT(parts == whole, "speed %g, chunks of up to %d frames: %zu samples instead of %zu, the first difference is at %td", speed,
               largest_chunk, parts.size(), whole.size(), difference);
    }
}

void TestLevel() {
    const Signal signals[] = { Noise(8, 7), Tones({ 110, 277.2, 329.6, 880 }, 8, 0.12), Tones({ 55, 61.7 }, 8, 0.3) };
    const char* const names[] = { "noise", "chord", "bass" };
    for (int index = 0; index < 3; ++index) {
        for (const double speed : kSpeeds) {
            const Signal output = Stretch(signals[index], speed);
            const double change = 20 * std::log10(Level(output, 0.2, Seconds(output) - 0.2) / Level(signals[index], 0.2, 7.8));
            double quietest = 0;
            for (double start = 0.2; start + 0.25 < Seconds(output) - 0.2; start += 0.25) {
                quietest = std::min(quietest, 20 * std::log10(Level(output, start, start + 0.25) / Level(signals[index], 0.2, 7.8)));
            }
            std::printf("%s at speed %g: level %+.2f dB, quietest quarter second %+.2f dB\n", names[index], speed, change, quietest);
            // Pieces of noise never match, so without a compensation every crossfade would lose power.
            const double tolerance = index == 0 ? 0.03 : 0.5;
            EXPECT(std::abs(change) < tolerance, "%s at speed %g: level %+.2f dB", names[index], speed, change);
            EXPECT(std::all_of(output.begin(), output.end(), [](float value) { return std::isfinite(value); }), "not finite");
        }
    }
}

// Returns the frames where the signal gets loud after at least 20 ms of quiet.
std::vector<int64_t> FindHits(const Signal& signal, float threshold) {
    std::vector<int64_t> hits;
    int64_t last_loud = -kRate;
    for (int64_t frame = 0; frame < FrameCount(signal); ++frame) {
        if (std::abs(signal[static_cast<size_t>(frame * 2)]) >= threshold) {
            if (frame - last_loud > kRate / 50) {
                hits.push_back(frame);
            }
            last_loud = frame;
        }
    }
    return hits;
}

void CheckHits(const char* name, const Signal& input, const std::vector<int64_t>& hits, float threshold, double tolerance_ms) {
    for (const double speed : kSpeeds) {
        const Signal output = StretchInChunks(input, speed, 3, 4800);
        const auto expected = static_cast<int64_t>(std::ceil(static_cast<double>(FrameCount(input)) / speed - 1e-6));
        EXPECT(FrameCount(output) == expected, "%s at speed %g: %lld frames instead of %lld", name, speed,
               static_cast<long long>(FrameCount(output)), static_cast<long long>(expected));
        const std::vector<int64_t> found = FindHits(output, threshold);
        EXPECT(found.size() == hits.size(), "%s at speed %g: %zu hits instead of %zu", name, speed, found.size(), hits.size());
        double largest = 0;
        double sum = 0;
        for (size_t index = 0; index < std::min(found.size(), hits.size()); ++index) {
            const double error = (static_cast<double>(found[index]) - static_cast<double>(hits[index]) / speed) * 1000 / kRate;
            largest = std::max(largest, std::abs(error));
            sum += error;
        }
        std::printf("%s at speed %g: %zu hits, average error %+.2f ms, largest %.2f ms\n", name, speed, found.size(),
                    sum / static_cast<double>(std::max<size_t>(1, found.size())), largest);
        EXPECT(largest < tolerance_ms, "%s at speed %g: a hit is off by %.2f ms", name, speed, largest);
    }
}

// Clicks over 3 minutes, where a drift would show, and hits over a sustained chord.
void TestHits() {
    std::mt19937 random(8);
    Signal clicks(static_cast<size_t>(180) * kRate * 2);
    std::vector<int64_t> click_frames;
    for (int64_t frame = 1000; frame < FrameCount(clicks) - 1000; frame += 9000 + static_cast<int64_t>(random() % 9000)) {
        AddHit(&clicks, frame, 0.0005, 0.9f, &random);
        click_frames.push_back(frame);
    }
    CheckHits("clicks", clicks, click_frames, 0.5f, 10);

    Signal song = Tones({ 110, 277.2, 329.6 }, 60, 0.05);
    std::vector<int64_t> hit_frames;
    for (int64_t frame = 12000; frame < FrameCount(song) - 12000; frame += 6000 + static_cast<int64_t>(random() % 6000)) {
        AddHit(&song, frame, 0.015, 0.8f, &random);
        hit_frames.push_back(frame);
    }
    CheckHits("hits", song, hit_frames, 0.6f, 10);
}

void TestEnd() {
    // The last samples of the input are the last ones of the output.
    for (const double speed : kSpeeds) {
        Signal input = Tones({ 300 }, 1, 0.2);
        std::mt19937 random(9);
        const int64_t hit = FrameCount(input) - 200;
        AddHit(&input, hit, 0.001, 0.8f, &random);
        const Signal output = Stretch(input, speed);
        const std::vector<int64_t> hits = FindHits(output, 0.5f);
        EXPECT(hits.size() == 1, "speed %g: %zu hits", speed, hits.size());
    }
    for (const int32_t frames : { 0, 1, 63, 64, 500, 5000 }) {
        const Signal input(static_cast<size_t>(frames) * 2, 0.25f);
        for (const double speed : { 0.25, 0.75, 1.0, 1.7, 4.0 }) {
            const Signal output = Stretch(input, speed);
            const auto expected = static_cast<int64_t>(std::ceil(frames / speed - 1e-6));
            EXPECT(FrameCount(output) == expected, "%d frames at speed %g become %lld", frames, speed,
                   static_cast<long long>(FrameCount(output)));
        }
    }
}

void TestSpeedChanges() {
    const Signal input = Tones({ 440 }, 10, 0.5);
    TempoStretcher stretcher(kRate, 2);
    Signal output;
    std::vector<float> chunk(2 * 480);
    std::minstd_rand random(10);
    double expected_position = 0;
    int64_t written = 0;
    bool finished = false;
    for (int read = 0;; ++read) {
        if (read % 50 == 0) {
            // Ends with speed 1, where the remaining audio must be the untouched input.
            stretcher.SetSpeed(read >= 600 ? 1.0 : 0.5 + (random() % 16) * 0.1);
        }
        while (!finished && stretcher.wanted() > 0) {
            const int64_t frames = std::min<int64_t>(stretcher.wanted(), FrameCount(input) - written);
            stretcher.Write(input.data() + written * 2, static_cast<int32_t>(frames));
            written += frames;
            finished = written == FrameCount(input);
            if (finished) {
                stretcher.Finish();
            }
        }
        double position = 0;
        const int32_t frames = stretcher.Read(chunk.data(), 480, &position);
        if (frames == 0) {
            break;
        }
        // The rest of a step that was already produced keeps its speed, so the position follows a change a little later.
        const double allowed = read % 50 <= 1 ? 600 : 1e-3;
        EXPECT(std::abs(position - expected_position) <= allowed, "read %d: position %g instead of %g", read, position, expected_position);
        expected_position = position + frames * stretcher.speed();
        if (read == 650) {
            const auto start = static_cast<size_t>(std::llround(position)) * 2;
            EXPECT(std::equal(chunk.begin(), chunk.begin() + frames * 2, input.begin() + static_cast<std::ptrdiff_t>(start)),
                   "speed 1 does not return to the input");
        }
        output.insert(output.end(), chunk.begin(), chunk.begin() + frames * 2);
    }
    EXPECT(std::abs(expected_position - static_cast<double>(FrameCount(input))) < 2, "ends at %g", expected_position);
    const double level = Level(output, 0.1, Seconds(output) - 0.1);
    EXPECT(std::abs(level / Level(input, 0.1, 9.9) - 1) < 0.05, "level %g", level);

    stretcher.Reset();
    EXPECT(stretcher.available() == 0 && stretcher.wanted() > 0 && stretcher.speed() == 1.0, "state after a reset");
    stretcher.SetSpeed(1.5);
    stretcher.Write(input.data(), 48000);
    stretcher.Finish();
    std::vector<float> rest(2 * 48000);
    double position = -1;
    const int32_t frames = stretcher.Read(rest.data(), 48000, &position);
    EXPECT(frames == 32000 && position == 0, "%d frames from %g after a reset", frames, position);
    rest.resize(static_cast<size_t>(frames) * 2);
    EXPECT(rest == Stretch(Signal(input.begin(), input.begin() + 96000), 1.5), "a reset leaves something behind");
}

void TestOtherFormats() {
    for (const int32_t rate : { 8000, 44100, 96000 }) {
        TempoStretcher stretcher(rate, 1);
        stretcher.SetSpeed(1.25);
        std::vector<float> input(static_cast<size_t>(rate) * 2);
        for (size_t index = 0; index < input.size(); ++index) {
            input[index] = static_cast<float>(0.5 * std::sin(2 * kPi * 300 * static_cast<double>(index) / rate));
        }
        stretcher.Write(input.data(), static_cast<int32_t>(input.size()));
        stretcher.Finish();
        std::vector<float> output(input.size());
        double position = 0;
        const int32_t frames = stretcher.Read(output.data(), static_cast<int32_t>(output.size()), &position);
        EXPECT(frames == static_cast<int32_t>(std::ceil(static_cast<double>(input.size()) / 1.25 - 1e-6)), "%d Hz: %d frames", rate, frames);
        double sum = 0;
        for (int32_t index = 0; index < frames; ++index) {
            sum += static_cast<double>(output[static_cast<size_t>(index)]) * output[static_cast<size_t>(index)];
        }
        EXPECT(std::abs(std::sqrt(sum / frames) - 0.3536) < 0.01, "%d Hz: level %g", rate, std::sqrt(sum / frames));
    }
}

void MeasureSpeed() {
    const Signal input = Noise(60, 12);
    for (const double speed : { 0.5, 1.25, 2.0 }) {
        const auto start = std::chrono::steady_clock::now();
        const Signal output = Stretch(input, speed);
        const double elapsed = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
        std::printf("speed %g: %.0f times real time\n", speed, Seconds(output) / elapsed);
    }
}

} // namespace

int main() {
    TestUnchangedSpeed();
    TestPitch();
    TestChunks();
    TestLevel();
    TestHits();
    TestEnd();
    TestSpeedChanges();
    TestOtherFormats();
    MeasureSpeed();
    return failure_count == 0 ? 0 : 1;
}
