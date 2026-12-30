// A simulated OHAudio library with one output device that runs in real time and fails on demand.
#pragma once

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cstring>
#include <mutex>
#include <thread>
#include <vector>

#include <dlfcn.h>

#include "hilog/log.h"
#include "ohaudio/native_audiostreambuilder.h"
#include "output.h"
#include "qos/qos.h"

namespace fake {

constexpr int32_t kRate = 48000;
constexpr int64_t kMillisecond = 1'000'000;

struct StreamRecord {
    OH_AudioStream_SampleFormat format;
    OH_AudioStream_LatencyMode requested_mode;
    bool fast;
    int64_t created_ns;
};

// One callback of the current stream: the device's count of its first frame, and what that frame contains.
struct WriteRecord {
    int64_t frame;
    std::array<uint8_t, 8> data;
};

// What a test decides, and what it can observe.
struct Device {
    std::atomic<int> api_level { 26 };
    // Whether the current route has a low-latency path, and whether that path takes float samples.
    std::atomic<bool> has_fast_path { true };
    std::atomic<bool> supports_float { true };
    // Whether GetLatencyMode admits that a stream fell back to the normal path. The fast status always does.
    std::atomic<bool> mode_is_honest { true };
    std::atomic<int> failing_creations { 0 };
    std::atomic<int> failing_starts { 0 };
    // Whether streams on the low-latency path can also be started.
    std::atomic<bool> fast_path_starts { true };
    std::atomic<int> creation_ms { 0 };
    // Zero selects the usual sizes: 240 frames on the low-latency path, 960 or the requested size on the normal one.
    std::atomic<int> callback_frames { 0 };
    // How many callbacks follow each other at once, before the device pauses until it needs the next ones.
    std::atomic<int> callbacks_per_burst { 1 };
    std::atomic<int> latency_ms { 15 };
    // Whether the position goes on while the device has nothing to play. Otherwise it stands still.
    std::atomic<bool> counts_silence { false };
    // Whether Stop waits for a running callback. Otherwise callbacks go on during the release and one more follows it.
    std::atomic<bool> joins_callbacks { true };

    std::mutex mutex;
    std::vector<StreamRecord> streams;
    std::vector<int64_t> attempts_ns;
    // The bytes of the first callback of the latest stream.
    std::vector<uint8_t> first_data;
    // All callbacks of the latest stream.
    std::vector<WriteRecord> writes;
    OH_AudioRenderer* current = nullptr;
    std::atomic<int> living_renderers { 0 };
    std::atomic<int> starts { 0 };
    std::atomic<int> late_callbacks { 0 };
    std::atomic<int> loud_late_callbacks { 0 };

    size_t stream_count() {
        const std::lock_guard<std::mutex> lock(mutex);
        return streams.size();
    }
};

inline Device device;

} // namespace fake

struct OH_AudioStreamBuilderStruct {
    int32_t rate = 0;
    int32_t channels = 0;
    OH_AudioStream_SampleFormat format = AUDIOSTREAM_SAMPLE_S16LE;
    OH_AudioStream_LatencyMode mode = AUDIOSTREAM_LATENCY_MODE_NORMAL;
    OH_AudioStream_Usage usage {};
    int32_t callback_frames = 0;
    OH_AudioRenderer_OnWriteDataCallback write = nullptr;
    OH_AudioRenderer_OnInterruptCallback interrupt = nullptr;
    OH_AudioRenderer_OnErrorCallback error = nullptr;
    OH_AudioRenderer_Callbacks old_callbacks {};
    OH_AudioRenderer_OutputDeviceChangeCallback device_change = nullptr;
    OH_AudioRenderer_OnFastStatusChange fast_status = nullptr;
    void* user_data = nullptr;
};

struct OH_AudioRendererStruct {
    OH_AudioStreamBuilderStruct settings;
    bool mode_fast = false;
    std::atomic<bool> fast { false };
    int32_t frames = 0;
    std::atomic<bool> running { false };
    std::atomic<bool> stalled { false };
    std::atomic<int64_t> started_ns { 0 };
    // The time when the device last began to count at zero.
    std::atomic<int64_t> count_from_ns { 0 };
    std::atomic<int64_t> written_frames { 0 };
    // When the device paused with audio in its buffers, or zero.
    std::atomic<int64_t> paused_ns { 0 };
    std::atomic<uint32_t> underflows { 0 };
    const bool joins_callbacks = fake::device.joins_callbacks;
    std::atomic<bool> released { false };
    std::thread thread;

    // The position at the time if the device never runs out of audio.
    int64_t CountAt(int64_t now) const {
        const int64_t elapsed = (paused_ns != 0 ? paused_ns.load() : now) - count_from_ns;
        return elapsed <= 0 ? 0 : elapsed * fake::kRate / 1'000'000'000;
    }

    int64_t HeardAt(int64_t now) const { return std::min<int64_t>(CountAt(now), written_frames); }

    void Run() {
        const int64_t period = static_cast<int64_t>(frames) * 1'000'000'000 / fake::kRate;
        const int32_t sample_size = settings.format == AUDIOSTREAM_SAMPLE_F32LE ? 4 : 2;
        std::vector<uint8_t> data(static_cast<size_t>(frames * 2 * sample_size));
        bool first = true;
        const int64_t burst = fake::device.callbacks_per_burst;
        for (int64_t index = 0; running; ++index) {
            // The first two bursts fill the buffers at once.
            const int64_t due = started_ns + std::max<int64_t>(0, index / burst - 1) * burst * period;
            const int64_t wait = due - maj_audio::MonotonicNow();
            if (wait > 0) {
                std::this_thread::sleep_for(std::chrono::nanoseconds(wait));
            }
            if (stalled || !running) {
                continue;
            }
            settings.write(this, settings.user_data, data.data(), static_cast<int32_t>(data.size()));
            const std::lock_guard<std::mutex> lock(fake::device.mutex);
            if (first) {
                first = false;
                fake::device.first_data = data;
                fake::device.writes.clear();
            }
            fake::WriteRecord record { written_frames, {} };
            std::copy_n(data.begin(), 2 * sample_size, record.data.begin());
            fake::device.writes.push_back(record);
            written_frames += frames;
        }
        if (!joins_callbacks) {
            RunLate(data);
        }
    }

    // Makes every kind of callback once after the release and then deletes the renderer, which nobody else uses any more.
    void RunLate(std::vector<uint8_t>& data) {
        while (!released) {
            std::this_thread::yield();
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(5));
        std::fill(data.begin(), data.end(), uint8_t { 0x55 });
        settings.write(this, settings.user_data, data.data(), static_cast<int32_t>(data.size()));
        if (settings.interrupt != nullptr) {
            settings.interrupt(this, settings.user_data, AUDIOSTREAM_INTERRUPT_FORCE, AUDIOSTREAM_INTERRUPT_HINT_PAUSE);
            settings.interrupt(this, settings.user_data, AUDIOSTREAM_INTERRUPT_SHARE, AUDIOSTREAM_INTERRUPT_HINT_RESUME);
        }
        if (settings.error != nullptr) {
            settings.error(this, settings.user_data, AUDIOSTREAM_ERROR_SYSTEM);
        }
        if (settings.fast_status != nullptr) {
            settings.fast_status(this, settings.user_data, AUDIOSTREAM_FASTSTATUS_NORMAL);
        }
        settings.device_change(this, settings.user_data, REASON_NEW_DEVICE_AVAILABLE);
        ++fake::device.late_callbacks;
        if (std::any_of(data.begin(), data.end(), [](uint8_t value) { return value != 0; })) {
            ++fake::device.loud_late_callbacks;
        }
        delete this;
    }
};

namespace fake {

// Calls a function with the current renderer, which cannot be released meanwhile.
template <typename Function>
void WithRenderer(Function function) {
    const std::lock_guard<std::mutex> lock(device.mutex);
    if (device.current != nullptr) {
        function(*device.current);
    }
}

inline void Interrupt(OH_AudioInterrupt_ForceType type, OH_AudioInterrupt_Hint hint) {
    WithRenderer([&](OH_AudioRenderer& renderer) {
        if (type == AUDIOSTREAM_INTERRUPT_FORCE) {
            renderer.stalled = true;
        }
        if (renderer.settings.interrupt != nullptr) {
            renderer.settings.interrupt(&renderer, renderer.settings.user_data, type, hint);
        } else {
            renderer.settings.old_callbacks.OH_AudioRenderer_OnInterruptEvent(&renderer, renderer.settings.user_data, type, hint);
        }
    });
}

inline void Fail(OH_AudioStream_Result error) {
    WithRenderer([&](OH_AudioRenderer& renderer) {
        renderer.stalled = true;
        if (renderer.settings.error != nullptr) {
            renderer.settings.error(&renderer, renderer.settings.user_data, error);
        } else {
            renderer.settings.old_callbacks.OH_AudioRenderer_OnError(&renderer, renderer.settings.user_data, error);
        }
    });
}

// Changes the route. A stream keeps running, but only on the path that the new route has.
inline void ChangeDevice(bool has_fast_path) {
    device.has_fast_path = has_fast_path;
    WithRenderer([&](OH_AudioRenderer& renderer) {
        renderer.settings.device_change(&renderer, renderer.settings.user_data, REASON_NEW_DEVICE_AVAILABLE);
        if (renderer.fast && !has_fast_path) {
            renderer.fast = false;
            if (renderer.settings.fast_status != nullptr) {
                renderer.settings.fast_status(&renderer, renderer.settings.user_data, AUDIOSTREAM_FASTSTATUS_NORMAL);
            }
        }
    });
}

inline void ResetPosition() {
    WithRenderer([](OH_AudioRenderer& renderer) { renderer.count_from_ns = maj_audio::MonotonicNow(); });
}

// Stops the callbacks. The device plays what it has.
inline void Stall() {
    WithRenderer([](OH_AudioRenderer& renderer) { renderer.stalled = true; });
}

// Lets the callbacks go on. A device that ran out of audio needs its latency again before the next frame is heard.
inline void EndStall() {
    WithRenderer([](OH_AudioRenderer& renderer) {
        const int64_t now = maj_audio::MonotonicNow();
        if (!device.counts_silence && renderer.CountAt(now) > renderer.written_frames) {
            renderer.count_from_ns = now + device.latency_ms * kMillisecond - renderer.written_frames * 1'000'000'000 / kRate;
        }
        renderer.stalled = false;
    });
}

// Stops the callbacks and keeps what is in the buffers.
inline void Pause() {
    WithRenderer([](OH_AudioRenderer& renderer) {
        renderer.stalled = true;
        renderer.paused_ns = maj_audio::MonotonicNow();
    });
}

inline void EndPause() {
    WithRenderer([](OH_AudioRenderer& renderer) {
        renderer.count_from_ns += maj_audio::MonotonicNow() - renderer.paused_ns;
        renderer.paused_ns = 0;
        renderer.stalled = false;
    });
}

inline void* FindSymbol(const char* name) {
    struct Entry {
        const char* name;
        int api_level;
        void* function;
    };
    static const Entry entries[] = {
        { "OH_AudioRenderer_GetAudioTimestampInfo", 15, reinterpret_cast<void*>(&OH_AudioRenderer_GetAudioTimestampInfo) },
        { "OH_AudioRenderer_GetFastStatus", 20, reinterpret_cast<void*>(&OH_AudioRenderer_GetFastStatus) },
        { "OH_AudioStreamBuilder_SetRendererInterruptCallback", 20,
          reinterpret_cast<void*>(&OH_AudioStreamBuilder_SetRendererInterruptCallback) },
        { "OH_AudioStreamBuilder_SetRendererErrorCallback", 20, reinterpret_cast<void*>(&OH_AudioStreamBuilder_SetRendererErrorCallback) },
        { "OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback", 20,
          reinterpret_cast<void*>(&OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback) },
        { "OH_AudioRenderer_GetLatency", 23, reinterpret_cast<void*>(&OH_AudioRenderer_GetLatency) },
    };
    for (const Entry& entry : entries) {
        if (std::strcmp(entry.name, name) == 0 && device.api_level >= entry.api_level) {
            return entry.function;
        }
    }
    return nullptr;
}

} // namespace fake

extern "C" {

int OH_QoS_SetThreadQoS(QoS_Level) {
    return 0;
}

int OH_LOG_Print(LogType, LogLevel, unsigned int, const char*, const char*, ...) {
    return 0;
}

OH_AudioStream_Result OH_AudioStreamBuilder_Create(OH_AudioStreamBuilder** builder, OH_AudioStream_Type) {
    *builder = new OH_AudioStreamBuilder;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_Destroy(OH_AudioStreamBuilder* builder) {
    delete builder;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetSamplingRate(OH_AudioStreamBuilder* builder, int32_t rate) {
    builder->rate = rate;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetChannelCount(OH_AudioStreamBuilder* builder, int32_t channels) {
    builder->channels = channels;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetSampleFormat(OH_AudioStreamBuilder* builder, OH_AudioStream_SampleFormat format) {
    builder->format = format;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetEncodingType(OH_AudioStreamBuilder*, OH_AudioStream_EncodingType) {
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererInfo(OH_AudioStreamBuilder* builder, OH_AudioStream_Usage usage) {
    builder->usage = usage;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetLatencyMode(OH_AudioStreamBuilder* builder, OH_AudioStream_LatencyMode mode) {
    builder->mode = mode;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetFrameSizeInCallback(OH_AudioStreamBuilder* builder, int32_t frames) {
    builder->callback_frames = frames;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererCallback(OH_AudioStreamBuilder* builder, OH_AudioRenderer_Callbacks callbacks,
                                                                void* user_data) {
    builder->old_callbacks = callbacks;
    // The later of the two calls that set a write callback decides, and this one sets none.
    builder->write = nullptr;
    builder->user_data = user_data;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererWriteDataCallback(OH_AudioStreamBuilder* builder,
                                                                         OH_AudioRenderer_OnWriteDataCallback callback, void* user_data) {
    builder->write = callback;
    builder->user_data = user_data;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererInterruptCallback(OH_AudioStreamBuilder* builder,
                                                                         OH_AudioRenderer_OnInterruptCallback callback, void*) {
    builder->interrupt = callback;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererErrorCallback(OH_AudioStreamBuilder* builder,
                                                                     OH_AudioRenderer_OnErrorCallback callback, void*) {
    builder->error = callback;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererOutputDeviceChangeCallback(OH_AudioStreamBuilder* builder,
                                                                                  OH_AudioRenderer_OutputDeviceChangeCallback callback,
                                                                                  void*) {
    builder->device_change = callback;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback(OH_AudioStreamBuilder* builder,
                                                                                OH_AudioRenderer_OnFastStatusChange callback, void*) {
    builder->fast_status = callback;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioStreamBuilder_GenerateRenderer(OH_AudioStreamBuilder* builder, OH_AudioRenderer** renderer) {
    using fake::device;
    std::this_thread::sleep_for(std::chrono::milliseconds(device.creation_ms));
    const std::lock_guard<std::mutex> lock(device.mutex);
    device.attempts_ns.push_back(maj_audio::MonotonicNow());
    const bool is_float = builder->format == AUDIOSTREAM_SAMPLE_F32LE;
    if (device.failing_creations > 0) {
        --device.failing_creations;
        return AUDIOSTREAM_ERROR_SYSTEM;
    }
    const bool valid = builder->rate == fake::kRate && builder->channels == 2 && builder->usage == AUDIOSTREAM_USAGE_GAME
                       && builder->write != nullptr && (device.supports_float || !is_float);
    if (!valid) {
        return AUDIOSTREAM_ERROR_INVALID_PARAM;
    }
    auto* created = new OH_AudioRenderer;
    created->settings = *builder;
    const bool wants_fast = builder->mode == AUDIOSTREAM_LATENCY_MODE_FAST;
    // Like the phone of the project, the low-latency path takes only 16-bit samples.
    created->fast = wants_fast && device.has_fast_path && !is_float;
    created->mode_fast = device.mode_is_honest ? created->fast.load() : wants_fast;
    const int32_t normal_frames = builder->callback_frames > 0 ? std::max(240, builder->callback_frames) : 960;
    created->frames = device.callback_frames > 0 ? device.callback_frames.load() : created->fast ? 240 : normal_frames;
    device.streams.push_back({ builder->format, builder->mode, created->fast, maj_audio::MonotonicNow() });
    device.current = created;
    ++device.living_renderers;
    *renderer = created;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_Start(OH_AudioRenderer* renderer) {
    if (fake::device.failing_starts > 0) {
        --fake::device.failing_starts;
        return AUDIOSTREAM_ERROR_ILLEGAL_STATE;
    }
    if (renderer->fast && !fake::device.fast_path_starts) {
        return AUDIOSTREAM_ERROR_ILLEGAL_STATE;
    }
    renderer->started_ns = maj_audio::MonotonicNow();
    renderer->count_from_ns = renderer->started_ns + fake::device.latency_ms * fake::kMillisecond;
    renderer->running = true;
    ++fake::device.starts;
    renderer->thread = std::thread([renderer] { renderer->Run(); });
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_Stop(OH_AudioRenderer* renderer) {
    renderer->running = false;
    if (renderer->joins_callbacks && renderer->thread.joinable()) {
        renderer->thread.join();
    }
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_Release(OH_AudioRenderer* renderer) {
    OH_AudioRenderer_Stop(renderer);
    const std::lock_guard<std::mutex> lock(fake::device.mutex);
    if (fake::device.current == renderer) {
        fake::device.current = nullptr;
    }
    --fake::device.living_renderers;
    if (renderer->thread.joinable()) {
        renderer->thread.detach();
        renderer->released = true;
    } else {
        delete renderer;
    }
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_GetLatencyMode(OH_AudioRenderer* renderer, OH_AudioStream_LatencyMode* mode) {
    *mode = renderer->mode_fast ? AUDIOSTREAM_LATENCY_MODE_FAST : AUDIOSTREAM_LATENCY_MODE_NORMAL;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_GetFrameSizeInCallback(OH_AudioRenderer* renderer, int32_t* frames) {
    *frames = renderer->frames;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_GetUnderflowCount(OH_AudioRenderer* renderer, uint32_t* count) {
    *count = renderer->underflows;
    return AUDIOSTREAM_SUCCESS;
}

// The device plays bursts of 96 frames and stamps them with the time when they began. While it plays nothing, the time goes on.
OH_AudioStream_Result OH_AudioRenderer_GetAudioTimestampInfo(OH_AudioRenderer* renderer, int64_t* position, int64_t* time) {
    if (!renderer->running) {
        return AUDIOSTREAM_ERROR_ILLEGAL_STATE;
    }
    const std::lock_guard<std::mutex> lock(fake::device.mutex);
    const int64_t now = maj_audio::MonotonicNow();
    const bool is_empty = !fake::device.counts_silence && renderer->CountAt(now) > renderer->written_frames;
    if (is_empty || renderer->paused_ns != 0) {
        *position = renderer->HeardAt(now);
        *time = now;
        return AUDIOSTREAM_SUCCESS;
    }
    *position = renderer->CountAt(now) / 96 * 96;
    *time = renderer->count_from_ns + *position * 1'000'000'000 / fake::kRate;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_GetTimestamp(OH_AudioRenderer* renderer, clockid_t clock, int64_t* position, int64_t* time) {
    return clock == CLOCK_MONOTONIC ? OH_AudioRenderer_GetAudioTimestampInfo(renderer, position, time)
                                    : AUDIOSTREAM_ERROR_INVALID_PARAM;
}

OH_AudioStream_Result OH_AudioRenderer_GetFastStatus(OH_AudioRenderer* renderer, OH_AudioStream_FastStatus* status) {
    *status = renderer->fast ? AUDIOSTREAM_FASTSTATUS_FAST : AUDIOSTREAM_FASTSTATUS_NORMAL;
    return AUDIOSTREAM_SUCCESS;
}

OH_AudioStream_Result OH_AudioRenderer_GetLatency(OH_AudioRenderer*, OH_AudioStream_LatencyType, int32_t* latency_ms) {
    *latency_ms = fake::device.latency_ms;
    return AUDIOSTREAM_SUCCESS;
}
}
