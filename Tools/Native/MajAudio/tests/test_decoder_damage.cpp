// Damaged, cut and hostile files: they fail or play what is left, but never crash, hang or take absurd amounts of memory.
//
// The environment variable MAJ_AUDIO_FUZZ_SECONDS sets how long the random part runs, MAJ_AUDIO_FUZZ_SEED where it starts, and
// MAJ_AUDIO_FUZZ_FILE a file that receives each input before it is used, so that it survives a crash.
#include <sys/resource.h>

#include <chrono>

#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;
using maj_audio::Decoder;
using maj_audio::Feed;
using maj_audio::Track;

namespace {

using Clock = std::chrono::steady_clock;

double SecondsSince(Clock::time_point start) { return std::chrono::duration<double>(Clock::now() - start).count(); }

std::vector<NamedFile> MakeFiles(double seconds) {
    const Pcm stereo = MakeSignal(44100, 2, seconds);
    const Pcm studio = MakeSignal(48000, 2, seconds);
    const Bytes mp4 = WithITunesDelays(EncodeWith(stereo, "mp4", "aac", 128000), 1024, 500);
    const Bytes calibrate = LoadFile(SoundPath("calibrate.ogg"));
    Bytes tagged = Id3Tag(500);
    const Bytes mp3 = EncodeWith(stereo, "mp3", "libmp3lame", 128000);
    Append(&tagged, mp3.data(), mp3.size());
    std::vector<NamedFile> files = {
        {"mp3", mp3},
        {"mp3 with a tag", tagged},
        {"mp2", MakeLayer2(static_cast<int>(seconds * 38))},
        {"vorbis", Bytes(calibrate.begin(), calibrate.begin() + static_cast<std::ptrdiff_t>(calibrate.size() / 3))},
        {"opus", EncodeWith(studio, "ogg", "libopus", 96000)},
        {"adts", EncodeWith(stereo, "adts", "aac", 128000)},
        {"mp4", mp4},
        {"mp4 with its index first", WithIndexFirst(mp4)},
        {"matroska", EncodeWith(studio, "matroska", "libopus", 96000)},
        {"flac", MakeFlac(stereo, 1024)},
        {"ogg flac", MakeOggFlac(stereo)},
        {"wav", MakeWav(stereo, SampleFormat::kInteger16)},
        {"extensible wav", MakeWav(MakeSignal(48000, 6, seconds / 3), SampleFormat::kInteger24, true)},
        {"ima adpcm", MakeImaWav(stereo, 1024)},
        {"microsoft adpcm", MakeMicrosoftWav(stereo, 1024)},
        {"aiff", MakeAiff(stereo)},
    };
    const NamedFile converted[] = {
        {"he-aac", Convert(stereo, "-f adts -d aacp -b 32000")},
        {"alac", Convert(stereo, "-f m4af -d alac")},
        {"caf", Convert(stereo, "-f caff -d 'aac '")},
        {"loas", Convert(stereo, "-f loas -d 'aac '")},
        {"small flac", Convert(stereo, "-f flac -d flac")},
    };
    for (const NamedFile& file : converted) {
        if (!file.bytes.empty()) {
            files.push_back(file);
        }
    }
    return files;
}

MajAudioResult TryOpen(const Bytes& bytes, std::shared_ptr<Track>* track) { return Track::Open(bytes.data(), bytes.size(), track); }

// A file that was not downloaded completely plays up to the cut, and what plays is the same as in the complete file.
void CheckCuts() {
    for (const NamedFile& file : MakeFiles(6)) {
        if (file.name == "mp4" || file.name == "alac") {
            continue;
        }
        const auto complete = Open(file);
        const auto cut = Open({file.name + ", cut", Bytes(file.bytes.begin(), file.bytes.begin() + static_cast<std::ptrdiff_t>(file.bytes.size() * 3 / 5))});
        if (!complete || !cut) {
            continue;
        }
        const double share = static_cast<double>(cut->info().frame_count) / static_cast<double>(complete->info().frame_count);
        // Ogg pages hold up to a second, of which an incomplete one is lost.
        Check(share > 0.35 && share < 0.75, "%s: 60 percent of the file play %.0f percent of the audio", file.name.c_str(), share * 100);
        const std::vector<float> expected = Decode(complete.get());
        const std::vector<float> samples = Decode(cut.get());
        // The delays of a cut MP3 file with a tag do not count, so its first frames are extra.
        const bool has_tag = file.name.find("mp3") == 0;
        const size_t extra = has_tag ? 576 * 2 : 0;
        // The packet that was cut is not complete, and the longest one has 4608 frames.
        const size_t size = std::min(samples.size() - extra, expected.size()) - 2 * 4608;
        Check(std::equal(samples.begin() + static_cast<std::ptrdiff_t>(extra), samples.begin() + static_cast<std::ptrdiff_t>(extra + size), expected.begin()),
              "%s: a cut changes the audio in front of it", file.name.c_str());
    }
}

void CheckGarbage() {
    Random random(21);
    std::shared_ptr<Track> track;
    Check(Track::Open(nullptr, 0, &track) == MAJ_AUDIO_ERROR_ARGUMENT, "accepts nothing");
    for (const size_t size : {1, 2, 3, 4, 9, 10, 15, 16, 17, 100, 5000, 100000, 3000000}) {
        for (const int kind : {0, 1, 2}) {
            Bytes bytes(size, kind == 1 ? 0xFF : 0);
            for (uint8_t& byte : bytes) {
                byte = kind == 2 ? static_cast<uint8_t>(random.Next()) : byte;
            }
            const MajAudioResult result = TryOpen(bytes, &track);
            Check(result == MAJ_AUDIO_ERROR_FORMAT && !track, "%zu bytes of garbage return %d", size, static_cast<int>(result));
        }
    }
    // Only the first bytes of each format, with nothing or garbage behind them.
    for (const NamedFile& file : MakeFiles(1)) {
        for (const size_t size : {4, 8, 12, 16, 20, 27, 36, 44, 58, 64, 100, 200}) {
            Bytes bytes(file.bytes.begin(), file.bytes.begin() + static_cast<std::ptrdiff_t>(size));
            TryOpen(bytes, &track);
            bytes.resize(20000);
            TryOpen(bytes, &track);
        }
    }
}

// Tables and sizes of an index that promise far more than the file has.
void CheckHugeNumbers() {
    const Bytes mp4 = WithIndexFirst(EncodeWith(MakeSignal(44100, 2, 3), "mp4", "aac", 128000));
    for (const char* table : {"stsz", "stts", "stsc", "stco", "mdhd", "tkhd", "mdat", "moov", "trak"}) {
        const auto place = static_cast<size_t>(Find(mp4, table));
        for (const size_t offset : {size_t {8}, size_t {12}, size_t {16}, size_t {20}}) {
            for (const uint32_t value : {0xFFFFFFFFu, 0x7FFFFFFFu, 0x10000000u, 0x00FFFFFFu}) {
                Bytes bytes = mp4;
                WriteBig(bytes.data() + place + offset, value, 4);
                std::shared_ptr<Track> track;
                TryOpen(bytes, &track);
            }
        }
    }
    // Every sample has one byte, and there are more of them than bytes.
    Bytes bytes = mp4;
    const auto sizes = static_cast<size_t>(Find(bytes, "stsz"));
    WriteBig(bytes.data() + sizes + 8, 1, 4);
    WriteBig(bytes.data() + sizes + 12, 0x08000000, 4);
    const auto chunks = static_cast<size_t>(Find(bytes, "stsc"));
    WriteBig(bytes.data() + chunks + 16, 0x08000000, 4);
    std::shared_ptr<Track> track;
    TryOpen(bytes, &track);
}

Bytes Mutate(const Bytes& source, Random* random) {
    Bytes bytes = source;
    const uint32_t count = 1 + random->Below(12);
    for (uint32_t i = 0; i < count && !bytes.empty(); i++) {
        // The headers matter most, so half of the changes go there.
        const auto size = static_cast<uint32_t>(bytes.size());
        const uint32_t place = random->Below(random->Below(2) == 0 ? std::min(size, 700u) : size);
        const uint32_t length = std::min(size - place, 1 + random->Below(random->Below(8) == 0 ? 3000 : 8));
        const auto begin = bytes.begin() + static_cast<std::ptrdiff_t>(place);
        const auto end = begin + static_cast<std::ptrdiff_t>(length);
        switch (random->Below(8)) {
            case 0: *begin = static_cast<uint8_t>(*begin ^ 1u << random->Below(8)); break;
            case 1: std::generate(begin, end, [random] { return static_cast<uint8_t>(random->Next()); }); break;
            case 2: std::fill(begin, end, uint8_t {0}); break;
            case 3: std::fill(begin, end, uint8_t {0xFF}); break;
            case 4: bytes.erase(begin, end); break;
            case 5: {
                const Bytes copy(begin, end);
                bytes.insert(bytes.begin() + random->Below(size), copy.begin(), copy.end());
                break;
            }
            case 6: *begin = static_cast<uint8_t>(random->Next()); break;
            default:
                if (random->Below(4) == 0) {
                    bytes.resize(place);
                }
                break;
        }
    }
    return bytes;
}

constexpr int64_t kPlayedFrames = 400000;

// Returns whether the file opens, which most damaged files do.
bool PlayTrack(const Bytes& bytes, Random* random) {
    std::shared_ptr<Track> track;
    if (TryOpen(bytes, &track) != MAJ_AUDIO_OK) {
        return false;
    }
    static const int kRates[] = {0, 48000, 44100, 8000};
    const int rate = kRates[random->Below(4)];
    const auto channels = static_cast<int>(1 + random->Below(3));
    std::unique_ptr<Decoder> decoder;
    if (!Check(track->CreateDecoder(rate, channels, &decoder) == MAJ_AUDIO_OK, "an open file has no decoder")) {
        return true;
    }
    const int64_t frames = track->FrameCountAt(rate);
    std::vector<float> block(static_cast<size_t>(4096 * channels));
    int64_t played = 0;
    int32_t count = 1;
    while (count > 0 && played < kPlayedFrames) {
        count = decoder->Read(block.data(), 4096);
        played += std::max(count, 0);
    }
    Check(count >= 0 && (played == frames || (played < frames && played >= kPlayedFrames)), "played %lld of %lld frames, the last read returned %d",
          static_cast<long long>(played), static_cast<long long>(frames), count);
    for (int i = 0; i < 3; i++) {
        const auto target = static_cast<int64_t>(random->Next()) % (frames + 10);
        decoder->Seek(target);
        const int32_t expected = static_cast<int32_t>(std::clamp<int64_t>(frames - target, 0, 1000));
        Check(decoder->Read(block.data(), 1000) == expected, "wrong count after a seek to %lld of %lld", static_cast<long long>(target),
              static_cast<long long>(frames));
    }
    return true;
}

void PlayFeed(const Bytes& bytes) {
    const auto feed = Feed::Create(static_cast<int64_t>(bytes.size()), static_cast<int32_t>(bytes.size() + 1));
    feed->Write(bytes.data(), static_cast<int32_t>(bytes.size()));
    feed->End(false);
    MajAudioTrackInfo info;
    std::unique_ptr<Decoder> decoder;
    if (Feed::CreateDecoder(feed, 48000, 2, &info, &decoder) != MAJ_AUDIO_OK) {
        return;
    }
    std::vector<float> block(8192);
    for (int64_t played = 0; played < kPlayedFrames && decoder->Read(block.data(), 4096) > 0;) {
        played += 4096;
    }
}

uint64_t ReadNumber(const char* variable, uint64_t fallback) {
    const char* value = std::getenv(variable);
    return value ? std::strtoull(value, nullptr, 10) : fallback;
}

void Fuzz() {
    const std::vector<NamedFile> files = MakeFiles(1);
    const auto seconds = static_cast<double>(ReadNumber("MAJ_AUDIO_FUZZ_SECONDS", 5));
    const uint64_t first_seed = ReadNumber("MAJ_AUDIO_FUZZ_SEED", 1);
    const char* const copy = std::getenv("MAJ_AUDIO_FUZZ_FILE");
    const auto start = Clock::now();
    uint64_t seed = first_seed;
    uint64_t opened = 0;
    double slowest = 0;
    for (; SecondsSince(start) < seconds; seed++) {
        Random random(seed);
        const NamedFile& file = files[random.Below(static_cast<uint32_t>(files.size()))];
        const Bytes bytes = Mutate(file.bytes, &random);
        if (copy) {
            SaveFile(copy, bytes);
        }
        const auto began = Clock::now();
        const int failures = Failures();
        opened += PlayTrack(bytes, &random) ? 1 : 0;
        PlayFeed(bytes);
        const double duration = SecondsSince(began);
        slowest = std::max(slowest, duration);
        Check(duration < 10, "took %.1f seconds", duration);
        if (Failures() != failures) {
            std::printf("  with seed %llu, made from %s\n", static_cast<unsigned long long>(seed), file.name.c_str());
        }
    }
    const uint64_t count = seed - first_seed;
    std::printf("%llu random files, %llu of them open, the slowest took %.2f seconds\n", static_cast<unsigned long long>(count),
                static_cast<unsigned long long>(opened), slowest);
    Check(opened * 2 > count, "most random files are rejected at once, which tests little");
}

void CheckMemory() {
    rusage usage {};
    getrusage(RUSAGE_SELF, &usage);
#if defined(__APPLE__)
    const double megabytes = static_cast<double>(usage.ru_maxrss) / 1e6;
#else
    const double megabytes = static_cast<double>(usage.ru_maxrss) / 1e3;
#endif
    std::printf("%.0f MB at most\n", megabytes);
#if !defined(__SANITIZE_ADDRESS__) && !(defined(__has_feature) && __has_feature(address_sanitizer))
    Check(megabytes < 700, "takes %.0f MB", megabytes);
#endif
}

} // namespace

int main() {
    CheckCuts();
    CheckGarbage();
    CheckHugeNumbers();
    CheckMemory();
    Fuzz();
    CheckMemory();
    return Finish();
}
