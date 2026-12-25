// What the decoder tests share: checks, and shortcuts to decode a file.
#pragma once

#include <unistd.h>

#include <algorithm>
#include <cmath>
#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <memory>
#include <string>
#include <vector>

#include "decoder.h"
#include "test_decoder_fixtures.h"

namespace support {

inline int& Failures() {
    static int failures = 0;
    return failures;
}

__attribute__((format(printf, 2, 3))) inline bool Check(bool passed, const char* format, ...) {
    if (!passed) {
        Failures()++;
        va_list arguments;
        va_start(arguments, format);
        std::printf("FAILED: ");
        std::vprintf(format, arguments);
        std::printf("\n");
        va_end(arguments);
    }
    return passed;
}

inline int Finish() {
    std::printf(Failures() == 0 ? "All checks passed\n" : "%d checks failed\n", Failures());
    return Failures() == 0 ? 0 : 1;
}

struct NamedFile {
    std::string name;
    fixtures::Bytes bytes;
};

inline std::shared_ptr<maj_audio::Track> Open(const NamedFile& file) {
    std::shared_ptr<maj_audio::Track> track;
    const MajAudioResult result = maj_audio::Track::Open(file.bytes.data(), file.bytes.size(), &track);
    Check(result == MAJ_AUDIO_OK, "%s: open returned %d", file.name.c_str(), static_cast<int>(result));
    return track;
}

inline std::unique_ptr<maj_audio::Decoder> MakeDecoder(maj_audio::Track* track, int rate, int channels) {
    std::unique_ptr<maj_audio::Decoder> decoder;
    const MajAudioResult result = track->CreateDecoder(rate, channels, &decoder);
    Check(result == MAJ_AUDIO_OK, "a decoder with %d Hz and %d channels returned %d", rate, channels, static_cast<int>(result));
    return decoder;
}

// Reads to the end in blocks of the given size.
inline std::vector<float> ReadAll(maj_audio::Decoder* decoder, int channels, int block_frames = 4096) {
    std::vector<float> samples;
    std::vector<float> block(static_cast<size_t>(block_frames * channels));
    int32_t count = block_frames;
    while (count == block_frames) {
        count = decoder->Read(block.data(), block_frames);
        if (!Check(count >= 0, "read returned %d", count)) {
            break;
        }
        samples.insert(samples.end(), block.begin(), block.begin() + count * channels);
    }
    return samples;
}

inline std::vector<float> Decode(maj_audio::Track* track, int rate = 0, int channels = 0, int block_frames = 4096) {
    const auto decoder = MakeDecoder(track, rate, channels);
    return decoder ? ReadAll(decoder.get(), channels > 0 ? channels : track->info().channels, block_frames) : std::vector<float> {};
}

inline double ToDecibels(double amplitude) { return 20 * std::log10(amplitude + 1e-12); }

// The root mean square of the difference in decibels. Missing samples count as silence.
inline double Difference(const float* first, const float* second, size_t size) {
    double sum = 0;
    for (size_t i = 0; i < size; i++) {
        const double difference = static_cast<double>(first[i]) - second[i];
        sum += difference * difference;
    }
    return ToDecibels(std::sqrt(sum / static_cast<double>(std::max<size_t>(1, size))));
}

// The number of frames that the second signal starts later than the first, found with the loudest part of the first one.
inline int FindOffset(const std::vector<float>& first, const std::vector<float>& second, int channels, int search = 6000) {
    constexpr int64_t kWindow = 8192;
    const auto at = [channels](const std::vector<float>& samples, int64_t frame) {
        const int64_t index = frame * channels;
        return index >= 0 && index < static_cast<int64_t>(samples.size()) ? static_cast<double>(samples[static_cast<size_t>(index)]) : 0.0;
    };
    int64_t start = 0;
    double loudest = -1;
    for (int64_t i = 0; i * channels < static_cast<int64_t>(first.size()); i += kWindow) {
        double energy = 0;
        for (int64_t j = i; j < i + kWindow; j++) {
            energy += at(first, j) * at(first, j);
        }
        if (energy > loudest) {
            loudest = energy;
            start = i;
        }
    }
    int best_offset = search + 1;
    double best = 0;
    for (int offset = -search; offset <= search; offset++) {
        double product = 0;
        double energy = 1e-20;
        for (int64_t i = start; i < start + kWindow; i++) {
            const double value = at(second, i + offset);
            product += at(first, i) * value;
            energy += value * value;
        }
        const double correlation = product / std::sqrt(energy);
        if (correlation > best) {
            best = correlation;
            best_offset = offset;
        }
    }
    return best_offset;
}

inline fixtures::Bytes EncodeWith(const fixtures::Pcm& pcm, const char* muxer, const char* encoder, int64_t bit_rate, int quality = -1) {
    fixtures::EncoderSpec spec;
    spec.muxer = muxer;
    spec.encoder = encoder;
    spec.bit_rate = bit_rate;
    spec.quality = quality;
    return fixtures::Encode(pcm, spec);
}

// Uses the encoder of macOS for formats that nothing else here can write. Empty on other systems.
inline fixtures::Bytes Convert(const fixtures::Pcm& pcm, const char* arguments) {
    fixtures::Bytes converted;
#if defined(__APPLE__)
    char folder[] = "/tmp/maj_audio_test_XXXXXX";
    if (!mkdtemp(folder)) {
        return converted;
    }
    const std::string source = std::string(folder) + "/source.wav";
    const std::string target = std::string(folder) + "/target";
    fixtures::SaveFile(source, fixtures::MakeWav(pcm, fixtures::SampleFormat::kInteger16));
    const std::string command = std::string("afconvert ") + arguments + " " + source + " " + target;
    if (std::system(command.c_str()) == 0) {
        converted = fixtures::LoadFile(target);
    }
    std::remove(source.c_str());
    std::remove(target.c_str());
    std::remove(folder);
#else
    static_cast<void>(pcm);
    static_cast<void>(arguments);
#endif
    return converted;
}

} // namespace support
