// The rules by which BASS places MPEG audio on the timeline. The numbers were measured with BASS 2.4 on Windows, macOS and Linux; the
// program parity_bass.cpp repeats the comparison with the library itself.
#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;

namespace {

constexpr int kFrame = 1152;
constexpr int kDecoderDelay = 529;

// A layer III file with an Info frame, and the same audio without it.
struct Source {
    Bytes tagged;
    Bytes plain;
    // Every sample that the codec returns, except the first 529.
    std::vector<float> decoded;
    int64_t frame_count = 0;
    size_t info = 0;
};

Source MakeSource() {
    Source source;
    const Bytes file = EncodeWith(MakeSignal(44100, 2, 5), "mp3", "libmp3lame", 128000);
    source.tagged = Bytes(file.begin() + static_cast<std::ptrdiff_t>(Id3Size(file)), file.end());
    source.plain = WithoutInfoFrame(source.tagged);
    source.decoded = Decode(Open({"plain", source.plain}).get());
    source.frame_count = static_cast<int64_t>(MpegFrames(source.plain).size());
    source.info = static_cast<size_t>(Find(source.tagged, "Info"));
    return source;
}

// The places of the fields of the tag, which has all optional parts.
constexpr size_t kFrameCount = 8;
constexpr size_t kByteCount = 12;
constexpr size_t kEncoderName = 120;
constexpr size_t kDelays = 141;

Bytes WithField(const Source& source, size_t field, uint32_t value, int size) {
    Bytes file = source.tagged;
    WriteBig(file.data() + source.info + field, value, size);
    return file;
}

Bytes WithDelays(const Source& source, uint32_t delay, uint32_t padding) { return WithField(source, kDelays, delay << 12 | padding, 3); }

// Expects a file that plays the samples of the source from one place to another, counted from the first decoded one.
void CheckRange(const Source& source, const NamedFile& file, int64_t start, int64_t trimmed) {
    const auto track = Open(file);
    if (!track) {
        return;
    }
    const std::vector<float> samples = Decode(track.get());
    const int64_t expected = source.frame_count * kFrame - start - trimmed;
    if (!Check(track->info().frame_count == expected, "%s: %lld frames instead of %lld", file.name.c_str(),
               static_cast<long long>(track->info().frame_count), static_cast<long long>(expected))) {
        return;
    }
    const auto first = source.decoded.begin() + (start - kDecoderDelay) * 2;
    Check(std::equal(samples.begin(), samples.end(), first), "%s: does not start at sample %lld", file.name.c_str(), static_cast<long long>(start));
}

void CheckTags(const Source& source) {
    CheckRange(source, {"no tag", source.plain}, 529, 0);
    const auto padding = static_cast<int64_t>(ReadBig32(source.tagged.data() + source.info + kDelays - 1) & 0xFFF);
    CheckRange(source, {"tag of the encoder", source.tagged}, 1105, padding - 529);
    CheckRange(source, {"delay 0, padding 0", WithDelays(source, 0, 0)}, 529, 0);
    CheckRange(source, {"delay 0, padding 1000", WithDelays(source, 0, 1000)}, 529, 471);
    CheckRange(source, {"delay 576, padding 100", WithDelays(source, 576, 100)}, 1105, 0);
    CheckRange(source, {"delay 576, padding 3000", WithDelays(source, 576, 3000)}, 1105, 2471);
    CheckRange(source, {"delay 3000, padding 600", WithDelays(source, 3000, 600)}, 3529, 71);

    CheckRange(source, {"another encoder", WithField(source, kEncoderName, 0x474F474F, 4)}, 1105, padding - 529);
    CheckRange(source, {"no encoder", WithField(source, kEncoderName, 0, 1)}, 529, 0);
    CheckRange(source, {"wrong frame count", WithField(source, kFrameCount, 10, 4)}, 1105, padding - 529);

    const auto size = static_cast<uint32_t>(source.tagged.size());
    CheckRange(source, {"no byte count", WithField(source, kByteCount, 0, 4)}, 1105, padding - 529);
    CheckRange(source, {"byte count 0.9% too large", WithField(source, kByteCount, size + size * 9 / 1000, 4)}, 1105, padding - 529);
    CheckRange(source, {"byte count 1.1% too large", WithField(source, kByteCount, size + size * 11 / 1000, 4)}, 529, 0);
    CheckRange(source, {"byte count 1.1% too small", WithField(source, kByteCount, size - size * 11 / 1000, 4)}, 529, 0);
}

void CheckFraunhoferTag(const Source& source) {
    for (const int delay : {100, 1160}) {
        Bytes frame(source.plain.begin(), source.plain.begin() + static_cast<std::ptrdiff_t>(MpegFrames(source.plain)[1]));
        std::fill(frame.begin() + 4, frame.end(), uint8_t {0});
        std::copy_n("VBRI", 4, frame.begin() + 36);
        WriteBig(frame.data() + 42, static_cast<uint32_t>(delay), 2);
        Append(&frame, source.plain.data(), source.plain.size());
        const int64_t expected = (source.frame_count + 1) * kFrame - std::max(529, delay);
        const auto track = Open({"VBRI", frame});
        Check(track->info().frame_count == expected, "VBRI with a delay of %d: %lld frames instead of %lld", delay,
              static_cast<long long>(track->info().frame_count), static_cast<long long>(expected));
        const std::vector<float> samples = Decode(track.get());
        Check(std::equal(samples.end() - 100000, samples.end(), source.decoded.end() - 100000),
              "VBRI with a delay of %d: the audio is not at the end", delay);
    }
}

// Removes, breaks or inserts bytes in the middle, and checks the length and that the end still sounds the same.
void CheckDamage(const Source& source) {
    const std::vector<size_t> frames = MpegFrames(source.plain);
    const auto at = [&](size_t frame) { return static_cast<std::ptrdiff_t>(frames[frame]); };
    const auto check = [&](const char* name, const Bytes& file, int64_t lost_frames) {
        const auto track = Open({name, file});
        const int64_t expected = (source.frame_count - lost_frames) * kFrame - 529;
        Check(track->info().frame_count == expected, "%s: %lld frames instead of %lld", name, static_cast<long long>(track->info().frame_count),
              static_cast<long long>(expected));
        const std::vector<float> samples = Decode(track.get());
        constexpr std::ptrdiff_t kEnd = 100000;
        Check(std::equal(samples.end() - kEnd, samples.end(), source.decoded.end() - kEnd), "%s: the end changes", name);
    };
    Random random(9);
    Bytes file = source.plain;
    file[frames[50]] = 0;
    check("a broken header", file, 1);
    for (size_t i = 51; i < 53; i++) {
        file[frames[i]] = 0;
    }
    check("three broken headers", file, 3);

    file = source.plain;
    for (size_t i = frames[50] + 4; i < frames[51]; i++) {
        file[i] = static_cast<uint8_t>(random.Next());
    }
    check("a frame of noise behind its header", file, 0);

    file = source.plain;
    file.erase(file.begin() + at(50) + 200, file.begin() + at(50) + 350);
    check("150 missing bytes", file, 1);

    for (const int kind : {0, 1, 2}) {
        file = source.plain;
        Bytes garbage(kind == 2 ? 20000 : 1000, kind == 0 ? 0 : 0xFF);
        for (uint8_t& byte : garbage) {
            byte = kind == 2 ? static_cast<uint8_t>(random.Next()) : byte;
        }
        file.insert(file.begin() + at(50), garbage.begin(), garbage.end());
        check(kind == 0 ? "inserted zeros" : kind == 1 ? "inserted ones" : "inserted noise", file, 0);
    }

    file = source.plain;
    const Bytes tag = Id3Tag(50000);
    file.insert(file.begin() + at(50), tag.begin(), tag.end());
    check("a tag in the middle", file, 0);

    file = tag;
    Append(&file, tag.data(), tag.size());
    Append(&file, source.plain.data(), source.plain.size());
    check("two tags in front", file, 0);

    file = Bytes(3000);
    Append(&file, source.plain.data(), source.plain.size());
    check("zeros in front", file, 0);

    file = source.plain;
    AppendText(&file, "TAG");
    file.resize(file.size() + 125);
    check("an ID3v1 tag", file, 0);
}

void CheckCuts(const Source& source) {
    const std::vector<size_t> frames = MpegFrames(source.plain);
    const auto frames_of = [](const Bytes& file) { return Open({"cut", file})->info().frame_count; };
    Bytes file = source.plain;
    file.resize(frames.back() + 100);
    Check(frames_of(file) == source.frame_count * kFrame - 529, "an incomplete last frame does not count");
    file.resize(frames[60]);
    Check(frames_of(file) == 60 * kFrame - 529, "a cut file does not play up to the cut");

    // More than one percent of the bytes is missing, so the delays in the tag do not count.
    file = source.tagged;
    file.resize(MpegFrames(source.tagged)[61]);
    Check(frames_of(file) == 60 * kFrame - 529, "a cut file with a tag has %lld frames", static_cast<long long>(frames_of(file)));

    const Bytes other = WithoutInfoFrame(EncodeWith(MakeSignal(48000, 2, 1), "mp3", "libmp3lame", 128000));
    file = source.plain;
    Append(&file, other.data(), other.size());
    Check(frames_of(file) == source.frame_count * kFrame - 529, "frames of another sample rate play");

    file.assign(source.plain.begin(), source.plain.begin() + static_cast<std::ptrdiff_t>(frames[1]));
    Check(frames_of(file) == kFrame - 529, "a single frame does not play");
}

void CheckOtherLayers() {
    const auto layer2 = Open({"layer II", MakeLayer2(100)});
    Check(layer2->info().frame_count == 100 * kFrame && std::strcmp(layer2->info().codec, "mp2") == 0, "layer II has %lld frames",
          static_cast<long long>(layer2->info().frame_count));

    const Pcm signal = MakeSignal(24000, 2, 5);
    const Bytes tagged = EncodeWith(signal, "mp3", "libmp3lame", 64000);
    const auto complete = Open({"24 kHz", tagged});
    Check(complete->info().frame_count == signal.frames(), "24 kHz: %lld frames", static_cast<long long>(complete->info().frame_count));
    const Bytes plain = WithoutInfoFrame(tagged);
    const auto expected = static_cast<int64_t>(MpegFrames(plain).size()) * 576 - 529;
    Check(Open({"24 kHz, no tag", plain})->info().frame_count == expected, "24 kHz without a tag has a wrong length");

    WavSpec spec;
    spec.tag = 0x55;
    spec.block_size = 1;
    const auto wave = Open({"mp3 in wav", WavFile(spec, tagged)});
    Check(wave->info().frame_count == signal.frames() && std::strcmp(wave->info().container, "wav") == 0, "mp3 in wav has %lld frames",
          static_cast<long long>(wave->info().frame_count));
}

// The sounds of the game, with the lengths that BASS reports.
void CheckSounds() {
    const struct {
        const char* name;
        int64_t frames;
    } kSounds[] = {{"bgm_dan.mp3", 1303535}, {"bgm_explosion.mp3", 145775}, {"bgm_result.mp3", 2586863}, {"bgm_select.mp3", 1204463},
                   {"bgm_title.mp3", 714863}};
    for (const auto& sound : kSounds) {
        const auto track = Open({sound.name, LoadFile(SoundPath(sound.name))});
        Check(track && track->info().frame_count == sound.frames, "%s has another length than in BASS", sound.name);
    }
}

} // namespace

int main() {
    const Source source = MakeSource();
    CheckTags(source);
    CheckFraunhoferTag(source);
    CheckDamage(source);
    CheckCuts(source);
    CheckOtherLayers();
    CheckSounds();
    return Finish();
}
