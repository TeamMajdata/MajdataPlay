// Streams under difficult conditions: slow decoders, changes of speed, damaged files and downloads.
#include <condition_variable>
#include <mutex>

#include "channel_producer.h"
#include "channel_stream.h"
#include "test_core_support.h"

namespace test {

struct StreamMutex {
    using Owner = maj_audio::StreamChannel;
    using Type = std::mutex;
    friend Type& Get(StreamMutex, Owner&);
};
template struct PrivateMember<StreamMutex, &maj_audio::StreamChannel::mutex_>;

} // namespace test

using namespace test;

namespace {

constexpr double kCountScale = 16777216.0;

// Waits until a stream has decoded something. Only for engines without callbacks at that moment.
void WaitUntilReady(MajAudioChannel* channel) {
    WaitUntil([channel] { return channel->channel->Ready(); });
}

void TestStarvation() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 1, 96000 };
    options.gate = std::make_shared<std::atomic<bool>>(false);
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    // Starts the worker without applying the start yet.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    WaitUntilReady(channel);
    options.gate->store(true);
    // Whatever was decoded plays without a flaw, then there is silence, and nothing is skipped afterwards.
    std::vector<float> heard;
    int silent_callbacks = 0;
    for (int i = 0; heard.size() < 2 * 60000 && i < 20000; ++i) {
        const Audio audio = engine.Render(kCallback);
        for (size_t sample = 0; sample < audio.size(); sample += 2) {
            if (audio[sample] != 0) {
                heard.push_back(audio[sample]);
                heard.push_back(audio[sample + 1]);
            }
        }
        if (audio.back() == 0 && !heard.empty()) {
            ++silent_callbacks;
            if (silent_callbacks == 3) {
                CHECK_EQUAL(engine.Status().starvations, 1);
                CHECK_NEAR(Position(channel), static_cast<double>(heard.size() / 2), 1e-6);
                CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
                options.gate->store(false);
            }
            SleepMs(1);
        }
    }
    CHECK(silent_callbacks >= 3);
    Audio expected(heard.size());
    AddTrack(&expected, 0, 1, 0, static_cast<int64_t>(heard.size() / 2));
    CHECK_AUDIO(heard, expected);
    MajAudio_ChannelDestroy(channel);
}

// The trigger of repairs in the game, so it must rise once for each interruption and never for the wait before a start.
void TestStarvationCount() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 1, 960000 };
    options.gate = std::make_shared<std::atomic<bool>>(true);
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    const auto play_until_silent = [&] {
        options.gate->store(false);
        WaitUntil([&] {
            SleepMs(1);
            return engine.Render(kCallback).back() != 0;
        });
        options.gate->store(true);
        while (engine.Render(kCallback).back() != 0) {
        }
        engine.Render(48000);
    };

    // The decoder gives nothing during the first start, a restart and a seek.
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(48000);
    CHECK_EQUAL(engine.Status().starvations, 0);
    CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    engine.Render(48000);
    CHECK_EQUAL(engine.Status().starvations, 0);
    play_until_silent();
    CHECK_EQUAL(engine.Status().starvations, 1);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 5));
    engine.Render(48000);
    CHECK_EQUAL(engine.Status().starvations, 1);
    play_until_silent();
    CHECK_EQUAL(engine.Status().starvations, 2);

    // A pause does not make a second starvation of the same one, and does not move the position.
    const double position = Position(channel);
    CHECK_OK(MajAudio_ChannelPause(channel));
    engine.Render(kCallback);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(48000);
    CHECK_EQUAL(engine.Status().starvations, 2);
    CHECK_NEAR(Position(channel), position, 1e-6);
    options.gate->store(false);
    MajAudio_ChannelDestroy(channel);
}

void TestStarvingWhileTheMixerIsBusy() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 1, 960000 };
    options.gate = std::make_shared<std::atomic<bool>>(false);
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    WaitUntilReady(channel);
    options.gate->store(true);
    WaitUntil([&] {
        engine.Render(kCallback);
        return engine.Status().starvations > 0;
    });
    const double position = Position(channel);
    {
        const BusyMixer busy(engine.handle);
        engine.Render(kCallback);
    }
    engine.Render(4800);
    CHECK_NEAR(Position(channel), position, 1e-6);
    CHECK_EQUAL(engine.Status().starvations, 1);
    options.gate->store(false);
    MajAudio_ChannelDestroy(channel);
}

// The audio thread drops the outdated blocks of a paused stream after the worker found the queue full, but before it sleeps.
void TestSeekWhileTheWorkerFallsAsleep() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 1, 960000 };
    options.gate = std::make_shared<std::atomic<bool>>(false);
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    auto& stream = static_cast<maj_audio::StreamChannel&>(*channel->channel);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    WaitUntilReady(channel);
    engine.Render(kCallback);
    CHECK_OK(MajAudio_ChannelPause(channel));
    engine.Render(kCallback);
    // As much as the queue holds, so the worker has nothing left to do.
    WaitUntil([&stream] { return stream.HasDecoded(1 << 30); });

    options.gate->store(true);
    const int seeks = decoder_seeks.load();
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 5));
    WaitUntil([seeks] { return decoder_seeks.load() > seeks; });
    {
        // The worker needs the mutex to go to sleep.
        const std::lock_guard<std::mutex> lock(Get(StreamMutex(), stream));
        options.gate->store(false);
        SleepMs(20);
        engine.Render(kCallback);
    }
    // The new position is decoded without another command, so that the next start is immediate.
    WaitUntilReady(channel);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    Audio expected(2 * kCallback);
    AddTrack(&expected, 0, 1, 5 * kRate, kCallback);
    CHECK_AUDIO(engine.Render(kCallback), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestSlowSeeks() {
    // Every seek is slower than a callback; the output contains only audio of the latest one.
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 2, 480000 };
    options.read_delay_us = 300;
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    for (int64_t target = 1000; target < 400000; target += 13001) {
        CHECK_OK(MajAudio_ChannelSetPosition(channel, static_cast<double>(target) / kRate));
        CHECK_OK(MajAudio_ChannelPlay(channel, 0));
        engine.Render(kTail);
        for (int i = 0;; ++i) {
            CHECK(i < 5000);
            const Audio audio = engine.Render(kCallback);
            if (audio[0] != 0) {
                Audio expected(audio.size());
                AddTrack(&expected, 0, 2, target, kCallback);
                CHECK_AUDIO(audio, expected);
                break;
            }
            CHECK_AUDIO(audio, Audio(audio.size()));
            SleepMs(1);
        }
    }
    CHECK_EQUAL(engine.Status().starvations, 0);
    MajAudio_ChannelDestroy(channel);
}

void TestSpeedOneIsExact() {
    TestEngine engine;
    MajAudioChannel* const channel = engine.Create({ 3, 48000 }, MAJ_AUDIO_CHANNEL_STREAM, 0.01, true);
    CHECK_OK(MajAudio_ChannelSetSpeed(channel, 2));
    CHECK_OK(MajAudio_ChannelSetSpeed(channel, 1));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    Audio expected(2 * 49000);
    AddTrack(&expected, 480, 3, 0, 48000);
    CHECK_AUDIO(engine.Render(49000), expected);
    MajAudio_ChannelDestroy(channel);
}

// Renders a track that contains its own frame numbers, and compares them with the reported positions.
void TestSpeed(float speed) {
    TestEngine engine(480);
    TrackOptions options { 0, 480000 };
    options.counts_frames = true;
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM, 0, true);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 1));
    CHECK_OK(MajAudio_ChannelSetSpeed(channel, speed));
    float value = 0;
    CHECK_OK(MajAudio_ChannelGetSpeed(channel, &value));
    CHECK_EQUAL(value, speed);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    double position = 48000;
    for (int i = 0; i < 200; ++i) {
        const Audio audio = engine.Render(kCallback);
        // Pieces may be displaced by the search range of the stretcher, but the error must not grow.
        CHECK_NEAR(audio[0] * kCountScale, position, 2000);
        position = 48000 + static_cast<double>((i + 1) * kCallback) * speed;
        CHECK_NEAR(Position(channel), position, 1000);
        if (i > 1) {
            CHECK_NEAR(Heard(channel), position - 480 * speed, 1000);
        }
    }
    // A pause keeps the place, and a new speed counts from there at once.
    CHECK_OK(MajAudio_ChannelPause(channel));
    engine.Render(960);
    const double paused = Position(channel);
    CHECK_OK(MajAudio_ChannelSetSpeed(channel, 1));
    CHECK_NEAR(Position(channel), paused, 0.5);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    const Audio audio = engine.Render(kCallback);
    CHECK_NEAR(audio[0] * kCountScale, std::round(paused), 1);
    CHECK_NEAR(audio[2 * kCallback - 1] * kCountScale, std::round(paused) + kCallback - 1, 1);
    CHECK_NEAR(Position(channel), paused + kCallback, 1);
    MajAudio_ChannelDestroy(channel);
}

void TestSpeedWhilePlaying() {
    TestEngine engine;
    TrackOptions options { 0, 480000 };
    options.counts_frames = true;
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM, 0, true);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    engine.Render(4800);
    const float speeds[] = { 1.5f, 0.5f, 1.0f, 2.0f, 1.0f };
    double previous = Position(channel);
    for (const float speed : speeds) {
        CHECK_OK(MajAudio_ChannelSetSpeed(channel, speed));
        engine.Render(28800);
        // After the buffered audio, the position moves at the new speed.
        previous = Position(channel);
        const Audio audio = engine.Render(9600);
        CHECK_NEAR(Position(channel) - previous, 9600 * speed, 1000);
        CHECK_NEAR(audio[0] * kCountScale, previous, 2000);
        // No part of the track is skipped or repeated where the speed changes.
        CHECK_NEAR(audio[audio.size() - 2] * kCountScale, Position(channel), 2000);
    }
    CHECK_EQUAL(engine.Status().starvations, 0);
    MajAudio_ChannelDestroy(channel);
}

void TestLengthAtSpeed(float speed, bool loop) {
    TestEngine engine;
    const int64_t frames = 40000;
    MajAudioChannel* const channel = engine.Create({ 5, frames }, MAJ_AUDIO_CHANNEL_STREAM, 0.1, true);
    CHECK_OK(MajAudio_ChannelSetSpeed(channel, speed));
    CHECK_OK(MajAudio_ChannelSetLoop(channel, loop));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    double mixed = 0;
    double previous = 0;
    int wraps = 0;
    while (MajAudio_ChannelIsPlaying(channel) == 1 && wraps < 5) {
        engine.Render(100, 100);
        mixed += 100;
        const double position = Position(channel);
        CHECK(position >= 0 && position <= 44800 + 1e-6);
        if (position < previous) {
            // The loop continues at the end of the pre-roll.
            ++wraps;
            CHECK_NEAR(position, 4800, 100 * speed + 1000);
            CHECK_NEAR(previous, 44800, 100 * speed + 1000);
            CHECK_NEAR(mixed * speed, 4800.0 + static_cast<double>(wraps * frames), 2000);
        }
        previous = position;
    }
    if (loop) {
        CHECK_EQUAL(wraps, 5);
        CHECK_OK(MajAudio_ChannelSetLoop(channel, 0));
        engine.Render(static_cast<int64_t>(2 * frames / speed));
        CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    } else {
        CHECK_NEAR(mixed * speed, 44800, 2000);
        CHECK_NEAR(Position(channel), 44800, 1000);
    }
    MajAudio_ChannelDestroy(channel);
}

void TestSpeedArguments() {
    TestEngine engine;
    MajAudioChannel* const fixed = engine.Create({ 1, 1000 }, MAJ_AUDIO_CHANNEL_STREAM);
    CHECK_OK(MajAudio_ChannelSetSpeed(fixed, 1));
    CHECK_EQUAL(MajAudio_ChannelSetSpeed(fixed, 2), MAJ_AUDIO_ERROR_NOT_SUPPORTED);
    MajAudioChannel* const variable = engine.Create({ 1, 1000 }, MAJ_AUDIO_CHANNEL_STREAM, 0, true);
    CHECK_EQUAL(MajAudio_ChannelSetSpeed(variable, 0.2f), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK_EQUAL(MajAudio_ChannelSetSpeed(variable, 4.1f), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK_EQUAL(MajAudio_ChannelSetSpeed(variable, NAN), MAJ_AUDIO_ERROR_ARGUMENT);
    MajAudio_ChannelDestroy(fixed);
    MajAudio_ChannelDestroy(variable);
}

void TestDamagedTrack(int32_t mode) {
    TestEngine engine;
    TrackOptions options { 7, 30000 };
    options.fail_at = 9000;
    MajAudioChannel* const channel = engine.Create(options, mode);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    Audio expected(2 * 12000);
    AddTrack(&expected, 0, 7, 0, 9000);
    CHECK_AUDIO(engine.Render(12000), expected);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 0);
    char text[200];
    CHECK(MajAudio_ReadLog(nullptr, text, sizeof(text)) > 0);
    MajAudio_ChannelDestroy(channel);

    // A track that fails from the start: an error for a clip, silence for a stream, even in a loop.
    options.fail_at = 0;
    if (mode == MAJ_AUDIO_CHANNEL_STREAM) {
        MajAudioChannel* const broken = engine.Create(options, mode);
        CHECK_OK(MajAudio_ChannelSetLoop(broken, 1));
        CHECK_OK(MajAudio_ChannelPlay(broken, 0));
        CHECK_AUDIO(engine.Render(960), Audio(2 * 960));
        CHECK_EQUAL(MajAudio_ChannelIsPlaying(broken), 0);
        MajAudio_ChannelDestroy(broken);
    }
}

void TestWrongLength() {
    // The file is shorter than its header claims. The loop follows the audio.
    TestEngine engine;
    TrackOptions options { 9, 9000 };
    options.claimed_frames = 9500;
    MajAudioChannel* const channel = engine.Create(options, MAJ_AUDIO_CHANNEL_STREAM);
    CHECK_OK(MajAudio_ChannelSetLoop(channel, 1));
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    Audio expected(2 * 20000);
    AddTrack(&expected, 0, 9, 0, 9000);
    AddTrack(&expected, 9000, 9, 0, 9000);
    AddTrack(&expected, 18000, 9, 0, 2000);
    CHECK_AUDIO(engine.Render(20000), expected);
    CHECK_OK(MajAudio_ChannelSetPosition(channel, 9300.0 / kRate));
    engine.Render(960);
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    MajAudio_ChannelDestroy(channel);
}

// A download that the test completes in steps. The decoder blocks like the real one.
class TestFeed : public maj_audio::Feed {
public:
    int32_t Write(const void*, int32_t) override { return 0; }
    void End(bool) override {}
    void Abort() override {
        std::lock_guard<std::mutex> lock(mutex_);
        aborted_ = true;
        changed_.notify_all();
    }
    void Provide(int64_t frames, bool complete) {
        std::lock_guard<std::mutex> lock(mutex_);
        available_ += frames;
        complete_ = complete;
        changed_.notify_all();
    }
    // Returns the frames that are available, at most the given number, and fewer only at the end.
    int32_t Wait(int64_t position, int32_t frames) {
        std::unique_lock<std::mutex> lock(mutex_);
        changed_.wait(lock, [&] { return aborted_ || complete_ || available_ >= position + frames; });
        return static_cast<int32_t>(std::clamp<int64_t>(available_ - position, 0, frames));
    }

private:
    std::mutex mutex_;
    std::condition_variable changed_;
    int64_t available_ = 0;
    bool complete_ = false;
    bool aborted_ = false;
};

class TestFeedDecoder : public maj_audio::Decoder {
public:
    explicit TestFeedDecoder(std::shared_ptr<TestFeed> feed) : feed_(std::move(feed)) { ++live_decoders; }
    ~TestFeedDecoder() override { --live_decoders; }
    int32_t Read(float* destination, int32_t frames) override {
        const int32_t count = feed_->Wait(position_, frames);
        for (int32_t i = 0; i < 2 * count; ++i) {
            destination[i] = Sample(11, position_ + i / 2, i % 2);
        }
        position_ += count;
        return count;
    }
    MajAudioResult Seek(int64_t) override { return MAJ_AUDIO_ERROR_NOT_SUPPORTED; }

private:
    const std::shared_ptr<TestFeed> feed_;
    int64_t position_ = 0;
};

maj_audio::BlockProducer CreateProducer(const TrackOptions& options, int32_t pre_roll) {
    return maj_audio::BlockProducer(
        std::make_unique<maj_audio::StreamSource>(std::make_unique<TestDecoder>(options, 2), 2, pre_roll, options.frames, true),
        std::make_unique<maj_audio::TempoStretcher>(kRate, 2));
}

void TestProducerJoinsSpeeds() {
    maj_audio::BlockProducer producer = CreateProducer({ 1, 960000 }, 0);
    maj_audio::AudioBlock block {};
    double expected = 0;
    const double speeds[] = { 1, 2, 1, 0.5, 1.5, 1, 4, 0.25, 1 };
    for (const double speed : speeds) {
        producer.SetSpeed(speed);
        for (int i = 0; i < 100; ++i) {
            producer.Produce(&block);
            CHECK(!block.ends_pass);
            // Every block begins where the previous one ended. After a change, the stretcher first plays what it had already
            // finished, up to one of its fades.
            CHECK_NEAR(block.position, expected, i == 1 ? 1500 : 8);
            CHECK_NEAR(block.end_position, block.position + block.frames * block.step, 1e-6);
            expected = block.end_position;
        }
    }
    CHECK(expected > 100000);
}

void TestProducerJoinsLoops(double speed) {
    const int64_t frames = 20000;
    maj_audio::BlockProducer producer = CreateProducer({ 1, frames }, 3000);
    producer.SetSpeed(speed);
    producer.SetLoop(true);
    maj_audio::AudioBlock block {};
    double expected = 0;
    for (int pass = 0; pass < 5;) {
        producer.Produce(&block);
        // No block crosses the seam, and the next one starts at the end of the pre-roll.
        CHECK_NEAR(block.position, expected, 8);
        CHECK(block.end_position <= 23000 + 1e-6);
        expected = block.end_position;
        if (block.ends_pass) {
            CHECK_NEAR(block.end_position, 23000, 1e-6);
            expected = 3000;
            ++pass;
        }
    }
    CHECK(!producer.finished());
}

void TestProducerWithUnknownLength() {
    // The channel over a real feed is tested with the real decoder; this covers what the worker does with it.
    const auto feed = std::make_shared<TestFeed>();
    maj_audio::BlockProducer producer(
        std::make_unique<maj_audio::StreamSource>(std::make_unique<TestFeedDecoder>(feed), 2, 0, -1, false), nullptr);
    feed->Provide(600, true);
    maj_audio::AudioBlock block {};
    Audio decoded;
    while (!producer.finished()) {
        producer.Produce(&block);
        CHECK_NEAR(block.position, static_cast<double>(decoded.size() / 2), 0);
        decoded.insert(decoded.end(), block.samples, block.samples + 2 * block.frames);
    }
    CHECK(block.ends_pass);
    CHECK_EQUAL(producer.source_position(), 600);
    Audio expected(1200);
    AddTrack(&expected, 0, 11, 0, 600);
    CHECK_AUDIO(decoded, expected);
    producer.SetLoop(true);
    CHECK(producer.finished());
}

} // namespace

int main() {
    TestStarvation();
    TestStarvationCount();
    TestStarvingWhileTheMixerIsBusy();
    TestSeekWhileTheWorkerFallsAsleep();
    TestSlowSeeks();
    TestSpeedOneIsExact();
    for (const float speed : { 0.25f, 0.5f, 0.8f, 1.25f, 2.0f, 4.0f }) {
        TestSpeed(speed);
        TestLengthAtSpeed(speed, false);
        TestLengthAtSpeed(speed, true);
    }
    TestSpeedWhilePlaying();
    TestSpeedArguments();
    TestDamagedTrack(MAJ_AUDIO_CHANNEL_MEMORY);
    TestDamagedTrack(MAJ_AUDIO_CHANNEL_STREAM);
    TestWrongLength();
    TestProducerJoinsSpeeds();
    for (const double speed : { 1.0, 0.25, 0.7, 1.3, 4.0 }) {
        TestProducerJoinsLoops(speed);
    }
    TestProducerWithUnknownLength();
    CHECK_EQUAL(live_decoders.load(), 0);
    return 0;
}
