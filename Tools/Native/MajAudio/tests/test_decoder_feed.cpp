// Decoding while the file arrives: the output is that of the complete file, nothing waits for more data than it needs, and every way
// to end a download wakes the reader.
#include <atomic>
#include <chrono>
#include <thread>

#include "test_decoder_support.h"

using namespace fixtures;
using namespace support;
using maj_audio::Decoder;
using maj_audio::Feed;

namespace {

using Clock = std::chrono::steady_clock;

// Ends the program when something blocks forever, because nothing else could.
class Watchdog {
public:
    explicit Watchdog(const std::string& name) : thread_([this, name] {
        const auto end = Clock::now() + std::chrono::seconds(60);
        while (!done_) {
            if (Clock::now() > end) {
                std::printf("FAILED: %s blocks\n", name.c_str());
                std::fflush(stdout);
                std::_Exit(1);
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        }
    }) {}
    ~Watchdog() {
        done_ = true;
        thread_.join();
    }

private:
    std::atomic<bool> done_ {false};
    std::thread thread_;
};

// Writes all bytes in pieces and waits while the feed is full. Stops when nobody reads any more.
void WriteAll(Feed* feed, const Bytes& bytes, size_t piece) {
    size_t written = 0;
    while (written < bytes.size()) {
        const auto size = static_cast<int32_t>(std::min(piece, bytes.size() - written));
        const int32_t count = feed->Write(bytes.data() + written, size);
        if (count < 0) {
            return;
        }
        written += static_cast<size_t>(count);
        if (count == 0) {
            std::this_thread::sleep_for(std::chrono::microseconds(50));
        }
    }
}

std::vector<NamedFile> MakeFiles() {
    const Pcm stereo = MakeSignal(44100, 2, 6);
    const Bytes tagged = EncodeWith(stereo, "mp3", "libmp3lame", 128000);
    Bytes with_cover = Id3Tag(300000);
    Append(&with_cover, tagged.data(), tagged.size());
    return {
        {"mp3", tagged},
        {"mp3 without a tag", WithoutInfoFrame(tagged)},
        {"mp3 with a cover", with_cover},
        {"vorbis", LoadFile(SoundPath("calibrate.ogg"))},
        {"flac", MakeFlac(stereo)},
        {"wav", MakeWav(stereo, SampleFormat::kInteger16)},
        {"wav float", MakeWav(stereo, SampleFormat::kFloat32)},
        {"aiff", MakeAiff(stereo)},
    };
}

// The codecs of these files restart in a track but not in a feed, so only the length can be compared.
std::vector<NamedFile> MakeInexactFiles() {
    const Bytes mp4 = WithITunesDelays(EncodeWith(MakeSignal(44100, 2, 6), "mp4", "aac", 128000), 1024, 515);
    return {
        {"opus", EncodeWith(MakeSignal(48000, 2, 6), "ogg", "libopus", 96000)},
        {"aac", EncodeWith(MakeSignal(44100, 2, 6), "adts", "aac", 128000)},
        {"mp4", WithIndexFirst(mp4)},
    };
}

void CheckOutput(const NamedFile& file, bool is_exact) {
    const Watchdog watchdog(file.name);
    const auto track = Open(file);
    const std::vector<float> expected = Decode(track.get(), 48000, 2);
    for (const bool knows_length : {false, true}) {
        for (const int capacity : {1500, 1 << 20}) {
            const auto feed = Feed::Create(knows_length ? static_cast<int64_t>(file.bytes.size()) : 0, capacity);
            std::thread writer([&] {
                WriteAll(feed.get(), file.bytes, 1111);
                feed->End(false);
            });
            MajAudioTrackInfo info;
            std::unique_ptr<Decoder> decoder;
            const MajAudioResult result = Feed::CreateDecoder(feed, 48000, 2, &info, &decoder);
            if (Check(result == MAJ_AUDIO_OK, "%s: the feed returned %d", file.name.c_str(), static_cast<int>(result))) {
                const std::vector<float> samples = ReadAll(decoder.get(), 2);
                Check(is_exact ? samples == expected : samples.size() == expected.size(), "%s: the feed plays something else",
                      file.name.c_str());
                Check(info.sample_rate == track->info().sample_rate && info.channels == track->info().channels, "%s: wrong format",
                      file.name.c_str());
                Check(info.frame_count == 0 || std::llabs(info.frame_count - track->info().frame_count) < 2000,
                      "%s: the feed promises %lld frames, not %lld", file.name.c_str(), static_cast<long long>(info.frame_count),
                      static_cast<long long>(track->info().frame_count));
                Check(decoder->Seek(0) == MAJ_AUDIO_ERROR_NOT_SUPPORTED, "%s: a feed can seek", file.name.c_str());
                Check(decoder->Read(std::vector<float>(200).data(), 100) == 0, "%s: a feed goes on after its end", file.name.c_str());
            }
            // Without a reader the writer would wait for space forever.
            feed->Abort();
            writer.join();
        }
    }
}

// The first second or so has to be enough to learn the format, and what has arrived has to play before more comes.
void CheckEarlyStart(const NamedFile& file, size_t bytes, int32_t playable_frames) {
    const Watchdog watchdog(file.name + " early start");
    const auto feed = Feed::Create(0, 0);
    WriteAll(feed.get(), Bytes(file.bytes.begin(), file.bytes.begin() + static_cast<std::ptrdiff_t>(bytes)), bytes);
    MajAudioTrackInfo info;
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = Feed::CreateDecoder(feed, 0, 0, &info, &decoder);
    if (Check(result == MAJ_AUDIO_OK, "%s: the start returned %d", file.name.c_str(), static_cast<int>(result))) {
        std::vector<float> samples(static_cast<size_t>(playable_frames * info.channels));
        Check(decoder->Read(samples.data(), playable_frames) == playable_frames, "%s: the start does not play", file.name.c_str());
    }
}

void CheckEarlyStarts() {
    for (const NamedFile& file : MakeFiles()) {
        size_t bytes = 16000;
        if (file.name == "mp3 with a cover") {
            bytes += 300000;
        } else if (file.name == "flac") {
            // FFmpeg looks ten frames ahead to tell real frames from false ones.
            bytes = 230000;
        } else if (file.name.find("wav") == 0 || file.name == "aiff") {
            bytes = 120000;
        }
        CheckEarlyStart(file, bytes, 8000);
    }
    const std::vector<NamedFile> inexact = MakeInexactFiles();
    // The Ogg writer of FFmpeg puts a second of Opus on a page.
    CheckEarlyStart(inexact[0], 16000, 8000);
    CheckEarlyStart(inexact[1], 8000, 8000);
    CheckEarlyStart(inexact[2], 16000, 8000);
}

// Counts the bytes that arrive before the format is known. The feed holds so little that the reader has asked for all but the last few.
int64_t BytesUntilOpen(const NamedFile& file) {
    constexpr int kCapacity = 128;
    const Watchdog watchdog(file.name + " in small pieces");
    const auto feed = Feed::Create(0, kCapacity);
    std::atomic<bool> is_open {false};
    int64_t accepted = 0;
    std::thread writer([&] {
        size_t written = 0;
        while (!is_open && written < file.bytes.size()) {
            const size_t size = std::min<size_t>(kCapacity, file.bytes.size() - written);
            const int32_t count = feed->Write(file.bytes.data() + written, static_cast<int32_t>(size));
            if (count < 0) {
                break;
            }
            written += static_cast<size_t>(count);
        }
        accepted = static_cast<int64_t>(written);
        feed->End(false);
    });
    MajAudioTrackInfo info;
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = Feed::CreateDecoder(feed, 0, 0, &info, &decoder);
    is_open = true;
    writer.join();
    Check(result == MAJ_AUDIO_OK, "%s in small pieces returned %d", file.name.c_str(), static_cast<int>(result));
    return accepted;
}

// A channel starts when the format is known, so a download must not have to deliver seconds of audio for that.
void CheckBytesUntilOpen() {
    constexpr int64_t kLimit = 16384;
    const Pcm stereo = MakeSignal(44100, 2, 6);
    std::vector<NamedFile> files = MakeFiles();
    for (const NamedFile& file : MakeInexactFiles()) {
        files.push_back(file);
    }
    files.push_back({"wav, extensible", MakeWav(stereo, SampleFormat::kInteger24, true)});
    files.push_back({"wav, ima adpcm", MakeImaWav(stereo, 2048)});
    files.push_back({"wav, microsoft adpcm", MakeMicrosoftWav(stereo, 2048)});
    files.push_back({"mp2", MakeLayer2(200)});
    files.push_back({"ogg flac", MakeOggFlac(stereo)});
    files.push_back({"matroska opus", EncodeWith(MakeSignal(48000, 2, 6), "matroska", "libopus", 96000)});
    for (const NamedFile& file : files) {
        // A cover stands in front of all audio.
        const int64_t limit = kLimit + (file.name == "mp3 with a cover" ? 300000 : 0);
        const int64_t bytes = BytesUntilOpen(file);
        std::printf("%-22s opens after %lld bytes\n", file.name.c_str(), static_cast<long long>(bytes));
        Check(bytes <= limit, "%s opens only after %lld bytes", file.name.c_str(), static_cast<long long>(bytes));
    }
}

enum class Ending { kEnd, kFailure, kAbort };

// Ends the feed while the reader waits for more, first during the detection of the format, then during a read.
void CheckEnding(Ending ending) {
    const char* const names[] = {"the end", "a failure", "an abort"};
    const char* const name = names[static_cast<int>(ending)];
    const Watchdog watchdog(name);
    const Bytes file = EncodeWith(MakeSignal(44100, 2, 6), "mp3", "libmp3lame", 128000);
    for (const size_t size : {size_t {200}, size_t {20000}}) {
        const auto feed = Feed::Create(0, 0);
        WriteAll(feed.get(), Bytes(file.begin(), file.begin() + static_cast<std::ptrdiff_t>(size)), size);
        std::thread writer([&] {
            std::this_thread::sleep_for(std::chrono::milliseconds(50));
            if (ending == Ending::kAbort) {
                feed->Abort();
            } else {
                feed->End(ending == Ending::kFailure);
            }
        });
        MajAudioTrackInfo info;
        std::unique_ptr<Decoder> decoder;
        const MajAudioResult result = Feed::CreateDecoder(feed, 0, 0, &info, &decoder);
        if (size == 200) {
            const MajAudioResult expected = ending == Ending::kAbort ? MAJ_AUDIO_ERROR_UNAVAILABLE : MAJ_AUDIO_ERROR_FORMAT;
            Check(result == expected, "%s during the detection returned %d", name, static_cast<int>(result));
        } else if (Check(result == MAJ_AUDIO_OK, "%s: the detection returned %d", name, static_cast<int>(result))) {
            std::vector<float> samples(400000);
            const int32_t frames = decoder->Read(samples.data(), 200000);
            Check(frames > 40000 && frames < 60000, "%s: %d frames of 20000 bytes", name, frames);
            Check(decoder->Read(samples.data(), 1000) == 0, "%s: more after the end", name);
        }
        writer.join();
        const uint8_t byte = 0;
        Check(feed->Write(&byte, 1) == MAJ_AUDIO_ERROR_UNAVAILABLE, "%s: the feed still accepts data", name);
    }
}

void CheckQueue() {
    const auto feed = Feed::Create(0, 1000);
    const Bytes bytes(1500);
    Check(feed->Write(bytes.data(), 600) == 600, "the feed does not accept 600 bytes");
    Check(feed->Write(bytes.data(), 600) == 400, "the feed does not fill up");
    Check(feed->Write(bytes.data(), 600) == 0, "a full feed accepts data");
}

void CheckRejection(const NamedFile& file, MajAudioResult expected, int64_t maximum_bytes) {
    const Watchdog watchdog(file.name);
    const auto feed = Feed::Create(0, 4096);
    std::atomic<int64_t> accepted {0};
    std::thread writer([&] {
        size_t written = 0;
        while (written < file.bytes.size()) {
            const int32_t count = feed->Write(file.bytes.data() + written, static_cast<int32_t>(std::min<size_t>(1000, file.bytes.size() - written)));
            if (count < 0) {
                return;
            }
            written += static_cast<size_t>(count);
            accepted += count;
        }
        feed->End(false);
    });
    MajAudioTrackInfo info;
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = Feed::CreateDecoder(feed, 0, 0, &info, &decoder);
    writer.join();
    Check(result == expected, "%s returned %d instead of %d", file.name.c_str(), static_cast<int>(result), static_cast<int>(expected));
    Check(accepted <= maximum_bytes, "%s: read %lld bytes", file.name.c_str(), static_cast<long long>(accepted.load()));
}

void CheckRejections() {
    Bytes noise(2000000);
    Random random(5);
    for (uint8_t& byte : noise) {
        byte = static_cast<uint8_t>(random.Next());
    }
    CheckRejection({"noise", noise}, MAJ_AUDIO_ERROR_FORMAT, 100000);
    CheckRejection({"nothing", {}}, MAJ_AUDIO_ERROR_FORMAT, 0);
    const Bytes mp4 = EncodeWith(MakeSignal(44100, 2, 6), "mp4", "aac", 128000);
    CheckRejection({"mp4 with its index at the end", mp4}, MAJ_AUDIO_ERROR_NOT_SUPPORTED, 20000);
}

} // namespace

int main() {
    CheckQueue();
    for (const NamedFile& file : MakeFiles()) {
        CheckOutput(file, true);
    }
    for (const NamedFile& file : MakeInexactFiles()) {
        CheckOutput(file, false);
    }
    CheckEarlyStarts();
    CheckBytesUntilOpen();
    for (const Ending ending : {Ending::kEnd, Ending::kFailure, Ending::kAbort}) {
        CheckEnding(ending);
    }
    CheckRejections();
    return Finish();
}
