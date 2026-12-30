// Every container and codec: the format, the exact length, the first sample, and the conversions of channels and sample rates.
#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;

namespace {

constexpr double kPi = 3.14159265358979323846;
constexpr double kSeconds = 5;

struct Expectation {
    int64_t frames = 0;
    // The place of the first sample of the original in the decoded signal.
    int offset = 0;
    const char* codec = "";
    const char* container = "";
};

std::string Describe(const Expectation& expected, const MajAudioTrackInfo& info) {
    char text[200];
    std::snprintf(text, sizeof(text), "%lld frames of %s in %s instead of %lld of %s in %s", static_cast<long long>(info.frame_count), info.codec,
                  info.container, static_cast<long long>(expected.frames), expected.codec, expected.container);
    return text;
}

std::vector<float> CheckInfo(const NamedFile& file, const Pcm& original, const Expectation& expected) {
    const auto track = Open(file);
    if (!track) {
        return {};
    }
    const MajAudioTrackInfo& info = track->info();
    const bool names_match = std::strcmp(info.codec, expected.codec) == 0 && std::strcmp(info.container, expected.container) == 0;
    Check(names_match && info.frame_count == expected.frames, "%s: %s", file.name.c_str(), Describe(expected, info).c_str());
    Check(info.sample_rate == original.rate && info.channels == original.channels, "%s: %d Hz, %d channels", file.name.c_str(), info.sample_rate,
          info.channels);
    Check(std::fabs(info.duration_seconds - static_cast<double>(info.frame_count) / info.sample_rate) < 1e-9, "%s: %f seconds",
          file.name.c_str(), info.duration_seconds);
    std::vector<float> samples = Decode(track.get());
    Check(static_cast<int64_t>(samples.size()) == info.frame_count * info.channels, "%s: decodes %zu samples", file.name.c_str(), samples.size());
    return samples;
}

void CheckLossless(const NamedFile& file, const Pcm& original, double scale, const char* codec, const char* container) {
    const std::vector<float> samples = CheckInfo(file, original, {original.frames(), 0, codec, container});
    bool equal = samples.size() == original.samples.size();
    for (size_t i = 0; equal && i < samples.size(); i++) {
        const double value = original.samples[i];
        const double expected = scale == 0 ? value : std::round(Clip(value) * (scale - 1)) / scale;
        equal = samples[i] == static_cast<float>(expected);
    }
    Check(equal, "%s: other samples than the original", file.name.c_str());
}

void CheckLossy(const NamedFile& file, const Pcm& original, const Expectation& expected) {
    if (file.bytes.empty()) {
        std::printf("%s: skipped, this system has no encoder for it\n", file.name.c_str());
        return;
    }
    const std::vector<float> samples = CheckInfo(file, original, expected);
    const int offset = FindOffset(original.samples, samples, original.channels);
    Check(offset == expected.offset, "%s: starts at %d instead of %d", file.name.c_str(), offset, expected.offset);
}

void CheckWaveFormats() {
    const struct {
        SampleFormat format;
        double scale;
        const char* codec;
    } kFormats[] = {
        {SampleFormat::kUnsigned8, 128, "pcm_u8"},          {SampleFormat::kInteger16, 32768, "pcm_s16le"},
        {SampleFormat::kInteger24, 8388608, "pcm_s24le"},   {SampleFormat::kInteger32, 2147483648.0, "pcm_s32le"},
        {SampleFormat::kFloat32, 0, "pcm_f32le"},           {SampleFormat::kFloat64, 0, "pcm_f64le"},
    };
    const Pcm stereo = MakeSignal(44100, 2, kSeconds);
    for (const auto& format : kFormats) {
        for (const bool extensible : {false, true}) {
            CheckLossless({format.codec, MakeWav(stereo, format.format, extensible)}, stereo, format.scale, format.codec, "wav");
        }
    }
    for (int channels = 1; channels <= 8; channels++) {
        const Pcm signal = MakeSignal(48000, channels, 1);
        CheckLossless({"wav with " + std::to_string(channels) + " channels", MakeWav(signal, SampleFormat::kInteger16, channels > 2)}, signal, 32768,
                      "pcm_s16le", "wav");
    }
    // Float samples may be louder than full scale, and stay so.
    Pcm loud = stereo;
    for (float& sample : loud.samples) {
        sample *= 5;
    }
    CheckLossless({"loud wav", MakeWav(loud, SampleFormat::kFloat32)}, loud, 0, "pcm_f32le", "wav");
}

// Recorders that were stopped the hard way leave zeros or the largest numbers in the header.
void CheckWaveSizes() {
    const Pcm signal = MakeSignal(44100, 2, kSeconds);
    const Bytes data = EncodeSamples(signal, SampleFormat::kInteger16);
    const auto data_size = static_cast<int64_t>(data.size());
    const struct {
        int64_t riff_size;
        int64_t data_size;
    } kSizes[] = {{0, -1}, {-1, 0}, {0, 0}, {0xFFFFFFFF, 0xFFFFFFFF}, {-1, data_size + 100000}, {1000, -1}, {-1, 0x7FFFFFFF}};
    for (const auto& sizes : kSizes) {
        WavSpec spec = PcmWavSpec(signal, SampleFormat::kInteger16, false);
        spec.riff_size = sizes.riff_size;
        spec.data_size = sizes.data_size;
        const std::string name = "wav with sizes " + std::to_string(sizes.riff_size) + " and " + std::to_string(sizes.data_size);
        CheckLossless({name, WavFile(spec, data)}, signal, 32768, "pcm_s16le", "wav");
    }
}

void CheckLosslessFiles() {
    const Pcm signal = MakeSignal(44100, 2, kSeconds);
    CheckLossless({"aiff", MakeAiff(signal)}, signal, 32768, "pcm_s16be", "aiff");
    CheckLossless({"flac", MakeFlac(signal)}, signal, 32768, "flac", "flac");
    CheckLossless({"ogg flac", MakeOggFlac(signal)}, signal, 32768, "flac", "ogg");
    Bytes tagged = Id3Tag(100000);
    const Bytes flac = MakeFlac(signal);
    Append(&tagged, flac.data(), flac.size());
    CheckLossless({"flac behind an ID3 tag", tagged}, signal, 32768, "flac", "flac");
    const Bytes alac = Convert(signal, "-f m4af -d alac");
    const Bytes compressed = Convert(signal, "-f flac -d flac");
    if (!alac.empty() && !compressed.empty()) {
        CheckLossless({"alac", alac}, signal, 32768, "alac", "mov");
        CheckLossless({"compressed flac", compressed}, signal, 32768, "flac", "flac");
    }
}

void CheckAdpcm() {
    const Pcm signal = MakeSignal(44100, 2, kSeconds);
    // Whole blocks of 2041 and 2036 frames.
    CheckLossy({"ima adpcm", MakeImaWav(signal, 2048)}, signal, {109 * 2041, 0, "adpcm_ima_wav", "wav"});
    CheckLossy({"microsoft adpcm", MakeMicrosoftWav(signal, 2048)}, signal, {109 * 2036, 0, "adpcm_ms", "wav"});
    Bytes cut = MakeImaWav(signal, 2048);
    cut.resize(cut.size() - 700);
    CheckLossy({"cut ima adpcm", cut}, signal, {108 * 2041, 0, "adpcm_ima_wav", "wav"});
}

void CheckOgg() {
    const Pcm signal = MakeSignal(48000, 2, kSeconds);
    CheckLossy({"opus", EncodeWith(signal, "ogg", "libopus", 96000)}, signal, {signal.frames(), 0, "opus", "ogg"});
    const Pcm mono = MakeSignal(48000, 1, kSeconds);
    CheckLossy({"mono opus", EncodeWith(mono, "ogg", "libopus", 32000)}, mono, {mono.frames(), 0, "opus", "ogg"});

    const NamedFile vorbis = {"vorbis", LoadFile(SoundPath("calibrate.ogg"))};
    const auto track = Open(vorbis);
    Check(track->info().frame_count == 352800 && track->info().sample_rate == 44100, "calibrate.ogg has %lld frames",
          static_cast<long long>(track->info().frame_count));
    const std::vector<float> complete = Decode(track.get());
    std::vector<OggPage> pages = SplitOgg(vorbis.bytes);
    const int64_t lost_from = pages[19].granule();
    const int64_t lost_to = pages[20].granule();
    std::vector<OggPage> incomplete = pages;
    incomplete.erase(incomplete.begin() + 20);
    const auto damaged = Open({"vorbis with a lost page", JoinOgg(incomplete)});
    Check(damaged->info().frame_count == 352800, "a lost page shortens the file to %lld", static_cast<long long>(damaged->info().frame_count));
    const std::vector<float> samples = Decode(damaged.get());
    // The packets at both ends of the hole miss a neighbour.
    constexpr int64_t kMargin = 4096;
    const auto before = static_cast<size_t>((lost_from - kMargin) * 2);
    const auto after = static_cast<size_t>((lost_to + kMargin) * 2);
    Check(std::equal(complete.begin(), complete.begin() + static_cast<std::ptrdiff_t>(before), samples.begin()), "the audio before a lost page changes");
    Check(std::equal(complete.begin() + static_cast<std::ptrdiff_t>(after), complete.end(), samples.begin() + static_cast<std::ptrdiff_t>(after)),
          "the audio behind a lost page moves");
    const auto middle = static_cast<size_t>((lost_from + lost_to) / 2 * 2);
    Check(samples[middle] == 0 && samples[middle + 1] == 0, "a lost page is not silent");

    // BASS cuts a first page that claims to start before zero, and ignores a clock that starts late.
    for (const int64_t shift : {-100, 1000, 100000}) {
        std::vector<OggPage> shifted = pages;
        // The first two pages hold the headers.
        for (size_t i = 2; i < shifted.size(); i++) {
            shifted[i].SetGranule(shifted[i].granule() + shift);
        }
        const auto moved = Open({"vorbis with another clock", JoinOgg(shifted)});
        const int64_t expected = 352800 + std::min<int64_t>(shift, 0);
        Check(moved->info().frame_count == expected, "a clock shifted by %lld gives %lld frames", static_cast<long long>(shift),
              static_cast<long long>(moved->info().frame_count));
    }
}

void CheckAac() {
    const Pcm signal = MakeSignal(44100, 2, kSeconds);
    const Bytes adts = EncodeWith(signal, "adts", "aac", 128000);
    const Bytes mp4 = EncodeWith(signal, "mp4", "aac", 128000);
    // The encoder of FFmpeg adds 1024 frames at the start and fills up the last packet.
    const int64_t raw = (signal.frames() + 1023) / 1024 * 1024 + 1024;
    const auto padding = static_cast<int>(raw - 1024 - signal.frames());
    CheckLossy({"adts", adts}, signal, {raw, 1024, "aac", "aac"});
    CheckLossy({"mp4", mp4}, signal, {raw, 1024, "aac", "mov"});
    CheckLossy({"mp4 with its index first", WithIndexFirst(mp4)}, signal, {raw, 1024, "aac", "mov"});
    CheckLossy({"mp4 with delays", WithITunesDelays(mp4, 1024, padding)}, signal, {signal.frames(), 0, "aac", "mov"});
    CheckLossy({"mp4 with long delays", WithITunesDelays(mp4, 3000, 2500)}, signal, {raw - 5500, 1024 - 3000, "aac", "mov"});
    CheckLossy({"mp4 with absurd delays", WithITunesDelays(mp4, 1 << 30, 100)}, signal, {raw, 1024, "aac", "mov"});

    CheckLossy({"apple m4a", Convert(signal, "-f m4af -d 'aac ' -b 128000")}, signal, {signal.frames(), 0, "aac", "mov"});
    // The delays of the file do not include the 962 samples by which a decoder delays the high band. Windows ignores them, too.
    CheckLossy({"apple he-aac m4a", Convert(signal, "-f m4af -d aach -b 64000")}, signal, {signal.frames(), 962, "aac", "mov"});
    const int64_t apple_raw = (signal.frames() + 2112 + 1023) / 1024 * 1024;
    CheckLossy({"apple adts", Convert(signal, "-f adts -d 'aac ' -b 128000")}, signal, {apple_raw, 2112, "aac", "aac"});
    CheckLossy({"apple loas", Convert(signal, "-f loas -d 'aac ' -b 128000")}, signal, {apple_raw, 2112, "aac_latm", "loas"});
}

// Mono plays at full volume on both sides, as BASS does it. Downmixes never get louder than the source.
void CheckChannels() {
    const Pcm mono = MakeSignal(44100, 1, 1);
    const std::vector<float> doubled = Decode(Open({"mono", MakeWav(mono, SampleFormat::kFloat32)}).get(), 0, 2);
    bool equal = doubled.size() == mono.samples.size() * 2;
    for (size_t i = 0; equal && i < mono.samples.size(); i++) {
        equal = doubled[2 * i] == mono.samples[i] && doubled[2 * i + 1] == mono.samples[i];
    }
    Check(equal, "mono does not play at full volume on both sides");

    Pcm stereo;
    stereo.rate = 44100;
    stereo.channels = 2;
    stereo.samples = {1, 1, 1, 0, 0, -1, 0.5f, 0.25f};
    const std::vector<float> mixed = Decode(Open({"stereo", MakeWav(stereo, SampleFormat::kFloat32)}).get(), 0, 1);
    const std::vector<float> expected = {1, 0.5f, -0.5f, 0.375f};
    Check(mixed.size() == 4 && Difference(mixed.data(), expected.data(), 4) < -100, "stereo is not averaged to mono");

    // One frame for each of the six channels, and one with all of them: left, right, center, bass, left and right surround.
    Pcm surround;
    surround.rate = 48000;
    surround.channels = 6;
    surround.samples.assign(7 * 6, 0);
    for (size_t i = 0; i < 6; i++) {
        surround.samples[i * 6 + i] = 1;
        surround.samples[6 * 6 + i] = 1;
    }
    const std::vector<float> down = Decode(Open({"5.1", MakeWav(surround, SampleFormat::kFloat32, true)}).get(), 0, 2);
    if (Check(down.size() == 14, "5.1 decodes to %zu samples", down.size())) {
        Check(down[0] > 0.3f && down[1] == 0 && down[2] == 0 && down[3] == down[0], "left and right are not kept");
        Check(down[4] > 0.2f && down[4] == down[5], "the center is not in the middle");
        Check(down[8] > 0.2f && down[9] == 0 && down[10] == 0 && down[11] == down[8], "the surround channels are not kept");
        Check(down[12] <= 1.0001f && down[13] <= 1.0001f, "the downmix clips at %f", static_cast<double>(down[12]));
    }
}

// Compares the resampled signal with the same tones made at the other rate, from the first to the last sample.
void CheckSampleRates() {
    const int kRates[][2] = {{44100, 48000}, {24000, 48000}, {22050, 48000}, {48000, 44100}, {8000, 48000},
                             {96000, 48000}, {192000, 44100}, {44100, 44099}, {11025, 44100}};
    for (const auto& rates : kRates) {
        const double limit = std::min(rates[0], rates[1]) * 0.4;
        const auto tone = [limit](double time) {
            // Fades in and out, because a resampler cannot follow a jump.
            const double envelope = std::sin(kPi * time / 1.5);
            return 0.2 * envelope * envelope * (std::sin(2 * kPi * 440 * time) + std::sin(2 * kPi * limit * time) + std::sin(2 * kPi * 0.51 * limit * time));
        };
        Pcm signal;
        signal.rate = rates[0];
        signal.channels = 1;
        for (int i = 0; i < rates[0] * 3 / 2; i++) {
            signal.samples.push_back(static_cast<float>(tone(static_cast<double>(i) / rates[0])));
        }
        const auto track = Open({"tones", MakeWav(signal, SampleFormat::kFloat32)});
        const std::vector<float> samples = Decode(track.get(), rates[1]);
        const int64_t expected = (signal.frames() * rates[1] + rates[0] - 1) / rates[0];
        Check(static_cast<int64_t>(samples.size()) == expected && track->FrameCountAt(rates[1]) == expected, "%d to %d Hz: %zu frames instead of %lld",
              rates[0], rates[1], samples.size(), static_cast<long long>(expected));
        std::vector<float> ideal;
        for (size_t i = 0; i < samples.size(); i++) {
            ideal.push_back(static_cast<float>(tone(static_cast<double>(i) / rates[1])));
        }
        const double difference = Difference(samples.data(), ideal.data(), samples.size());
        std::printf("%d to %d Hz: %.1f dB from the ideal signal\n", rates[0], rates[1], difference);
        Check(difference < -60, "%d to %d Hz: %.1f dB from the ideal signal", rates[0], rates[1], difference);
    }
}

void CheckArguments() {
    const auto track = Open({"wav", MakeWav(MakeSignal(44100, 2, 1), SampleFormat::kInteger16)});
    std::unique_ptr<maj_audio::Decoder> decoder;
    Check(track->CreateDecoder(100, 2, &decoder) == MAJ_AUDIO_ERROR_ARGUMENT, "accepts 100 Hz");
    Check(track->CreateDecoder(48000, 9, &decoder) == MAJ_AUDIO_ERROR_ARGUMENT, "accepts 9 channels");
    Check(track->CreateDecoder(-1, -1, &decoder) == MAJ_AUDIO_ERROR_ARGUMENT && !decoder, "accepts negative numbers");
    Check(track->FrameCountAt(0) == 44100 && track->FrameCountAt(22050) == 22050, "wrong length at another rate");
}

} // namespace

int main() {
    CheckWaveFormats();
    CheckWaveSizes();
    CheckLosslessFiles();
    CheckAdpcm();
    CheckOgg();
    CheckAac();
    CheckChannels();
    CheckSampleRates();
    CheckArguments();
    return Finish();
}
