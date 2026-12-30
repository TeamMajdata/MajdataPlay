// Compares the decoders of this library with BASS, which plays the same files on the other platforms. Charts are timed against BASS,
// so a file has to start at the same sample here. Not part of the automatic tests, because it needs the BASS libraries of the
// repository and, for some formats, the afconvert tool of macOS.
//
// Build and run in the folder of the project, where FFMPEG is the folder with the FFmpeg libraries of the game for macOS and HEADERS
// that with their headers (build.py knows both):
//
//   clang++ -std=c++17 -O2 -Iinclude -Isrc -Itests -isystem HEADERS tests/parity_bass.cpp src/*.cpp -o /tmp/parity_bass
//   MAJ_AUDIO_FFMPEG_DIR=FFMPEG /tmp/parity_bass /tmp/parity [FILE...]
//
// The first argument is a folder for the generated files. With files it compares only those. The offset is the number of samples that
// this library starts later than BASS, the length the number of frames that it plays more, and the residual the level of the
// difference between the aligned signals. The program fails when one of the first two is not zero where it should be.
//
// Known differences:
// - AAC follows BASS on Windows, see ContainerReader::ApplyDelays. BASS on macOS decodes it with Core Audio, which starts elsewhere.
// - BASS on macOS also decodes Opus with Core Audio unless told otherwise. BASSOPUS, which this program calls directly, is what the
//   game uses on Windows, Linux and Android.
#include <dlfcn.h>
#include <sys/stat.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <string>
#include <vector>

#include "decoder.h"
#include "test_decoder_fixtures.h"

using namespace fixtures;

namespace {

// The part of the BASS interface that this program needs.
constexpr uint32_t kBassSampleFloat = 0x100;
constexpr uint32_t kBassStreamPrescan = 0x20000;
constexpr uint32_t kBassStreamDecode = 0x200000;
constexpr uint32_t kBassDataFloat = 0x40000000;
constexpr uint32_t kBassPositionByte = 0;
constexpr uint32_t kBassError = 0xFFFFFFFF;

struct BassChannelInfo {
    uint32_t frequency;
    uint32_t channels;
    uint32_t flags;
    uint32_t type;
    uint32_t original_resolution;
    uint32_t plugin;
    uint32_t sample;
    const char* filename;
};

struct Bass {
    int (*Init)(int device, uint32_t frequency, uint32_t flags, void* window, const void* reserved) = nullptr;
    int (*ErrorGetCode)() = nullptr;
    uint32_t (*StreamCreateFile)(int memory, const void* file, uint64_t offset, uint64_t length, uint32_t flags) = nullptr;
    uint32_t (*OpusStreamCreateFile)(int memory, const void* file, uint64_t offset, uint64_t length, uint32_t flags) = nullptr;
    int (*StreamFree)(uint32_t handle) = nullptr;
    int (*ChannelGetInfo)(uint32_t handle, BassChannelInfo* info) = nullptr;
    uint32_t (*ChannelGetData)(uint32_t handle, void* buffer, uint32_t length) = nullptr;
    uint64_t (*ChannelGetLength)(uint32_t handle, uint32_t mode) = nullptr;
};

template <typename Function>
void Resolve(void* library, const char* name, Function* function) {
    *function = reinterpret_cast<Function>(dlsym(library, name));
    if (!*function) {
        std::printf("BASS has no function %s\n", name);
        std::exit(2);
    }
}

Bass LoadBass() {
    std::string root = SoundPath("");
    root.resize(root.find("/Assets/"));
#if defined(__APPLE__)
    const std::string folder = root + "/Assets/Plugins/Un4seen.Bass/macOS/";
    const char* const extension = ".dylib";
#else
    const char* const chosen = std::getenv("BASS_DIR");
    const std::string folder = std::string(chosen ? chosen : ".") + "/";
    const char* const extension = ".so";
#endif
    void* core = dlopen((folder + "libbass" + extension).c_str(), RTLD_NOW | RTLD_GLOBAL);
    void* opus = core ? dlopen((folder + "libbassopus" + extension).c_str(), RTLD_NOW) : nullptr;
    if (!opus) {
        std::printf("%s\n", dlerror());
        std::exit(2);
    }
    Bass bass;
    Resolve(core, "BASS_Init", &bass.Init);
    Resolve(core, "BASS_ErrorGetCode", &bass.ErrorGetCode);
    Resolve(core, "BASS_StreamCreateFile", &bass.StreamCreateFile);
    Resolve(core, "BASS_StreamFree", &bass.StreamFree);
    Resolve(core, "BASS_ChannelGetInfo", &bass.ChannelGetInfo);
    Resolve(core, "BASS_ChannelGetData", &bass.ChannelGetData);
    Resolve(core, "BASS_ChannelGetLength", &bass.ChannelGetLength);
    Resolve(opus, "BASS_OPUS_StreamCreateFile", &bass.OpusStreamCreateFile);
    bass.Init(0, 48000, 0, nullptr, nullptr);
    return bass;
}

struct Decoded {
    Pcm pcm;
    // The length that the library reports before decoding.
    int64_t length = 0;
};

bool DecodeWithBass(const Bass& bass, const Bytes& file, Decoded* decoded) {
    const uint32_t flags = kBassStreamDecode | kBassStreamPrescan | kBassSampleFloat;
    const bool is_opus = Find(file, "OpusHead") >= 0 && Find(file, "OpusHead") < 100;
    const auto create = is_opus ? bass.OpusStreamCreateFile : bass.StreamCreateFile;
    const uint32_t stream = create(1, file.data(), 0, file.size(), flags);
    BassChannelInfo info {};
    if (stream == 0 || !bass.ChannelGetInfo(stream, &info)) {
        return false;
    }
    decoded->pcm.rate = static_cast<int>(info.frequency);
    decoded->pcm.channels = static_cast<int>(info.channels);
    decoded->length = static_cast<int64_t>(bass.ChannelGetLength(stream, kBassPositionByte) / (4 * info.channels));
    std::vector<float> block(16384);
    for (;;) {
        const uint32_t size = bass.ChannelGetData(stream, block.data(), static_cast<uint32_t>(block.size() * 4) | kBassDataFloat);
        if (size == kBassError || size == 0) {
            break;
        }
        decoded->pcm.samples.insert(decoded->pcm.samples.end(), block.begin(), block.begin() + size / 4);
    }
    bass.StreamFree(stream);
    return decoded->pcm.frames() > 0;
}

bool DecodeHere(const Bytes& file, Decoded* decoded) {
    std::shared_ptr<maj_audio::Track> track;
    std::unique_ptr<maj_audio::Decoder> decoder;
    if (maj_audio::Track::Open(file.data(), file.size(), &track) != MAJ_AUDIO_OK || track->CreateDecoder(0, 0, &decoder) != MAJ_AUDIO_OK) {
        return false;
    }
    decoded->pcm.rate = track->info().sample_rate;
    decoded->pcm.channels = track->info().channels;
    decoded->length = track->info().frame_count;
    decoded->pcm.samples.resize(static_cast<size_t>(decoded->length * decoded->pcm.channels));
    return decoder->Read(decoded->pcm.samples.data(), static_cast<int32_t>(decoded->length)) == decoded->length;
}

std::vector<float> MixToMono(const Pcm& pcm) {
    std::vector<float> mono(static_cast<size_t>(pcm.frames()));
    for (size_t frame = 0; frame < mono.size(); frame++) {
        for (size_t channel = 0; channel < static_cast<size_t>(pcm.channels); channel++) {
            mono[frame] += pcm.samples[frame * static_cast<size_t>(pcm.channels) + channel] / static_cast<float>(pcm.channels);
        }
    }
    return mono;
}

struct Alignment {
    bool found = false;
    // The place in the second signal of the first sample of the first signal.
    int64_t offset = 0;
    double residual = 0;
};

Alignment Align(const std::vector<float>& first, const std::vector<float>& second) {
    constexpr int64_t kSearch = 6000;
    constexpr int64_t kWindow = 16384;
    const auto first_size = static_cast<int64_t>(first.size());
    const auto second_size = static_cast<int64_t>(second.size());
    // The loudest part shows the offset best.
    int64_t start = 0;
    double loudest = -1;
    for (int64_t i = 0; i + kWindow <= first_size; i += kWindow / 2) {
        double energy = 0;
        for (int64_t j = i; j < i + kWindow; j++) {
            energy += static_cast<double>(first[static_cast<size_t>(j)]) * first[static_cast<size_t>(j)];
        }
        if (energy > loudest) {
            loudest = energy;
            start = i;
        }
    }
    const int64_t window = std::min(kWindow, first_size - start);
    Alignment alignment;
    double best = 0;
    for (int64_t offset = -kSearch; offset <= kSearch; offset++) {
        double product = 0;
        double energies[2] = {1e-20, 1e-20};
        for (int64_t i = start; i < start + window; i++) {
            if (i + offset >= 0 && i + offset < second_size) {
                const double a = first[static_cast<size_t>(i)];
                const double b = second[static_cast<size_t>(i + offset)];
                product += a * b;
                energies[0] += a * a;
                energies[1] += b * b;
            }
        }
        const double correlation = product / std::sqrt(energies[0] * energies[1]);
        if (correlation > best) {
            best = correlation;
            alignment.offset = offset;
        }
    }
    alignment.found = best > 0.5;
    double sum = 0;
    int64_t count = 0;
    for (int64_t i = std::max<int64_t>(0, -alignment.offset); i < first_size && i + alignment.offset < second_size; i++, count++) {
        const double difference = static_cast<double>(first[static_cast<size_t>(i)]) - second[static_cast<size_t>(i + alignment.offset)];
        sum += difference * difference;
    }
    alignment.residual = 10 * std::log10(sum / static_cast<double>(std::max<int64_t>(1, count)) + 1e-20);
    return alignment;
}

struct Case {
    std::string name;
    Bytes file;
    // AAC on macOS, which only documents how far Core Audio is off.
    bool must_match = true;
};

bool Compare(const Bass& bass, const Case& test) {
    Decoded here;
    Decoded there;
    const bool is_decoded = DecodeHere(test.file, &here);
    if (!DecodeWithBass(bass, test.file, &there) || !is_decoded) {
        std::printf("%-30s %s\n", test.name.c_str(), is_decoded ? "BASS does not play it" : "FAILED: this library does not play it");
        return is_decoded;
    }
    const Alignment alignment = Align(MixToMono(here.pcm), MixToMono(there.pcm));
    const int64_t length = here.pcm.frames() - there.pcm.frames();
    const bool same_format = here.pcm.rate == there.pcm.rate && here.pcm.channels == there.pcm.channels;
    const bool matches = same_format && alignment.found && alignment.offset == 0 && length == 0;
    std::printf("%-30s %5d Hz %d ch %9lld frames  offset %+5lld  length %+5lld  residual %6.1f dB%s\n", test.name.c_str(), here.pcm.rate,
                here.pcm.channels, static_cast<long long>(here.pcm.frames()), static_cast<long long>(-alignment.offset),
                static_cast<long long>(length), alignment.residual, matches ? "" : test.must_match ? "  FAILED" : "  (expected)");
    return matches || !test.must_match;
}

Bytes EncodeWith(const Pcm& pcm, const char* muxer, const char* encoder, int64_t bit_rate, int quality = -1) {
    EncoderSpec spec;
    spec.muxer = muxer;
    spec.encoder = encoder;
    spec.bit_rate = bit_rate;
    spec.quality = quality;
    return Encode(pcm, spec);
}

Bytes Join(const Bytes& first, const Bytes& second) {
    Bytes joined = first;
    Append(&joined, second.data(), second.size());
    return joined;
}

std::vector<Case> GeneratedCases() {
    const Pcm signal = MakeSignal(44100, 2, 5.0);
    const Bytes cbr = EncodeWith(signal, "mp3", "libmp3lame", 128000);
    const Bytes vbr = EncodeWith(signal, "mp3", "libmp3lame", 0, 2);
    const std::vector<size_t> frames = MpegFrames(cbr);
    Bytes damaged = cbr;
    damaged[frames[50]] = 0;
    const Bytes layer2 = MakeLayer2(200);
    WavSpec mp3_in_wav;
    mp3_in_wav.tag = 0x55;
    mp3_in_wav.block_size = 1;
    std::vector<Case> cases = {
        {"MP3 CBR, LAME tag", cbr},
        {"MP3 VBR, LAME tag", vbr},
        {"MP3 CBR, no tag", WithoutInfoFrame(cbr)},
        {"MP3 VBR, no tag", WithoutInfoFrame(vbr)},
        {"MP3 with a 500 kB cover", Join(Id3Tag(500000), cbr)},
        {"MP3 cut at 60 percent", Bytes(cbr.begin(), cbr.begin() + static_cast<std::ptrdiff_t>(cbr.size() * 3 / 5))},
        {"MP3 with a broken header", damaged},
        {"MP3 mono", EncodeWith(MakeSignal(44100, 1, 5.0), "mp3", "libmp3lame", 96000)},
        {"MP3 24 kHz (MPEG 2)", EncodeWith(MakeSignal(24000, 2, 5.0), "mp3", "libmp3lame", 64000)},
        {"MP3 22.05 kHz mono (MPEG 2)", EncodeWith(MakeSignal(22050, 1, 5.0), "mp3", "libmp3lame", 48000)},
        {"MP3 11.025 kHz (MPEG 2.5)", EncodeWith(MakeSignal(11025, 2, 5.0), "mp3", "libmp3lame", 32000)},
        {"MP3 in WAVE", WavFile(mp3_in_wav, WithoutInfoFrame(cbr))},
        {"MP2", layer2},
        {"Opus", EncodeWith(MakeSignal(48000, 2, 5.0), "ogg", "libopus", 96000)},
        {"Opus mono", EncodeWith(MakeSignal(48000, 1, 5.0), "ogg", "libopus", 48000)},
        {"WAVE 8 bit", MakeWav(signal, SampleFormat::kUnsigned8)},
        {"WAVE 16 bit", MakeWav(signal, SampleFormat::kInteger16)},
        {"WAVE 24 bit extensible", MakeWav(signal, SampleFormat::kInteger24, true)},
        {"WAVE 32 bit", MakeWav(signal, SampleFormat::kInteger32)},
        {"WAVE float", MakeWav(signal, SampleFormat::kFloat32)},
        {"WAVE double", MakeWav(signal, SampleFormat::kFloat64)},
        {"WAVE 5.1", MakeWav(MakeSignal(48000, 6, 5.0), SampleFormat::kInteger16, true)},
        {"WAVE IMA ADPCM", MakeImaWav(signal, 2048)},
    };
    for (const char* sound : {"bgm_dan.mp3", "bgm_explosion.mp3", "bgm_result.mp3", "bgm_select.mp3", "bgm_title.mp3", "calibrate.ogg"}) {
        cases.push_back({sound, LoadFile(SoundPath(sound))});
    }
    return cases;
}

#if defined(__APPLE__)
void AddConvertedCases(const std::string& folder, std::vector<Case>* cases) {
    static const struct {
        const char* name;
        const char* extension;
        const char* arguments;
        bool must_match;
    } kConversions[] = {
        {"FLAC", "flac", "-f flac -d flac", true},
        {"ALAC in MP4", "alac.m4a", "-f m4af -d alac", true},
        {"AIFF", "aiff", "-f AIFF -d BEI16", true},
        {"AIFF-C float", "aifc", "-f AIFC -d BEF32", true},
        {"AAC ADTS", "aac", "-f adts -d 'aac ' -b 128000", false},
        {"AAC ADTS HE", "he.aac", "-f adts -d aach -b 64000", false},
        {"AAC MP4", "m4a", "-f m4af -d 'aac ' -b 128000", false},
        {"AAC MP4 HE", "he.m4a", "-f m4af -d aach -b 64000", false},
    };
    const std::string source = folder + "/source.wav";
    SaveFile(source, MakeWav(MakeSignal(44100, 2, 5.0), SampleFormat::kInteger16));
    for (const auto& conversion : kConversions) {
        const std::string target = folder + "/converted." + conversion.extension;
        const std::string command = std::string("afconvert ") + conversion.arguments + " '" + source + "' '" + target + "'";
        if (std::system(command.c_str()) == 0) {
            cases->push_back({conversion.name, LoadFile(target), conversion.must_match});
        }
    }
}
#endif

} // namespace

int main(int argc, char** argv) {
    if (argc < 2) {
        std::printf("Usage: parity_bass FOLDER [FILE...]\n");
        return 2;
    }
    const Bass bass = LoadBass();
    std::vector<Case> cases;
    for (int i = 2; i < argc; i++) {
        cases.push_back({std::string(argv[i]).substr(std::string(argv[i]).find_last_of('/') + 1), LoadFile(argv[i])});
    }
    if (cases.empty()) {
        cases = GeneratedCases();
#if defined(__APPLE__)
        mkdir(argv[1], 0755);
        AddConvertedCases(argv[1], &cases);
#endif
    }
    int failures = 0;
    for (const Case& test : cases) {
        failures += Compare(bass, test) ? 0 : 1;
    }
    std::printf("%d of %d files differ\n", failures, static_cast<int>(cases.size()));
    return failures == 0 ? 0 : 1;
}
