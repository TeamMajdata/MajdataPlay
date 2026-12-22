#include "AudioQueue.hpp"
#include <algorithm>
#include <chrono>
#include <limits>

// Android BASS 2.4 uses 32-bit handles, flags and BOOL on both ABIs.
// No reference to a Unity object or managed callback enters the mixer.
extern "C" {
using StreamProc = uint32_t (*)(uint32_t, void*, uint32_t, void*);
using DspProc = void (*)(uint32_t, uint32_t, void*, uint32_t, void*);
uint32_t BASS_StreamCreate(uint32_t, uint32_t, uint32_t, StreamProc, void*);
int32_t BASS_StreamFree(uint32_t);
int32_t BASS_ChannelPlay(uint32_t, int32_t);
int32_t BASS_ChannelSetAttribute(uint32_t, uint32_t, float);
uint64_t BASS_ChannelGetPosition(uint32_t, uint32_t);
double BASS_ChannelBytes2Seconds(uint32_t, uint64_t);
uint32_t BASS_ChannelSetDSP(uint32_t, DspProc, void*, int32_t);
int32_t BASS_ChannelRemoveDSP(uint32_t, uint32_t);
}

namespace {
constexpr uint32_t sampleFloat = 0x100;
constexpr uint32_t bufferAttribute = 0xd;
constexpr uint32_t decodePosition = 0x10000000;
using Clock = std::chrono::steady_clock;

uint32_t silence(uint32_t, void* output, uint32_t size, void*) {
    if (!output)
        return 0;
    std::memset(output, 0, size);
    return size;
}

struct Tap {
    maj::AudioQueue queue;
    const uint32_t channel, rate, frameBytes;
    uint32_t probe = 0;
    uint32_t dsp = 0;
    Clock::time_point start;
    std::atomic<uint32_t> dropped{0};
    std::atomic<bool> removed{false};

    Tap(uint32_t channel, uint32_t rate, uint32_t frameBytes, uint32_t bytes)
        : queue(bytes), channel(channel), rate(rate), frameBytes(frameBytes) {}

    ~Tap() {
        if (probe)
            BASS_StreamFree(probe);
    }

    bool initialize() {
        if (!queue.valid())
            return false;
        probe = BASS_StreamCreate(rate, 2, sampleFloat, silence, nullptr);
        if (!probe)
            probe = BASS_StreamCreate(rate, 2, 0, silence, nullptr);
        return probe && BASS_ChannelSetAttribute(probe, bufferAttribute, 0) && BASS_ChannelPlay(probe, 0);
    }

    // Timestamp the original block at the mixer, not when a managed worker
    // eventually wakes up. The silent stream is mixed in the same update.
    static void capture(uint32_t, uint32_t, void* data, uint32_t bytes, void* user) {
        auto& tap = *static_cast<Tap*>(user);
        if (!data) {
            // BASS also removes a DSP when its device stream goes away.
            tap.removed.store(true, std::memory_order_release);
            return;
        }
        if (!bytes)
            return;
        const double time = std::chrono::duration<double>(Clock::now() - tap.start).count();
        const uint32_t frames = bytes / tap.frameBytes;
        const uint64_t rendered = BASS_ChannelGetPosition(tap.probe, decodePosition);
        const uint64_t played = BASS_ChannelGetPosition(tap.probe, 0);
        double latency = -1;
        if (rendered != UINT64_MAX && played <= rendered) {
            const double queued = BASS_ChannelBytes2Seconds(tap.probe, rendered - played);
            // A valid probe with less than a block remaining means no wait
            // for the first frame. A negative value would reuse stale latency.
            if (queued >= 0)
                latency = std::max(0.0, queued - double(frames) / tap.rate);
        }
        if (!tap.queue.push(data, bytes, time, latency))
            tap.dropped.fetch_add(frames, std::memory_order_relaxed);
    }
};
} // namespace

#define EXPORT extern "C" __attribute__((visibility("default")))

EXPORT Tap* MajBassOpen(uint32_t channel, int rate, int frameBytes, int capacityFrames) {
    if (!channel || rate <= 0 || frameBytes <= 0 || capacityFrames <= 0 ||
        static_cast<int64_t>(frameBytes) * capacityFrames > (1 << 29))
        return nullptr;
    auto tap = std::unique_ptr<Tap>(new (std::nothrow) Tap(channel, rate, frameBytes, frameBytes * capacityFrames));
    return tap && tap->initialize() ? tap.release() : nullptr;
}

// Managed callers serialize all operations except the native DSP. Removing
// the DSP ends production before stop returns the final blocks to the reader.
EXPORT int MajBassStart(Tap* tap) {
    if (!tap || tap->dsp)
        return 0;
    tap->queue.reset();
    tap->dropped.store(0);
    tap->removed.store(false);
    tap->start = Clock::now();
    // Reserve the last priority for the playback volume effect owned by AudioManager.
    tap->dsp = BASS_ChannelSetDSP(tap->channel, Tap::capture, tap, std::numeric_limits<int32_t>::min() + 1);
    return tap->dsp != 0;
}

EXPORT int MajBassStop(Tap* tap) {
    if (tap->dsp && !tap->removed.load(std::memory_order_acquire) &&
        !BASS_ChannelRemoveDSP(tap->channel, tap->dsp) && !tap->removed.load(std::memory_order_acquire))
        return 0;
    tap->dsp = 0;
    return 1;
}

EXPORT uint32_t MajBassDropped(Tap* tap) {
    return tap->dropped.load(std::memory_order_relaxed);
}

EXPORT const void* MajBassFront(Tap* tap, int* bytes, double* seconds, double* latency) {
    const auto* block = tap->queue.front();
    if (!block) {
        *bytes = tap->dsp && tap->removed.load(std::memory_order_acquire) ? -1 : 0;
        *seconds = 0;
        *latency = -1;
        return nullptr;
    }
    *bytes = static_cast<int>(block->bytes);
    *seconds = block->time;
    *latency = block->latency;
    return tap->queue.data(*block);
}

// Called by the reader only for a late head. Project the next callbacks
// back to the same sample. A catch-up burst rules out a sustained deficit.
// Keep the head borrowed until enough evidence arrives or production ends.
EXPORT double MajBassConfirmTime(Tap* tap, double deadline) {
    constexpr uint32_t lookahead = 3;
    double earliest = std::numeric_limits<double>::max();
    uint64_t precedingFrames = 0;
    for (uint32_t i = 0; i <= lookahead; ++i) {
        const auto* block = tap->queue.front(i);
        if (!block) {
            if (!i || (tap->dsp && !tap->removed.load(std::memory_order_acquire) &&
                       !tap->dropped.load(std::memory_order_relaxed)))
                return -1;
            break;
        }
        earliest = std::min(earliest, block->time - double(precedingFrames) / tap->rate);
        if (earliest <= deadline)
            return std::max(0.0, earliest);
        precedingFrames += block->bytes / tap->frameBytes;
    }
    return earliest;
}

EXPORT void MajBassPop(Tap* tap) {
    tap->queue.pop();
}

EXPORT int MajBassClose(Tap* tap) {
    if (!MajBassStop(tap))
        return 0;
    delete tap;
    return 1;
}
