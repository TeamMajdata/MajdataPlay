// Plays generated files and downloads through the engine together with the real decoder.
#include "test_core_support.h"
#include "test_decoder_fixtures.h"

using namespace test;
using fixtures::Bytes;
using fixtures::Pcm;

namespace {

Bytes MakeMp3(const Pcm& pcm) {
    const Bytes file = fixtures::Encode(pcm, { "mp3", "libmp3lame", 192000 });
    CHECK(!file.empty());
    return file;
}

MajAudioTrack* OpenTrack(const Bytes& file) {
    MajAudioTrack* track = nullptr;
    CHECK_OK(MajAudio_TrackOpen(file.data(), static_cast<int64_t>(file.size()), &track));
    return track;
}

// Decodes a whole file outside the mixer, as the reference for what a channel must play.
Audio DecodeAll(const Bytes& file) {
    MajAudioTrack* const track = OpenTrack(file);
    MajAudioDecoder* decoder = nullptr;
    CHECK_OK(MajAudio_DecoderCreate(track, kRate, 2, &decoder));
    // The decoder keeps the track alive.
    MajAudio_TrackRelease(track);
    Audio audio;
    Audio part(2 * 1000);
    int32_t count = 0;
    while ((count = MajAudio_DecoderRead(decoder, part.data(), 1000)) > 0) {
        audio.insert(audio.end(), part.begin(), part.begin() + 2 * count);
    }
    CHECK_EQUAL(count, 0);
    MajAudio_DecoderDestroy(decoder);
    // The engine clamps its output.
    std::transform(audio.begin(), audio.end(), audio.begin(), [](float sample) { return std::clamp(sample, -1.0f, 1.0f); });
    return audio;
}

MajAudioChannel* CreateChannel(const TestEngine& engine, const Bytes& file, int32_t mode, double pre_roll = 0) {
    MajAudioTrack* const track = OpenTrack(file);
    MajAudioChannelConfig config {};
    config.struct_size = sizeof(config);
    config.mode = mode;
    config.pre_roll_seconds = pre_roll;
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_ChannelCreate(engine.handle, track, &config, &channel));
    MajAudio_TrackRelease(track);
    return channel;
}

Audio Part(const Audio& audio, int64_t from, int64_t frames) {
    Audio part(static_cast<size_t>(2 * frames));
    const auto size = static_cast<int64_t>(audio.size());
    for (int64_t i = 0; i < 2 * frames && 2 * from + i < size; ++i) {
        part[static_cast<size_t>(i)] = audio[static_cast<size_t>(2 * from + i)];
    }
    return part;
}

void TestWav() {
    for (const int channels : { 1, 2 }) {
        const Pcm pcm = fixtures::MakeSignal(kRate, channels, 0.7);
        const Bytes file = fixtures::MakeWav(pcm, fixtures::SampleFormat::kFloat32);
        Audio expected;
        for (int64_t frame = 0; frame < pcm.frames(); ++frame) {
            // Mono plays on both sides at full volume.
            expected.push_back(pcm.samples[static_cast<size_t>(frame * channels)]);
            expected.push_back(pcm.samples[static_cast<size_t>(frame * channels + channels - 1)]);
        }
        for (const int32_t mode : { MAJ_AUDIO_CHANNEL_MEMORY, MAJ_AUDIO_CHANNEL_STREAM }) {
            TestEngine engine;
            MajAudioChannel* const channel = CreateChannel(engine, file, mode);
            CHECK_OK(MajAudio_ChannelPlay(channel, 0));
            CHECK_AUDIO(engine.Render(pcm.frames() + 1000), Part(expected, 0, pcm.frames() + 1000));
            MajAudio_ChannelDestroy(channel);
        }
    }
}

void TestMp3(int rate) {
    const Pcm pcm = fixtures::MakeSignal(rate, 2, 3);
    const Bytes file = MakeMp3(pcm);
    const Audio reference = DecodeAll(file);
    const auto frames = static_cast<int64_t>(reference.size() / 2);
    CHECK_NEAR(static_cast<double>(frames), static_cast<double>(pcm.frames()) * kRate / rate, 1);
    for (const int32_t mode : { MAJ_AUDIO_CHANNEL_MEMORY, MAJ_AUDIO_CHANNEL_STREAM }) {
        TestEngine engine;
        MajAudioChannel* const channel = CreateChannel(engine, file, mode, 0.01);
        double seconds = 0;
        CHECK_OK(MajAudio_ChannelGetLength(channel, &seconds));
        CHECK_NEAR(seconds * kRate, static_cast<double>(480 + frames), 1e-6);

        // From the start, with the pre-roll in front.
        CHECK_OK(MajAudio_ChannelPlay(channel, 0));
        CHECK_AUDIO(engine.Render(480), Audio(2 * 480));
        CHECK_AUDIO(engine.Render(20000), Part(reference, 0, 20000));
        CHECK_OK(MajAudio_ChannelPause(channel));
        engine.Render(480);

        // From any position.
        for (const int64_t from : { int64_t { 77777 }, int64_t { 1 }, int64_t { 50000 }, frames - 100 }) {
            CHECK_OK(MajAudio_ChannelSetPosition(channel, static_cast<double>(480 + from) / kRate));
            CHECK_OK(MajAudio_ChannelPlay(channel, 0));
            CHECK_AUDIO(engine.Render(4800), Part(reference, from, 4800));
            CHECK_OK(MajAudio_ChannelPause(channel));
            engine.Render(480);
        }

        // The loop goes from the last frame to the first one.
        CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
        CHECK_OK(MajAudio_ChannelSetPosition(channel, static_cast<double>(480 + frames - 5000) / kRate));
        CHECK_OK(MajAudio_ChannelPlay(channel, 0));
        CHECK_AUDIO(engine.Render(5000, 1000), Part(reference, frames - 5000, 5000));
        CHECK_AUDIO(engine.Render(20000), Part(reference, 0, 20000));
        MajAudio_ChannelDestroy(channel);
    }
}

Audio WithoutSilence(const Audio& audio) {
    Audio result;
    for (size_t i = 0; i < audio.size(); i += 2) {
        if (audio[i] != 0 || audio[i + 1] != 0) {
            result.push_back(audio[i]);
            result.push_back(audio[i + 1]);
        }
    }
    return result;
}

// Writes the file in uneven pieces as a download does.
void Download(MajAudioFeed* feed, const Bytes& file) {
    fixtures::Random random(5);
    size_t offset = 0;
    while (offset < file.size()) {
        const size_t wanted = std::min<size_t>(1 + random.Below(9000), file.size() - offset);
        const int32_t accepted = MajAudio_FeedWrite(feed, file.data() + offset, static_cast<int32_t>(wanted));
        CHECK(accepted >= 0 && accepted <= static_cast<int32_t>(wanted));
        offset += static_cast<size_t>(accepted);
        std::this_thread::sleep_for(std::chrono::microseconds(accepted == 0 ? 500 : 100));
    }
    CHECK_OK(MajAudio_FeedEnd(feed, 0));
    MajAudio_FeedRelease(feed);
}

void TestDownload(const Bytes& file) {
    const Audio reference = DecodeAll(file);
    TestEngine engine;
    MajAudioFeed* feed = nullptr;
    CHECK_OK(MajAudio_FeedCreate(static_cast<int64_t>(file.size()), 20000, &feed));
    std::thread writer(Download, feed, std::cref(file));
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_ChannelCreateFromFeed(engine.handle, feed, &channel));

    CHECK_EQUAL(MajAudio_ChannelSetPosition(channel, 1), MAJ_AUDIO_ERROR_NOT_SUPPORTED);
    CHECK_EQUAL(MajAudio_ChannelSetLoop(channel, 1), MAJ_AUDIO_ERROR_NOT_SUPPORTED);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    Audio played;
    WaitUntil([&] {
        const Audio audio = engine.Render(kCallback);
        played.insert(played.end(), audio.begin(), audio.end());
        return MajAudio_ChannelIsPlaying(channel) == 0;
    });
    writer.join();
    // A slow download leaves gaps, but no frame is lost or repeated.
    CHECK_AUDIO(WithoutSilence(played), WithoutSilence(reference));
    MajAudio_ChannelDestroy(channel);
}

void TestFailedDownloads() {
    TestEngine engine;
    MajAudioFeed* feed = nullptr;
    MajAudioChannel* channel = nullptr;

    // A file of no known format.
    const Bytes garbage(50000, 0x55);
    CHECK_OK(MajAudio_FeedCreate(0, 0, &feed));
    CHECK_EQUAL(MajAudio_FeedWrite(feed, garbage.data(), 50000), 50000);
    CHECK_OK(MajAudio_FeedEnd(feed, 0));
    CHECK(MajAudio_ChannelCreateFromFeed(engine.handle, feed, &channel) < 0);
    CHECK(!channel);
    MajAudio_FeedRelease(feed);

    // A download that fails before the format is known. The end wakes the thread that waits for it.
    CHECK_OK(MajAudio_FeedCreate(0, 0, &feed));
    std::atomic<int32_t> result { 1 };
    std::thread creator([&] { result = MajAudio_ChannelCreateFromFeed(engine.handle, feed, &channel); });
    SleepMs(20);
    CHECK_EQUAL(result.load(), 1);
    CHECK_OK(MajAudio_FeedEnd(feed, 1));
    creator.join();
    CHECK(result.load() < 0);
    CHECK(!channel);
    MajAudio_FeedRelease(feed);
}

// The worker waits for bytes that never arrive while the channel or the engine is destroyed.
void TestDestroyDuringDownload(bool engine_first) {
    const Bytes file = MakeMp3(fixtures::MakeSignal(kRate, 2, 2));
    TestEngine engine;
    MajAudioFeed* feed = nullptr;
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_FeedCreate(static_cast<int64_t>(file.size()), 0, &feed));
    const auto half = static_cast<int32_t>(file.size() / 2);
    CHECK_EQUAL(MajAudio_FeedWrite(feed, file.data(), half), half);
    CHECK_OK(MajAudio_ChannelCreateFromFeed(engine.handle, feed, &channel));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    WaitUntil([&] {
        engine.Render(kCallback);
        return engine.Status().starvations > 0;
    });
    const int64_t begin = maj_audio::MonotonicNow();
    if (engine_first) {
        engine.Destroy();
    }
    MajAudio_ChannelDestroy(channel);
    CHECK(maj_audio::MonotonicNow() - begin < 1000000000);
    // The writer learns that nobody wants the rest.
    WaitUntil([&] { return MajAudio_FeedWrite(feed, file.data(), 100) == MAJ_AUDIO_ERROR_UNAVAILABLE; });
    MajAudio_FeedRelease(feed);
}

void TestInvalidFile() {
    MajAudioTrack* track = nullptr;
    const Bytes garbage(5000, 0x55);
    CHECK(MajAudio_TrackOpen(garbage.data(), 5000, &track) < 0);
    CHECK(!track);
    CHECK_EQUAL(MajAudio_TrackOpen(nullptr, 100, &track), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK_EQUAL(MajAudio_TrackOpen(garbage.data(), 0, &track), MAJ_AUDIO_ERROR_ARGUMENT);
}

} // namespace

int main() {
    TestWav();
    TestMp3(48000);
    TestMp3(44100);
    TestDownload(fixtures::MakeWav(fixtures::MakeSignal(kRate, 2, 2), fixtures::SampleFormat::kInteger16));
    TestDownload(MakeMp3(fixtures::MakeSignal(44100, 2, 4)));
    TestFailedDownloads();
    TestDestroyDuringDownload(false);
    TestDestroyDuringDownload(true);
    TestInvalidFile();
    return 0;
}
