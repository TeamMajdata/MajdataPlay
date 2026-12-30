// Seeks must be exact to the sample: what follows equals the output of a decoder that read everything from the start.
#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;

namespace {

constexpr double kSeconds = 12;

std::vector<NamedFile> MakeFiles() {
    const Pcm stereo = MakeSignal(44100, 2, kSeconds);
    const Bytes calibrate = LoadFile(SoundPath("calibrate.ogg"));
    std::vector<OggPage> joined = SplitOgg(calibrate);
    std::vector<OggPage> incomplete = joined;
    incomplete.erase(incomplete.begin() + 20);
    for (OggPage page : SplitOgg(calibrate)) {
        page.bytes[14] ^= 0x55;
        joined.push_back(page);
    }
    std::vector<NamedFile> files = {
        {"mp3 cbr", EncodeWith(stereo, "mp3", "libmp3lame", 128000)},
        {"mp3 vbr", EncodeWith(stereo, "mp3", "libmp3lame", 0, 2)},
        {"mp3 low bit rate", EncodeWith(stereo, "mp3", "libmp3lame", 48000)},
        {"mp3 24 kHz", EncodeWith(MakeSignal(24000, 2, kSeconds), "mp3", "libmp3lame", 64000)},
        {"mp2", MakeLayer2(400)},
        {"vorbis", calibrate},
        {"vorbis, two joined files", JoinOgg(joined)},
        {"vorbis, lost page", JoinOgg(incomplete)},
        {"opus", EncodeWith(MakeSignal(48000, 2, kSeconds), "ogg", "libopus", 96000)},
        {"opus speech", EncodeWith(MakeSignal(48000, 1, kSeconds), "ogg", "libopus", 16000)},
        {"aac adts", EncodeWith(stereo, "adts", "aac", 128000)},
        {"aac low bit rate", EncodeWith(stereo, "adts", "aac", 48000)},
        {"aac mp4", EncodeWith(stereo, "mp4", "aac", 128000)},
        {"flac", MakeFlac(stereo)},
        {"ogg flac", MakeOggFlac(stereo)},
        {"wav", MakeWav(stereo, SampleFormat::kInteger16)},
        {"ima adpcm", MakeImaWav(stereo, 2048)},
        {"microsoft adpcm", MakeMicrosoftWav(stereo, 2048)},
    };
    const NamedFile converted[] = {
        {"he-aac", Convert(stereo, "-f adts -d aach -b 64000")},
        {"he-aac 2", Convert(stereo, "-f adts -d aacp -b 32000")},
        {"he-aac mp4", Convert(stereo, "-f m4af -d aach -b 64000")},
        {"alac", Convert(stereo, "-f m4af -d alac")},
    };
    for (const NamedFile& file : converted) {
        if (!file.bytes.empty()) {
            files.push_back(file);
        }
    }
    return files;
}

void CheckSeeks(const NamedFile& file, maj_audio::Track* track, int rate, int channels) {
    const std::vector<float> reference = Decode(track, rate, channels);
    const auto frames = static_cast<int64_t>(reference.size()) / channels;
    Check(frames == track->FrameCountAt(rate), "%s at %d Hz: read %lld frames, expected %lld", file.name.c_str(), rate,
          static_cast<long long>(frames), static_cast<long long>(track->FrameCountAt(rate)));
    const auto decoder = MakeDecoder(track, rate, channels);
    Random random(11);
    std::vector<float> block(static_cast<size_t>(8000 * channels));
    std::vector<int64_t> targets = {0, 1, frames / 2, frames / 2, frames - 1, frames, frames + 5, 0};
    for (int i = 0; i < 40; i++) {
        targets.push_back(random.Below(static_cast<uint32_t>(frames)));
    }
    for (const int64_t target : targets) {
        const auto wanted = static_cast<int32_t>(1 + random.Below(8000));
        decoder->Seek(target);
        const int32_t count = decoder->Read(block.data(), wanted);
        const auto expected = static_cast<int32_t>(std::clamp<int64_t>(frames - target, 0, wanted));
        if (!Check(count == expected, "%s at %d Hz: %d frames after a seek to %lld, expected %d", file.name.c_str(), rate, count,
                   static_cast<long long>(target), expected)) {
            return;
        }
        const float* const from = reference.data() + std::min(target, frames) * channels;
        const auto size = static_cast<size_t>(count * channels);
        if (!Check(std::memcmp(block.data(), from, size * sizeof(float)) == 0, "%s at %d Hz, %d channels: a seek to %lld is off by %.1f dB",
                   file.name.c_str(), rate, channels, static_cast<long long>(target), Difference(block.data(), from, size))) {
            return;
        }
    }
}

void CheckBlockSizes(const NamedFile& file, maj_audio::Track* track) {
    const std::vector<float> reference = Decode(track, 48000, 2, 4096);
    for (const int block_frames : {1, 7, 960, 100000}) {
        Check(Decode(track, 48000, 2, block_frames) == reference, "%s: blocks of %d frames change the output", file.name.c_str(), block_frames);
    }
}

// Decodes without any restart, as a download.
std::vector<float> DecodeContinuously(const Bytes& file, int channels) {
    const auto feed = maj_audio::Feed::Create(0, static_cast<int32_t>(file.size()));
    feed->Write(file.data(), static_cast<int32_t>(file.size()));
    feed->End(false);
    MajAudioTrackInfo info;
    std::unique_ptr<maj_audio::Decoder> decoder;
    const MajAudioResult result = maj_audio::Feed::CreateDecoder(feed, 0, 0, &info, &decoder);
    Check(result == MAJ_AUDIO_OK, "the feed returned %d", static_cast<int>(result));
    return decoder ? ReadAll(decoder.get(), channels) : std::vector<float> {};
}

// The energy above about a quarter of the sample rate, in decibels.
double HighBandEnergy(const std::vector<float>& samples, size_t start, size_t size, size_t channels) {
    double energy = 1e-9;
    for (size_t i = start + 4 * channels; i < start + size; i++) {
        const auto at = [&](size_t delay) { return static_cast<double>(samples[i - delay * channels]); };
        const double high = (at(0) - 4 * at(1) + 6 * at(2) - 4 * at(3) + at(4)) / 16;
        energy += high * high;
    }
    return 10 * std::log10(energy);
}

// The codecs that restart now and then must not sound different for it. Noise that is random in every decoder may differ in its
// samples, but not in its energy.
void CheckRestarts(const NamedFile& file, maj_audio::Track* track, bool has_random_noise) {
    const auto channels = static_cast<size_t>(track->info().channels);
    const std::vector<float> restarted = Decode(track);
    const std::vector<float> continuous = DecodeContinuously(file.bytes, track->info().channels);
    if (!Check(restarted.size() == continuous.size(), "%s: a feed decodes %zu samples instead of %zu", file.name.c_str(), continuous.size(),
               restarted.size())) {
        return;
    }
    const size_t block = 2048 * channels;
    double difference = -240;
    double lowest = 0;
    for (size_t start = 0; start + block <= restarted.size(); start += block) {
        difference = std::max(difference, Difference(&restarted[start], &continuous[start], block));
        const double expected = HighBandEnergy(continuous, start, block, channels);
        if (expected > -40) {
            lowest = std::min(lowest, HighBandEnergy(restarted, start, block, channels) - expected);
        }
    }
    std::printf("%s: restarts change blocks by up to %.1f dB, their high band by %.1f dB\n", file.name.c_str(), difference, lowest);
    Check(has_random_noise || difference < -60, "%s: restarts change the output", file.name.c_str());
    Check(lowest > -3, "%s: the high band is missing after a restart", file.name.c_str());
}

} // namespace

int main() {
    for (const NamedFile& file : MakeFiles()) {
        const auto track = Open(file);
        if (!track) {
            continue;
        }
        const int channels = track->info().channels;
        CheckSeeks(file, track.get(), track->info().sample_rate, channels);
        CheckSeeks(file, track.get(), 48000, 2);
        CheckSeeks(file, track.get(), 44100, 1);
        CheckSeeks(file, track.get(), 96000, 2);
        CheckBlockSizes(file, track.get());
        // A download cannot start with the audio of an MP4 file, but the audio stays the same when the index moves.
        const bool has_index_at_end = file.name == "aac mp4";
        const NamedFile download = {file.name, has_index_at_end ? WithIndexFirst(file.bytes) : file.bytes};
        CheckRestarts(download, track.get(), file.name.find("aac") != std::string::npos);
        std::printf("%s: %lld frames\n", file.name.c_str(), static_cast<long long>(track->info().frame_count));
    }
    return Finish();
}
