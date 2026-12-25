// Fails when the audio thread allocates, frees or locks, and measures how long a callback takes.
#include <condition_variable>
#include <dlfcn.h>
#include <mutex>
#include <pthread.h>

#include "test_core_support.h"

#if defined(__SANITIZE_ADDRESS__) || defined(__SANITIZE_THREAD__)
#define REPLACES_RUNTIME 0
#elif defined(__has_feature)
#if __has_feature(address_sanitizer) || __has_feature(thread_sanitizer)
#define REPLACES_RUNTIME 0
#endif
#endif
#ifndef REPLACES_RUNTIME
#define REPLACES_RUNTIME 1
#endif

namespace {

// The thread that plays the audio thread at the moment. A thread-local flag would not do, because its first use allocates.
std::atomic<pthread_t> audio_thread {};
std::atomic<int> violations { 0 };

[[maybe_unused]] void Report() {
    if (audio_thread.load() == pthread_self()) {
        ++violations;
    }
}

void EnterAudioThread() {
    audio_thread.store(pthread_self());
}

void LeaveAudioThread() {
    audio_thread.store(pthread_t {});
}

} // namespace

// The sanitizers replace these functions themselves.
#if REPLACES_RUNTIME

namespace {

template <typename Function>
Function Original(const char* name) {
    return reinterpret_cast<Function>(dlsym(RTLD_NEXT, name));
}

int LockOriginal(pthread_mutex_t* mutex) {
    static const auto original = Original<int (*)(pthread_mutex_t*)>("pthread_mutex_lock");
    return original(mutex);
}

} // namespace

extern "C" int pthread_mutex_lock(pthread_mutex_t* mutex) {
    Report();
    return LockOriginal(mutex);
}

#if defined(__APPLE__)

// The C++ library binds to the system directly, so its functions are replaced instead of the ones that they call.
void std::mutex::lock() {
    Report();
    LockOriginal(native_handle());
}

void std::condition_variable::notify_one() noexcept {
    Report();
    pthread_cond_signal(native_handle());
}

// The system calls this function for everything that is allocated or freed.
extern "C" void (*malloc_logger)(uint32_t, uintptr_t, uintptr_t, uintptr_t, uintptr_t, uint32_t);

namespace {
void WatchAllocations() {
    malloc_logger = [](uint32_t, uintptr_t, uintptr_t, uintptr_t, uintptr_t, uint32_t) { Report(); };
}
} // namespace

#else

extern "C" int pthread_cond_signal(pthread_cond_t* condition) {
    Report();
    static const auto original = Original<int (*)(pthread_cond_t*)>("pthread_cond_signal");
    return original(condition);
}

extern "C" void* __libc_malloc(size_t);
extern "C" void __libc_free(void*);

extern "C" void* malloc(size_t size) {
    Report();
    return __libc_malloc(size);
}

extern "C" void free(void* memory) {
    Report();
    __libc_free(memory);
}

namespace {
void WatchAllocations() {}
} // namespace

#endif
#else
namespace {
void WatchAllocations() {}
} // namespace
#endif

using namespace test;

namespace {

void Pull(TestOutput* output, float* destination, int32_t frames, int64_t gap = 0) {
    EnterAudioThread();
    output->Pull(destination, frames, gap);
    LeaveAudioThread();
}

void TestDetection() {
    if (!REPLACES_RUNTIME) {
        return;
    }
    std::mutex mutex;
    std::condition_variable condition;
    EnterAudioThread();
    void* volatile memory = std::malloc(100);
    LeaveAudioThread();
    CHECK(violations.exchange(0) > 0);
    EnterAudioThread();
    std::free(memory);
    LeaveAudioThread();
    CHECK(violations.exchange(0) > 0);
    EnterAudioThread();
    mutex.lock();
    LeaveAudioThread();
    mutex.unlock();
    CHECK(violations.exchange(0) > 0);
    EnterAudioThread();
    condition.notify_one();
    LeaveAudioThread();
    CHECK(violations.exchange(0) > 0);
}

MajAudioChannel* CreateSequence(TestEngine* engine) {
    std::vector<float> samples(2 * 3000, 0.01f);
    const MajAudioClip clips[] = { { samples.data(), 3000, 2 }, { samples.data(), 2000, 1 } };
    std::vector<MajAudioSequenceEvent> events;
    for (int i = 0; i < 1000; ++i) {
        events.push_back({ i * 700, i % 2, 1 });
    }
    MajAudioSequenceConfig config {};
    config.struct_size = sizeof(config);
    config.clip_count = 2;
    config.clips = clips;
    config.events = events.data();
    config.event_count = static_cast<int32_t>(events.size());
    config.frame_count = 700000;
    MajAudioChannel* channel = nullptr;
    CHECK_OK(MajAudio_ChannelCreateSequence(engine->handle, &config, &channel));
    return channel;
}

void TestAudioThreadNeverBlocks() {
    TestOutput* output = nullptr;
    TestEngine engine(&output);
    MajAudioChannel* const clip = engine.Create({ 1, 3000 }, MAJ_AUDIO_CHANNEL_MEMORY);
    MajAudioChannel* const stream = engine.Create({ 2, 20000 }, MAJ_AUDIO_CHANNEL_STREAM);
    MajAudioChannel* const stretched = engine.Create({ 3, 480000 }, MAJ_AUDIO_CHANNEL_STREAM, 0, true);
    MajAudioChannel* const sequence = CreateSequence(&engine);
    MajAudioRecorder* recorder = nullptr;
    CHECK_OK(MajAudio_RecorderCreate(engine.handle, 3000, &recorder));
    CHECK_OK(MajAudio_ChannelSetLoop(stream, 1));
    CHECK_OK(MajAudio_ChannelSetSpeed(stretched, 1.3f));
    std::vector<float> buffer(2 * 960);
    std::vector<MajAudioChannel*> doomed;
    for (int i = 0; i < 1500; ++i) {
        CHECK_OK(MajAudio_EngineBeginGroup(engine.handle));
        switch (i % 25) {
            case 0:
                CHECK_OK(MajAudio_ChannelPlay(clip, 1));
                CHECK_OK(MajAudio_ChannelPlay(sequence, 0));
                break;
            case 2:
                CHECK_OK(MajAudio_ChannelPlay(stream, 0));
                CHECK_OK(MajAudio_ChannelPlay(stretched, 0));
                break;
            case 6:
                CHECK_OK(MajAudio_ChannelSetPosition(stream, (i % 100) / 300.0));
                CHECK_OK(MajAudio_ChannelSetPosition(sequence, (i % 1000) / 70.0));
                CHECK_OK(MajAudio_ChannelSetVolume(clip, static_cast<float>(i % 3)));
                break;
            case 9:
                CHECK_OK(MajAudio_EngineSetMasterVolume(engine.handle, static_cast<float>(i % 2)));
                CHECK_OK(MajAudio_RecorderStart(recorder));
                doomed.push_back(engine.Create({ 5, 2000 }, i % 2));
                CHECK_OK(MajAudio_ChannelPlay(doomed.back(), 1));
                break;
            case 15:
                CHECK_OK(MajAudio_ChannelPause(stretched));
                CHECK_OK(MajAudio_ChannelStop(stream));
                break;
            case 20:
                CHECK_OK(MajAudio_RecorderStop(recorder));
                break;
            default:
                break;
        }
        CHECK_OK(MajAudio_EngineEndGroup(engine.handle));
        if (i % 25 == 11 && !doomed.empty()) {
            // The audio thread drops the last references of these.
            MajAudio_ChannelDestroy(doomed.back());
            doomed.pop_back();
        }
        if (i == 700) {
            output->clock_known = true;
        }
        Pull(output, buffer.data(), 1 + i * 37 % 960, i % 50 == 0 ? 500 : 0);
        SleepMs(i % 5 == 0 ? 1 : 0);
    }
    if (violations.load() > 0) {
        std::printf("the audio thread allocated, freed or locked %d times\n", violations.load());
        std::exit(1);
    }
    MajAudio_RecorderDestroy(recorder);
    for (MajAudioChannel* const channel : { clip, stream, stretched, sequence }) {
        MajAudio_ChannelDestroy(channel);
    }
}

void MeasureCallback(int channel_count) {
    TestEngine engine;
    std::vector<MajAudioChannel*> channels;
    for (int i = 0; i < channel_count; ++i) {
        channels.push_back(engine.Create({ static_cast<uint32_t>(i), 480000 }, MAJ_AUDIO_CHANNEL_MEMORY));
        CHECK_OK(MajAudio_ChannelPlay(channels.back(), 1));
    }
    std::vector<int64_t> durations;
    std::vector<float> buffer(2 * kCallback);
    const int64_t begin = maj_audio::MonotonicNow();
    for (int i = 0; i < 1900; ++i) {
        const int64_t started = maj_audio::MonotonicNow();
        engine.Pull(buffer.data(), kCallback);
        durations.push_back(maj_audio::MonotonicNow() - started);
    }
    const double average = static_cast<double>(maj_audio::MonotonicNow() - begin) / 1900 / 1000;
    CHECK_EQUAL(engine.Status().active_channels, channel_count);
    std::sort(durations.begin(), durations.end());
    const auto microseconds = [&durations](size_t index) { return static_cast<double>(durations[index]) / 1000; };
    const MajAudioEngineStatus status = engine.Status();
    std::printf("%d clips, %d frames: average %.2f us, median %.1f us, 99%% %.1f us, longest %.1f us; the engine reports %.4f and %.4f of the time\n",
                channel_count, kCallback, average, microseconds(durations.size() / 2), microseconds(durations.size() * 99 / 100),
                microseconds(durations.size() - 1), status.average_load, status.peak_load);
    CHECK(status.average_load > 0 && status.average_load <= status.peak_load);
    CHECK(status.average_load < 0.5);
    for (MajAudioChannel* const channel : channels) {
        MajAudio_ChannelDestroy(channel);
    }
}

} // namespace

int main() {
    WatchAllocations();
    TestDetection();
    TestAudioThreadNeverBlocks();
    MeasureCallback(1);
    MeasureCallback(32);
    MeasureCallback(128);
    return 0;
}
