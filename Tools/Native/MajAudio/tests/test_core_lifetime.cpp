// Destruction in every state and order, and calls from many threads at once. Meant to run under the sanitizers.
#include <random>

#include "test_core_support.h"

using namespace test;

namespace {

void WaitUntilFreed() {
    WaitUntil([] { return live_decoders.load() == 0; });
}

enum class Moment { kFresh, kWaiting, kPlaying, kPaused, kEnded, kInGroup, kCount };

// Brings a channel into a state and destroys it there. Without callbacks afterwards, the engine must free it by itself.
void TestDestroy(int32_t mode, Moment moment, bool callbacks_go_on) {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    TrackOptions options { 1, moment == Moment::kEnded ? 500 : 48000 };
    if (moment == Moment::kWaiting) {
        options.gate = std::make_shared<std::atomic<bool>>(true);
    }
    if (mode == MAJ_AUDIO_CHANNEL_MEMORY && options.gate) {
        options.gate->store(false);
    }
    MajAudioChannel* const channel = engine.Create(options, mode);
    if (moment == Moment::kInGroup) {
        CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    }
    if (moment != Moment::kFresh) {
        CHECK_OK(MajAudio_ChannelPlay(channel, 1));
    }
    if (moment == Moment::kPlaying || moment == Moment::kPaused || moment == Moment::kEnded) {
        WaitUntil([&] {
            engine.Render(kCallback);
            SleepMs(1);
            return Position(channel) > 0;
        });
    }
    if (moment == Moment::kPaused) {
        CHECK_OK(MajAudio_ChannelPause(channel));
    }
    if (moment == Moment::kEnded) {
        WaitUntil([&] {
            engine.Render(kCallback);
            return MajAudio_ChannelIsPlaying(channel) == 0;
        });
    }
    MajAudio_ChannelDestroy(channel);
    if (moment == Moment::kInGroup) {
        CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
    }
    if (callbacks_go_on) {
        Audio audio = engine.Render(kCallback);
        if (mode == MAJ_AUDIO_CHANNEL_MEMORY && moment == Moment::kPlaying) {
            // The end of the sound is faded, too.
            CHECK(audio[0] != 0 && audio[2 * kTail - 1] != 0 && audio[2 * kTail] == 0);
        }
        audio = engine.Render(kCallback);
        CHECK_AUDIO(audio, Audio(audio.size()));
    }
    if (options.gate) {
        options.gate->store(false);
    }
    WaitUntilFreed();
}

void TestEngineFirst() {
    TestEngine engine;
    MajAudioChannel* const clip = engine.Create({ 1, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const stream = engine.Create({ 2, 48000 }, MAJ_AUDIO_CHANNEL_STREAM, 0, true);
    MajAudioChannel* const grouped = engine.Create({ 3, 48000 }, MAJ_AUDIO_CHANNEL_STREAM);
    MajAudioRecorder* recorder = nullptr;
    CHECK_OK(MajAudio_RecorderCreate(engine.handle, 1000, &recorder));
    CHECK_OK(MajAudio_RecorderStart(recorder));
    CHECK_OK(MajAudio_ChannelPlay(clip, 1));
    CHECK_OK(MajAudio_ChannelPlay(stream, 1));
    engine.Render(960);
    CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
    CHECK_OK(MajAudio_ChannelPlay(grouped, 1));
    engine.Destroy();

    for (MajAudioChannel* const channel : { clip, stream, grouped }) {
        double seconds = 0;
        float value = 0;
        int32_t loop = 0;
        CHECK_EQUAL(MajAudio_ChannelPlay(channel, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelPause(channel), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelStop(channel), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelSetPosition(channel, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetPosition(channel, &seconds), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetHeardPosition(channel, &seconds), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetLength(channel, &seconds), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelSetVolume(channel, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetVolume(channel, &value), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelSetSpeed(channel, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetSpeed(channel, &value), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelSetLoop(channel, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
        CHECK_EQUAL(MajAudio_ChannelGetLoop(channel, &loop), MAJ_AUDIO_ERROR_UNAVAILABLE);
        MajAudio_ChannelDestroy(channel);
    }
    float sample[2];
    MajAudioRecorderStatus status {};
    status.struct_size = sizeof(status);
    CHECK_EQUAL(MajAudio_RecorderStart(recorder), MAJ_AUDIO_ERROR_UNAVAILABLE);
    CHECK_EQUAL(MajAudio_RecorderStop(recorder), MAJ_AUDIO_ERROR_UNAVAILABLE);
    CHECK_EQUAL(MajAudio_RecorderRead(recorder, sample, 1), MAJ_AUDIO_ERROR_UNAVAILABLE);
    CHECK_EQUAL(MajAudio_RecorderGetStatus(recorder, &status), MAJ_AUDIO_ERROR_UNAVAILABLE);
    MajAudio_RecorderDestroy(recorder);
    // Nothing is left to another thread once the engine is gone.
    CHECK_EQUAL(live_decoders.load(), 0);
}

void TestNullHandles() {
    MajAudio_EngineDestroy(nullptr);
    MajAudio_ChannelDestroy(nullptr);
    MajAudio_RecorderDestroy(nullptr);
    MajAudio_TrackRelease(nullptr);
    MajAudio_DecoderDestroy(nullptr);
    MajAudio_FeedRelease(nullptr);
    CHECK_EQUAL(MajAudio_ChannelPlay(nullptr, 0), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK_EQUAL(MajAudio_RecorderStart(nullptr), MAJ_AUDIO_ERROR_ARGUMENT);
    MajAudioEngine* engine = nullptr;
    MajAudioEngineConfig config {};
    CHECK_EQUAL(MajAudio_EngineCreate(&config, &engine), MAJ_AUDIO_ERROR_ARGUMENT);
    CHECK(!engine);
}

void TestSuspendedDevice() {
    // Commands and destroyed channels do not pile up while no callbacks arrive.
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    CHECK_OK(MajAudio_EngineSetSuspended(engine.handle, 1));
    CHECK_EQUAL(engine.Status().running, 0);
    MajAudioChannel* const channel = engine.Create({ 1, 480000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    SleepMs(150);
    for (int i = 0; i < 3 * maj_audio::CommandQueue::kCapacity; ++i) {
        CHECK_OK(MajAudio_ChannelSetPosition(channel, i / 48000.0));
    }
    CHECK_EQUAL(MajAudio_ChannelIsPlaying(channel), 1);
    CHECK_OK(MajAudio_EngineSetSuspended(engine.handle, 0));
    Audio expected(2 * kCallback);
    AddTrack(&expected, 0, 1, 3 * maj_audio::CommandQueue::kCapacity - 1, kCallback);
    CHECK_AUDIO(engine.Render(kCallback), expected);
    MajAudio_ChannelDestroy(channel);
}

void TestCallbacksComeBack() {
    // The first callback after a stall cannot mix. From then on no control thread takes the place of the audio thread again,
    // because that could silence the next callback, too.
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    MajAudioChannel* const channel = engine.Create({ 1, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const destroyed = engine.Create({ 2, 48000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    SleepMs(150);
    const int64_t returned = maj_audio::MonotonicNow();
    {
        const BusyMixer busy(engine.handle);
        engine.Render(kCallback);
    }
    CHECK_OK(MajAudio_ChannelPlay(channel, 0));
    MajAudio_ChannelDestroy(destroyed);
    SleepMs(30);
    const bool applied = channel->channel->state().playing;
    // A test that was held up itself is a stall again.
    CHECK(!applied || maj_audio::MonotonicNow() - returned > 90000000);
    MajAudio_ChannelDestroy(channel);
}

struct Stress {
    TestEngine* engine;
    std::vector<MajAudioChannel*> channels;
    std::vector<MajAudioRecorder*> recorders;
    std::atomic<bool> stop { false };
    std::atomic<int64_t> calls { 0 };
};

MajAudioChannel* RandomChannel(TestEngine* engine, std::mt19937* random) {
    const uint32_t value = (*random)();
    const int32_t mode = value & 1 ? MAJ_AUDIO_CHANNEL_STREAM : MAJ_AUDIO_CHANNEL_MEMORY;
    TrackOptions options { value, 500 + value / 16 % 20000 };
    options.read_delay_us = value & 2 && mode == MAJ_AUDIO_CHANNEL_STREAM ? 100 : 0;
    return engine->Create(options, mode, value & 4 ? 0.01 : 0, mode == MAJ_AUDIO_CHANNEL_STREAM && value & 8);
}

void Accept(int32_t result) {
    if (result < 0 && result != MAJ_AUDIO_ERROR_BUSY && result != MAJ_AUDIO_ERROR_UNAVAILABLE) {
        std::printf("unexpected result %d\n", result);
        std::exit(1);
    }
}

void UseChannel(MajAudioChannel* channel, std::mt19937* random) {
    const uint32_t value = (*random)();
    double seconds = 0;
    switch (value % 12) {
        case 0:
        case 1:
            Accept(MajAudio_ChannelPlay(channel, value & 256 ? 1 : 0));
            break;
        case 2:
            Accept(MajAudio_ChannelPause(channel));
            break;
        case 3:
            Accept(MajAudio_ChannelStop(channel));
            break;
        case 4:
            Accept(MajAudio_ChannelSetPosition(channel, value / 16 % 500 / 1000.0));
            break;
        case 5:
            Accept(MajAudio_ChannelSetVolume(channel, static_cast<float>(value / 16 % 3) / 100));
            break;
        case 6:
            Accept(MajAudio_ChannelSetLoop(channel, value & 256 ? 1 : 0));
            break;
        case 7:
            if (channel->channel->has_speed()) {
                Accept(MajAudio_ChannelSetSpeed(channel, 0.5f + static_cast<float>(value / 16 % 4) / 2));
            }
            break;
        case 8: {
            double length = 0;
            CHECK_OK(MajAudio_ChannelGetLength(channel, &length));
            CHECK_OK(MajAudio_ChannelGetPosition(channel, &seconds));
            CHECK(seconds >= 0 && seconds <= length + 1e-9);
            break;
        }
        case 9:
            Accept(MajAudio_ChannelIsPlaying(channel));
            break;
        default:
            if (MajAudio_ChannelGetHeardPosition(channel, &seconds) == MAJ_AUDIO_OK) {
                CHECK(seconds >= 0 && seconds < 1);
            }
            break;
    }
}

void Control(Stress* stress, uint32_t seed) {
    std::mt19937 random(seed);
    MajAudioChannel* own = nullptr;
    std::vector<float> samples(2 * 5000);
    while (!stress->stop.load()) {
        ++stress->calls;
        const uint32_t value = random();
        if (value % 50 == 0) {
            MajAudio_ChannelDestroy(own);
            own = RandomChannel(stress->engine, &random);
        }
        if (own) {
            UseChannel(own, &random);
        }
        MajAudioChannel* const shared = stress->channels[value / 64 % stress->channels.size()];
        if (value % 10 == 0) {
            CHECK_OK(MajAudio_EngineBeginGroup(stress->engine->handle));
            for (int i = 0; i < 5; ++i) {
                UseChannel(stress->channels[random() % stress->channels.size()], &random);
            }
            Accept(MajAudio_EngineEndGroup(stress->engine->handle));
        } else {
            UseChannel(shared, &random);
        }
        if (value % 30 == 0) {
            Accept(MajAudio_EngineSetMasterVolume(stress->engine->handle, static_cast<float>(value % 4) / 3));
            stress->engine->Status();
        }
        // Each recorder has one reader, but any thread may start and stop it.
        MajAudioRecorder* const recorder = stress->recorders[seed % stress->recorders.size()];
        CHECK(MajAudio_RecorderRead(recorder, samples.data(), 5000) >= 0);
        if (value % 20 == 0) {
            MajAudioRecorder* const any = stress->recorders[value / 64 % stress->recorders.size()];
            Accept(value & 32 ? MajAudio_RecorderStart(any) : MajAudio_RecorderStop(any));
        }
        if (value % 8 == 0) {
            std::this_thread::sleep_for(std::chrono::microseconds(value / 64 % 300));
        }
    }
    MajAudio_ChannelDestroy(own);
}

void TestStress(bool offline, uint32_t seed) {
    TestOutput* output = nullptr;
    std::unique_ptr<TestEngine> engine(offline ? new TestEngine(480) : new TestEngine(&output));
    Stress stress;
    stress.engine = engine.get();
    std::mt19937 random(seed);
    for (int i = 0; i < 12; ++i) {
        stress.channels.push_back(RandomChannel(engine.get(), &random));
    }
    for (int i = 0; i < 4; ++i) {
        MajAudioRecorder* recorder = nullptr;
        CHECK_OK(MajAudio_RecorderCreate(engine->handle, 2000, &recorder));
        stress.recorders.push_back(recorder);
    }
    std::vector<std::thread> threads;
    for (uint32_t i = 0; i < 4; ++i) {
        threads.emplace_back(Control, &stress, seed + i);
    }
    std::vector<float> buffer(2 * 960);
    const int64_t end = maj_audio::MonotonicNow() + 2000000000;
    while (maj_audio::MonotonicNow() < end) {
        const auto frames = static_cast<int32_t>(1 + random() % 960);
        if (output) {
            output->clock_frame = static_cast<double>(output->next_frame - 480);
            output->clock_time_ns = maj_audio::MonotonicNow();
            output->clock_known = random() % 100 != 0;
            output->Pull(buffer.data(), frames, random() % 50 == 0 ? 300 : 0);
        } else {
            engine->Pull(buffer.data(), frames);
        }
        for (const float sample : buffer) {
            CHECK(sample >= -1 && sample <= 1);
        }
        std::this_thread::sleep_for(std::chrono::microseconds(random() % 1000 == 0 ? 120000 : random() % 500));
    }
    stress.stop.store(true);
    for (std::thread& thread : threads) {
        thread.join();
    }
    if (seed % 2 == 0) {
        engine->Destroy();
    }
    CHECK(stress.calls.load() > 100);
    for (MajAudioChannel* const channel : stress.channels) {
        MajAudio_ChannelDestroy(channel);
    }
    for (MajAudioRecorder* const recorder : stress.recorders) {
        MajAudio_RecorderDestroy(recorder);
    }
    engine.reset();
    CHECK_EQUAL(live_decoders.load(), 0);
}

// Channels stay usable on other threads while the engine is destroyed.
void TestDestroyEngineDuringCalls() {
    for (uint32_t round = 0; round < 10; ++round) {
        TestEngine engine;
        std::mt19937 random(round);
        std::vector<MajAudioChannel*> channels;
        std::vector<std::thread> threads;
        for (uint32_t i = 0; i < 4; ++i) {
            channels.push_back(RandomChannel(&engine, &random));
            threads.emplace_back([channel = channels.back(), i] {
                for (int call = 0; call < 2000; ++call) {
                    double seconds = 0;
                    Accept(MajAudio_ChannelPlay(channel, 1));
                    Accept(MajAudio_ChannelSetPosition(channel, 0.001 * (call % 7)));
                    Accept(MajAudio_ChannelGetHeardPosition(channel, &seconds));
                }
                if (i % 2 == 0) {
                    MajAudio_ChannelDestroy(channel);
                }
            });
        }
        engine.Render(960);
        SleepMs(1);
        engine.Destroy();
        for (uint32_t i = 0; i < 4; ++i) {
            threads[i].join();
            if (i % 2 != 0) {
                MajAudio_ChannelDestroy(channels[i]);
            }
        }
        CHECK_EQUAL(live_decoders.load(), 0);
    }
}

} // namespace

int main() {
    TestNullHandles();
    for (const int32_t mode : { MAJ_AUDIO_CHANNEL_MEMORY, MAJ_AUDIO_CHANNEL_STREAM }) {
        for (int moment = 0; moment < static_cast<int>(Moment::kCount); ++moment) {
            TestDestroy(mode, static_cast<Moment>(moment), true);
            TestDestroy(mode, static_cast<Moment>(moment), false);
        }
    }
    TestEngineFirst();
    TestSuspendedDevice();
    TestCallbacksComeBack();
    TestDestroyEngineDuringCalls();
    for (uint32_t seed = 0; seed < 4; ++seed) {
        TestStress(seed < 2, seed);
    }
    CheckNoErrorsLogged();
    return 0;
}
