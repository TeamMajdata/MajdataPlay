// Measures how long it takes to open, decode and seek in a song of three minutes. The limits only catch gross mistakes, such as a seek
// that decodes from the start.
#include <chrono>

#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;

namespace {

constexpr double kSeconds = 180;

using Clock = std::chrono::steady_clock;

double MillisecondsSince(Clock::time_point start) { return std::chrono::duration<double, std::milli>(Clock::now() - start).count(); }

// The sample of the game, as often as needed. Players treat joined Ogg files as one.
Bytes MakeVorbis() {
    Bytes joined;
    for (int i = 0; i < static_cast<int>(kSeconds / 8); i++) {
        std::vector<OggPage> pages = SplitOgg(LoadFile(SoundPath("calibrate.ogg")));
        for (OggPage& page : pages) {
            WriteBig(page.bytes.data() + 14, static_cast<uint32_t>(1000 + i), 4);
        }
        const Bytes file = JoinOgg(std::move(pages));
        Append(&joined, file.data(), file.size());
    }
    return joined;
}

void Measure(const NamedFile& file) {
    if (file.bytes.empty()) {
        return;
    }
    auto start = Clock::now();
    const auto track = Open(file);
    const double open_time = MillisecondsSince(start);
    if (!track) {
        return;
    }
    const auto decoder = MakeDecoder(track.get(), 48000, 2);
    std::vector<float> block(8192);
    start = Clock::now();
    while (decoder->Read(block.data(), 4096) > 0) {
    }
    const double decode_time = MillisecondsSince(start);

    constexpr int kSeeks = 200;
    Random random(3);
    double total = 0;
    double longest = 0;
    for (int i = 0; i < kSeeks; i++) {
        start = Clock::now();
        decoder->Seek(random.Below(static_cast<uint32_t>(track->FrameCountAt(48000))));
        decoder->Read(block.data(), 512);
        const double duration = MillisecondsSince(start);
        total += duration;
        longest = std::max(longest, duration);
    }
    const double speed = track->info().duration_seconds * 1000 / decode_time;
    std::printf("%-18s open %6.1f ms   decode %5.0f times real time   seek %5.2f ms, at most %5.2f ms\n", file.name.c_str(), open_time, speed,
                total / kSeeks, longest);
    Check(speed > 10, "%s decodes only %.0f times as fast as it plays", file.name.c_str(), speed);
    Check(total / kSeeks < 100, "%s needs %.1f ms for a seek", file.name.c_str(), total / kSeeks);
}

} // namespace

int main() {
    const Pcm stereo = MakeSignal(44100, 2, kSeconds);
    const Pcm studio = MakeSignal(48000, 2, kSeconds);
    std::printf("Three minutes in stereo, decoded to 48000 Hz:\n");
    Measure({"MP3 192 kbit/s", EncodeWith(stereo, "mp3", "libmp3lame", 192000)});
    Measure({"MP3 VBR, 48 kHz", EncodeWith(studio, "mp3", "libmp3lame", 0, 2)});
    Measure({"Vorbis", MakeVorbis()});
    Measure({"Opus 128 kbit/s", EncodeWith(studio, "ogg", "libopus", 128000)});
    Measure({"AAC 128 kbit/s", EncodeWith(stereo, "adts", "aac", 128000)});
    Measure({"HE-AAC 64 kbit/s", Convert(stereo, "-f adts -d aach -b 64000")});
    Measure({"FLAC", MakeFlac(stereo)});
    Measure({"ALAC", Convert(stereo, "-f m4af -d alac")});
    Measure({"WAVE", MakeWav(stereo, SampleFormat::kInteger16)});
    return Finish();
}
