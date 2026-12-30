// The device output of OpenHarmony: one OHAudio stream that a monitor thread watches and replaces when it fails.
#include "output.h"

// The host test compiles this file against a simulated OHAudio library.
#if defined(__OHOS__) || defined(MAJ_AUDIO_FAKE_OHAUDIO)

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <memory>
#include <mutex>
#include <random>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#include <dlfcn.h>
#include <hilog/log.h>
#include <ohaudio/native_audiorenderer.h>
#include <ohaudio/native_audiostreambuilder.h>
#include <qos/qos.h>

#include "log.h"
#include "output_clock.h"

namespace maj_audio {
namespace {

constexpr int32_t kDefaultSampleRate = 48000;
constexpr int32_t kChannels = 2;
// The largest part that is rendered at once for a conversion. Callbacks usually ask for 240 to 960 frames.
constexpr int32_t kConversionFrames = 1024;

constexpr int64_t kMillisecond = 1'000'000;
constexpr int64_t kSecond = 1'000 * kMillisecond;
// Without callbacks for this long the stream is replaced.
constexpr int64_t kStallNs = kSecond;
// After an interruption or a jump of this length the heard position is unknown until it was measured again. Shorter ones are
// left to the clock, which the game can follow.
constexpr int64_t kInterruptionNs = 150 * kMillisecond;
// The game recognizes an interruption by the missing position, for which it looks once per frame.
constexpr int64_t kShortestUnknownNs = 100 * kMillisecond;
// Shorter intervals after a start make the clock available early. The random part keeps the samples from beating with the
// bursts of the device.
constexpr int64_t kStartPhaseNs = 500 * kMillisecond;
constexpr int64_t kStartIntervalNs = 6 * kMillisecond;
constexpr int64_t kIntervalNs = 20 * kMillisecond;
constexpr int64_t kIntervalSpreadNs = 20 * kMillisecond;
constexpr int64_t kSuspendedIntervalNs = kSecond;
constexpr int64_t kFirstRetryNs = 250 * kMillisecond;
constexpr int64_t kLongestRetryNs = 8 * kSecond;
constexpr int64_t kHealthyNs = 5 * kSecond;
// After another application took the audio focus for good, playing again at once would only fight with it.
constexpr int64_t kStoppedRetryNs = kSecond;
// The system announces the end of an interruption. This is for the case that it does not.
constexpr int64_t kInterruptionTimeoutNs = 10 * kSecond;
// A new stream reports the route it just got, which is no reason to open it again.
constexpr int64_t kRouteSettlingNs = kSecond;
constexpr int64_t kRouteCheckNs = 2 * kSecond;
constexpr int64_t kFastCheckDelayNs = 200 * kMillisecond;
constexpr int kUselessReportsBeforeReopen = 5;

constexpr unsigned int kLogDomain = 0x4D41;

// Also writes to the system log, which is all that is left when the game cannot show its own.
__attribute__((format(printf, 2, 3))) void Report(MajAudioLogLevel level, const char* format, ...) {
    char text[384];
    va_list arguments;
    va_start(arguments, format);
    std::vsnprintf(text, sizeof(text), format, arguments);
    va_end(arguments);
    Log(level, "%s", text);
    const LogLevel system_level = level == MAJ_AUDIO_LOG_ERROR     ? LOG_ERROR
                                  : level == MAJ_AUDIO_LOG_WARNING ? LOG_WARN
                                  : level == MAJ_AUDIO_LOG_INFO    ? LOG_INFO
                                                                   : LOG_DEBUG;
    OH_LOG_Print(LOG_APP, system_level, kLogDomain, "MajAudio", "%{public}s", text);
}

// Functions that are newer than API 13, the oldest system of the game. They are null where the system lacks them.
struct NewerFunctions {
    decltype(&OH_AudioRenderer_GetAudioTimestampInfo) get_timestamp_info; // API 15
    decltype(&OH_AudioRenderer_GetFastStatus) get_fast_status; // API 20
    decltype(&OH_AudioStreamBuilder_SetRendererInterruptCallback) set_interrupt_callback; // API 20
    decltype(&OH_AudioStreamBuilder_SetRendererErrorCallback) set_error_callback; // API 20
    decltype(&OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback) set_fast_status_callback; // API 20
    decltype(&OH_AudioRenderer_GetLatency) get_latency; // API 23

    NewerFunctions() {
        void* library = dlopen("libohaudio.so", RTLD_NOW);
        Find(library, "OH_AudioRenderer_GetAudioTimestampInfo", &get_timestamp_info);
        Find(library, "OH_AudioRenderer_GetFastStatus", &get_fast_status);
        Find(library, "OH_AudioStreamBuilder_SetRendererInterruptCallback", &set_interrupt_callback);
        Find(library, "OH_AudioStreamBuilder_SetRendererErrorCallback", &set_error_callback);
        Find(library, "OH_AudioStreamBuilder_SetRendererFastStatusChangeCallback", &set_fast_status_callback);
        Find(library, "OH_AudioRenderer_GetLatency", &get_latency);
    }

private:
    template <typename Function>
    static void Find(void* library, const char* name, Function* function) {
        *function = library != nullptr ? reinterpret_cast<Function>(dlsym(library, name)) : nullptr;
    }
};

struct StreamRequest {
    OH_AudioStream_SampleFormat format;
    OH_AudioStream_LatencyMode latency_mode;
    // Zero leaves the choice to the system.
    int32_t callback_frames;
    bool must_be_fast;
};

enum class Interruption { kNone, kPaused, kStopped, kResumed, kPausedAndResumed };

enum class Opening { kStarted, kNotStarted, kNotCreated };

class OhAudioOutput;
struct Stream;

// Where the callbacks find their streams. The system gets a number instead of a pointer, because nobody knows whether it still
// calls back after the release: such a callback finds nothing, even when the output and the engine are gone. The table is
// static, and a number is never used again, so closed streams need no memory at all.
struct StreamSlot {
    std::atomic<bool> taken { false };
    // Zero while no stream is registered.
    std::atomic<uintptr_t> number { 0 };
    // The callbacks that are looking at this slot.
    std::atomic<int> users { 0 };
    uintptr_t registrations = 0;
    Stream* stream = nullptr;
};

// Each output has one stream at a time, and the game has one output.
constexpr uintptr_t kStreamSlots = 16;
StreamSlot stream_slots[kStreamSlots];

// Makes a stream known to its callbacks for the lifetime of this object.
class StreamRegistration {
public:
    explicit StreamRegistration(Stream* stream) {
        for (uintptr_t index = 0; index < kStreamSlots; ++index) {
            StreamSlot& slot = stream_slots[index];
            if (!slot.taken.exchange(true)) {
                slot.stream = stream;
                number_ = ++slot.registrations * kStreamSlots + index;
                slot.number = number_;
                return;
            }
        }
    }

    ~StreamRegistration() { Revoke(); }
    StreamRegistration(const StreamRegistration&) = delete;
    StreamRegistration& operator=(const StreamRegistration&) = delete;

    // Null when the table is full.
    void* user_data() const { return reinterpret_cast<void*>(number_); }

    // When this returns, no callback uses the stream any more, and none ever will.
    void Revoke() {
        if (number_ == 0) {
            return;
        }
        StreamSlot& slot = stream_slots[number_ % kStreamSlots];
        number_ = 0;
        slot.number = 0;
        while (slot.users.load() != 0) {
            std::this_thread::sleep_for(std::chrono::microseconds(200));
        }
        slot.stream = nullptr;
        slot.taken = false;
    }

private:
    uintptr_t number_ = 0;
};

// Gives a callback its stream and keeps that from closing meanwhile.
class StreamUse {
public:
    explicit StreamUse(void* user_data)
        : number_(reinterpret_cast<uintptr_t>(user_data)), slot_(stream_slots[number_ % kStreamSlots]) {
        // Revoke clears the number and then waits for the count, so it misses no callback that still saw the number.
        slot_.users.fetch_add(1);
        stream_ = number_ != 0 && slot_.number.load() == number_ ? slot_.stream : nullptr;
    }

    ~StreamUse() { slot_.users.fetch_sub(1); }
    StreamUse(const StreamUse&) = delete;
    StreamUse& operator=(const StreamUse&) = delete;

    // Null after the stream was closed.
    Stream* get() const { return stream_; }

private:
    const uintptr_t number_;
    StreamSlot& slot_;
    Stream* stream_;
};

// One renderer and what its callbacks report.
struct Stream {
    explicit Stream(OhAudioOutput* owner) : output(owner) {}

    OhAudioOutput* const output;
    OH_AudioRenderer* renderer = nullptr;
    OH_AudioStream_SampleFormat format = AUDIOSTREAM_SAMPLE_S16LE;
    // Whether the stream was chosen for its low-latency path.
    bool must_be_fast = false;
    // The engine's frame that the device counts as zero.
    int64_t base_frame = 0;
    int64_t started_ns = 0;

    // Callbacks before the start render nothing.
    std::atomic<bool> open { false };

    // Written by the system's threads.
    std::atomic<int64_t> last_callback_ns { 0 };
    std::atomic<Interruption> interruption { Interruption::kNone };
    std::atomic<int> error { AUDIOSTREAM_SUCCESS };
    std::atomic<bool> route_changed { false };
    std::atomic<bool> fast_status_changed { false };
    bool rendered = false;

    // Used by the monitor thread.
    bool interrupted = false;
    bool fast_checked = false;
    bool described = false;
    // When the measurement of the clock began, and the position at that time, or -1 before the first report.
    int64_t clock_begin_ns = 0;
    int64_t first_position = -1;
    bool position_moved = false;
    int64_t highest_position = 0;
    // Whether the device stood still, which some devices count as if they had played.
    bool stood_still = false;
    int useless_reports = 0;
    int64_t route_check_end_ns = 0;
    uint32_t underflows = 0;

    // The last member, so the callbacks lose the stream before anything else of it is gone.
    StreamRegistration registration { this };
};

void ConvertToInt16(const float* source, int16_t* destination, int32_t samples) {
    for (int32_t index = 0; index < samples; ++index) {
        const float below = source[index] < 1.0f ? source[index] : 1.0f;
        const float limited = below > -1.0f ? below : -1.0f;
        const float scaled = limited * 32767.0f;
        destination[index] = static_cast<int16_t>(static_cast<int32_t>(scaled + (scaled < 0 ? -0.5f : 0.5f)));
    }
}

class OhAudioOutput final : public Output {
public:
    explicit OhAudioOutput(const MajAudioEngineConfig& config)
        : sample_rate_(config.sample_rate > 0 ? config.sample_rate : kDefaultSampleRate),
          low_latency_wanted_(config.low_latency != 0),
          callback_frames_wanted_(std::max(0, config.callback_frames)),
          filter_(sample_rate_) {}

    ~OhAudioOutput() override { Stop(); }

    MajAudioResult Start(OutputSource* source) override {
        source_ = source;
        const Opening opening = OpenStream();
        if (opening == Opening::kNotCreated) {
            return MAJ_AUDIO_ERROR_DEVICE;
        }
        if (opening == Opening::kNotStarted) {
            // The device works but is not available, for example during a call. The monitor goes on trying.
            ScheduleAttempt(MonotonicNow(), kFirstRetryNs);
        }
        monitor_ = std::thread([this] { Monitor(); });
        return MAJ_AUDIO_OK;
    }

    void Stop() override {
        if (!monitor_.joinable()) {
            return;
        }
        {
            const std::lock_guard<std::mutex> lock(mutex_);
            stopping_ = true;
        }
        wake_.notify_one();
        monitor_.join();
    }

    void SetSuspended(bool suspended) override {
        {
            const std::lock_guard<std::mutex> lock(mutex_);
            suspended_ = suspended;
        }
        wake_.notify_one();
    }

    bool GetClock(OutputClock* clock) const override {
        const uint32_t stalls = stalls_.load();
        ClockLine line;
        if (stalls != handled_stalls_.load() || !clock_.Read(&line)) {
            return false;
        }
        clock->time_ns = MonotonicNow();
        if (IsStalled(line, clock->time_ns)) {
            return false;
        }
        // Before that is certain, the line runs on, but nothing can be heard before it was rendered.
        clock->frame = std::min(line.FrameAt(clock->time_ns), static_cast<double>(next_frame_.load(std::memory_order_relaxed)));
        // A callback may just have ended a stall, which makes the line that was read above useless.
        return stalls_.load() == stalls;
    }

    OutputStatus GetStatus() const override {
        return { running_, low_latency_, sample_rate_, callback_frames_, underruns_, reopen_count_ };
    }

private:
    // ------------------------------------------------------------------------------------------- Callbacks of the system

    static OH_AudioData_Callback_Result OnWriteData(OH_AudioRenderer*, void* user_data, void* data, int32_t size) {
        const StreamUse stream(user_data);
        if (stream.get() != nullptr && stream.get()->open) {
            stream.get()->output->Render(*stream.get(), data, size);
        } else {
            std::memset(data, 0, static_cast<size_t>(size));
        }
        return AUDIO_DATA_CALLBACK_RESULT_VALID;
    }

    static void OnInterrupt(OH_AudioRenderer*, void* user_data, OH_AudioInterrupt_ForceType type, OH_AudioInterrupt_Hint hint) {
        const StreamUse use(user_data);
        if (use.get() == nullptr) {
            return;
        }
        std::atomic<Interruption>& interruption = use.get()->interruption;
        // Without force the system only suggests to pause, and a game keeps playing. The end is always a suggestion.
        if (hint == AUDIOSTREAM_INTERRUPT_HINT_RESUME) {
            // The monitor may not have seen the pause yet, and must still learn that the stream stands still.
            Interruption previous = interruption;
            Interruption next;
            do {
                const bool is_new = previous == Interruption::kNone || previous == Interruption::kResumed;
                next = is_new ? Interruption::kResumed : Interruption::kPausedAndResumed;
            } while (!interruption.compare_exchange_weak(previous, next));
        } else if (type == AUDIOSTREAM_INTERRUPT_FORCE && hint == AUDIOSTREAM_INTERRUPT_HINT_PAUSE) {
            interruption = Interruption::kPaused;
        } else if (type == AUDIOSTREAM_INTERRUPT_FORCE && hint == AUDIOSTREAM_INTERRUPT_HINT_STOP) {
            interruption = Interruption::kStopped;
        }
    }

    static void OnError(OH_AudioRenderer*, void* user_data, OH_AudioStream_Result error) {
        const StreamUse stream(user_data);
        if (stream.get() != nullptr) {
            stream.get()->error = error;
        }
    }

    static void OnDeviceChange(OH_AudioRenderer*, void* user_data, OH_AudioStream_DeviceChangeReason) {
        const StreamUse stream(user_data);
        if (stream.get() != nullptr) {
            stream.get()->route_changed = true;
        }
    }

    static void OnFastStatusChange(OH_AudioRenderer*, void* user_data, OH_AudioStream_FastStatus) {
        const StreamUse stream(user_data);
        if (stream.get() != nullptr) {
            stream.get()->fast_status_changed = true;
        }
    }

    void Render(Stream& stream, void* data, int32_t size) {
        const int64_t now = MonotonicNow();
        const bool converts = stream.format == AUDIOSTREAM_SAMPLE_S16LE;
        const int32_t frame_size = kChannels * static_cast<int32_t>(converts ? sizeof(int16_t) : sizeof(float));
        const int32_t frames = size / frame_size;
        int64_t first_frame = next_frame_.load(std::memory_order_relaxed);
        const int64_t playback_end = playback_end_ns_.load(std::memory_order_relaxed);
        int64_t gap_frames = 0;
        if (!stream.rendered) {
            stream.rendered = true;
            if (playback_end != 0 && now > playback_end) {
                gap_frames = FramesIn(now - playback_end);
            }
        } else if (ClockLine line; clock_.Read(&line) && IsStalled(line, now)) {
            // Counted here, because the monitor could miss a short stall. No reader trusts the clock until it has noticed.
            gap_frames = FramesIn(now - playback_end);
            stall_ns_.store(now - playback_end, std::memory_order_relaxed);
            stalls_.fetch_add(1);
        }
        if (converts) {
            auto* destination = static_cast<int16_t*>(data);
            for (int32_t done = 0; done < frames;) {
                const int32_t part = std::min(frames - done, kConversionFrames);
                source_->Render(conversion_, part, first_frame + done, gap_frames);
                gap_frames = 0;
                ConvertToInt16(conversion_, destination + done * kChannels, part * kChannels);
                done += part;
            }
        } else {
            source_->Render(static_cast<float*>(data), frames, first_frame, gap_frames);
        }
        next_frame_.store(first_frame + frames, std::memory_order_relaxed);
        // Whoever sees this value also sees that a stall was counted.
        playback_end_ns_.store(now + frames * kSecond / sample_rate_, std::memory_order_release);
        stream.last_callback_ns.store(now, std::memory_order_relaxed);
    }

    // Returns whether the device stands still: the next callback is long overdue, and all rendered audio was heard. The second
    // condition spares devices that ask for much audio at once and then pause, as Bluetooth ones do.
    bool IsStalled(const ClockLine& line, int64_t now) const {
        return now - playback_end_ns_.load(std::memory_order_acquire) > kInterruptionNs
               && line.FrameAt(now) > static_cast<double>(next_frame_.load(std::memory_order_relaxed));
    }

    int64_t FramesIn(int64_t nanoseconds) const {
        return static_cast<int64_t>(static_cast<double>(nanoseconds) * sample_rate_ / kSecond);
    }

    // ------------------------------------------------------------------------------------------------- Opening and closing

    std::vector<StreamRequest> Requests() const {
        // The normal path defaults to long callbacks; the fast path already uses the period of the device.
        const int32_t normal_frames = callback_frames_wanted_ > 0 ? callback_frames_wanted_ : sample_rate_ / 200;
        if (!low_latency_wanted_) {
            return { { AUDIOSTREAM_SAMPLE_F32LE, AUDIOSTREAM_LATENCY_MODE_NORMAL, normal_frames, false },
                     { AUDIOSTREAM_SAMPLE_S16LE, AUDIOSTREAM_LATENCY_MODE_NORMAL, normal_frames, false } };
        }
        std::vector<StreamRequest> requests;
        if (!fast_refused_) {
            // The fast path of phones often takes only 16-bit samples, so that format comes first.
            requests.push_back({ AUDIOSTREAM_SAMPLE_S16LE, AUDIOSTREAM_LATENCY_MODE_FAST, callback_frames_wanted_, true });
            if (callback_frames_wanted_ > 0) {
                requests.push_back({ AUDIOSTREAM_SAMPLE_S16LE, AUDIOSTREAM_LATENCY_MODE_FAST, 0, true });
            }
        }
        requests.push_back({ AUDIOSTREAM_SAMPLE_F32LE, AUDIOSTREAM_LATENCY_MODE_FAST, normal_frames, false });
        // The low-latency path may exist and still fail to start, so the last requests avoid it.
        requests.push_back({ AUDIOSTREAM_SAMPLE_F32LE, AUDIOSTREAM_LATENCY_MODE_NORMAL, normal_frames, false });
        requests.push_back({ AUDIOSTREAM_SAMPLE_S16LE, AUDIOSTREAM_LATENCY_MODE_NORMAL, normal_frames, false });
        return requests;
    }

    Opening OpenStream() {
        Opening result = Opening::kNotCreated;
        for (const StreamRequest& request : Requests()) {
            std::unique_ptr<Stream> stream = CreateStream(request);
            if (stream == nullptr) {
                continue;
            }
            if (request.must_be_fast && !HasFastMode(*stream)) {
                Report(MAJ_AUDIO_LOG_INFO, "Audio device refused the low-latency path for %s", FormatName(request.format));
                OH_AudioRenderer_Release(stream->renderer);
                continue;
            }
            if (StartStream(std::move(stream))) {
                return Opening::kStarted;
            }
            result = Opening::kNotStarted;
        }
        Report(MAJ_AUDIO_LOG_ERROR, "No audio stream could be %s", result == Opening::kNotStarted ? "started" : "created");
        return result;
    }

    std::unique_ptr<Stream> CreateStream(const StreamRequest& request) {
        OH_AudioStreamBuilder* builder = nullptr;
        if (OH_AudioStreamBuilder_Create(&builder, AUDIOSTREAM_TYPE_RENDERER) != AUDIOSTREAM_SUCCESS || builder == nullptr) {
            return nullptr;
        }
        auto stream = std::make_unique<Stream>(this);
        void* const user_data = stream->registration.user_data();
        stream->format = request.format;
        stream->must_be_fast = request.must_be_fast;
        const bool configured = OH_AudioStreamBuilder_SetSamplingRate(builder, sample_rate_) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetChannelCount(builder, kChannels) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetSampleFormat(builder, request.format) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetEncodingType(builder, AUDIOSTREAM_ENCODING_TYPE_RAW) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetRendererInfo(builder, AUDIOSTREAM_USAGE_GAME) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetLatencyMode(builder, request.latency_mode) == AUDIOSTREAM_SUCCESS
                                && user_data != nullptr && SetCallbacks(builder, user_data);
        if (configured && request.callback_frames > 0) {
            // Only a wish: the stream works with any size, and the log shows the one it got.
            OH_AudioStreamBuilder_SetFrameSizeInCallback(builder, request.callback_frames);
        }
        const OH_AudioStream_Result result =
            configured ? OH_AudioStreamBuilder_GenerateRenderer(builder, &stream->renderer) : AUDIOSTREAM_ERROR_INVALID_PARAM;
        OH_AudioStreamBuilder_Destroy(builder);
        if (result != AUDIOSTREAM_SUCCESS || stream->renderer == nullptr) {
            Report(MAJ_AUDIO_LOG_WARNING, "Creating a %s audio stream failed with error %d", FormatName(request.format), result);
            return nullptr;
        }
        return stream;
    }

    bool SetCallbacks(OH_AudioStreamBuilder* builder, void* user_data) {
        bool succeeded;
        if (newer_.set_interrupt_callback != nullptr && newer_.set_error_callback != nullptr) {
            succeeded = newer_.set_interrupt_callback(builder, OnInterrupt, user_data) == AUDIOSTREAM_SUCCESS
                        && newer_.set_error_callback(builder, OnError, user_data) == AUDIOSTREAM_SUCCESS;
        } else {
            // Of this call and SetRendererWriteDataCallback the later one decides who writes, so this one comes first.
            OH_AudioRenderer_Callbacks callbacks {};
            callbacks.OH_AudioRenderer_OnInterruptEvent = [](OH_AudioRenderer* renderer, void* user_data,
                                                             OH_AudioInterrupt_ForceType type, OH_AudioInterrupt_Hint hint) -> int32_t {
                OnInterrupt(renderer, user_data, type, hint);
                return 0;
            };
            callbacks.OH_AudioRenderer_OnError = [](OH_AudioRenderer* renderer, void* user_data, OH_AudioStream_Result error) -> int32_t {
                OnError(renderer, user_data, error);
                return 0;
            };
            succeeded = OH_AudioStreamBuilder_SetRendererCallback(builder, callbacks, user_data) == AUDIOSTREAM_SUCCESS;
        }
        if (newer_.set_fast_status_callback != nullptr) {
            newer_.set_fast_status_callback(builder, OnFastStatusChange, user_data);
        }
        OH_AudioStreamBuilder_SetRendererOutputDeviceChangeCallback(builder, OnDeviceChange, user_data);
        return succeeded && OH_AudioStreamBuilder_SetRendererWriteDataCallback(builder, OnWriteData, user_data) == AUDIOSTREAM_SUCCESS;
    }

    bool StartStream(std::unique_ptr<Stream> stream) {
        int32_t frames = 0;
        OH_AudioRenderer_GetFrameSizeInCallback(stream->renderer, &frames);
        const bool fast = HasFastMode(*stream);
        stream->base_frame = next_frame_.load(std::memory_order_relaxed);
        stream->started_ns = MonotonicNow();
        stream->clock_begin_ns = stream->started_ns;
        stream->open = true;
        stream_ = std::move(stream);
        const OH_AudioStream_Result result = OH_AudioRenderer_Start(stream_->renderer);
        if (result != AUDIOSTREAM_SUCCESS) {
            Report(MAJ_AUDIO_LOG_WARNING, "Starting the audio stream failed with error %d", result);
            CloseStream();
            return false;
        }
        callback_frames_ = frames;
        low_latency_ = fast;
        running_ = true;
        return true;
    }

    void CloseStream() {
        running_ = false;
        clock_.Clear();
        filter_.Reset();
        stream_->registration.Revoke();
        CountUnderflows();
        OH_AudioRenderer_Stop(stream_->renderer);
        OH_AudioRenderer_Release(stream_->renderer);
        stream_.reset();
    }

    // Returns the mode that the created stream has, which is the first sign of a refused low-latency path.
    static bool HasFastMode(const Stream& stream) {
        OH_AudioStream_LatencyMode mode = AUDIOSTREAM_LATENCY_MODE_NORMAL;
        return OH_AudioRenderer_GetLatencyMode(stream.renderer, &mode) == AUDIOSTREAM_SUCCESS && mode == AUDIOSTREAM_LATENCY_MODE_FAST;
    }

    // Returns whether the running stream really uses the low-latency path, as far as the system can tell.
    bool IsFast(const Stream& stream) const {
        OH_AudioStream_FastStatus status = AUDIOSTREAM_FASTSTATUS_NORMAL;
        if (newer_.get_fast_status != nullptr && newer_.get_fast_status(stream.renderer, &status) == AUDIOSTREAM_SUCCESS) {
            return status == AUDIOSTREAM_FASTSTATUS_FAST;
        }
        return HasFastMode(stream);
    }

    static const char* FormatName(OH_AudioStream_SampleFormat format) {
        return format == AUDIOSTREAM_SAMPLE_F32LE ? "F32LE" : "S16LE";
    }

    // -------------------------------------------------------------------------------------------------------- Monitoring

    void Monitor() {
        // Late samples make the clock worse, but the thread must not compete with those that produce the audio.
        OH_QoS_SetThreadQoS(QOS_USER_INITIATED);
        std::unique_lock<std::mutex> lock(mutex_);
        while (!stopping_) {
            const bool suspended = suspended_;
            lock.unlock();
            const int64_t wait = suspended ? Suspend() : Watch();
            lock.lock();
            wake_.wait_for(lock, std::chrono::nanoseconds(wait), [&] { return stopping_ || suspended_ != suspended; });
        }
        lock.unlock();
        if (stream_ != nullptr) {
            CloseStream();
        }
    }

    // Both functions return the time until the next call.
    int64_t Suspend() {
        if (stream_ != nullptr) {
            CloseStream();
            Report(MAJ_AUDIO_LOG_INFO, "Audio stream closed while the game is suspended");
        }
        retry_delay_ns_ = 0;
        next_attempt_ns_ = 0;
        fast_refused_ = false;
        return kSuspendedIntervalNs;
    }

    int64_t Watch() {
        const int64_t now = MonotonicNow();
        if (stream_ != nullptr) {
            HandleEvents(now);
        }
        if (stream_ == nullptr) {
            if (now < next_attempt_ns_) {
                return next_attempt_ns_ - now;
            }
            if (OpenStream() != Opening::kStarted) {
                ScheduleAttempt(now, 0);
                return kIntervalNs;
            }
            if (reopening_) {
                reopening_ = false;
                ++reopen_count_;
            }
        }
        if (stream_->interrupted) {
            return kIntervalNs;
        }
        if (now - stream_->started_ns > kHealthyNs) {
            retry_delay_ns_ = 0;
        }
        CountUnderflows();
        SampleClock();
        if (now - stream_->clock_begin_ns < kStartPhaseNs) {
            return kStartIntervalNs;
        }
        return kIntervalNs + static_cast<int64_t>(random_() % kIntervalSpreadNs);
    }

    // Closes the stream when something ended it.
    void HandleEvents(int64_t now) {
        Stream& stream = *stream_;
        HandleInterruption(now);
        if (stream_ == nullptr || stream.interrupted) {
            return;
        }
        const int64_t last_sign_of_life = std::max(stream.started_ns, stream.last_callback_ns.load(std::memory_order_relaxed));
        if (stream.error != AUDIOSTREAM_SUCCESS) {
            Lose(now, "the system reported error " + std::to_string(stream.error));
        } else if (now - last_sign_of_life > kStallNs) {
            Lose(now, "the system stopped asking for audio");
        } else if (stream.useless_reports >= kUselessReportsBeforeReopen) {
            // Which frame the device counts from now is unknown, and only a new stream has a known beginning.
            Lose(now, "the position of the device does not fit the audio any more");
        } else if (low_latency_wanted_) {
            CheckFastPath(now);
        }
    }

    void HandleInterruption(int64_t now) {
        Stream& stream = *stream_;
        switch (stream.interruption.exchange(Interruption::kNone)) {
        case Interruption::kPaused:
            Report(MAJ_AUDIO_LOG_INFO, "Audio stream paused by the system");
            stream.interrupted = true;
            running_ = false;
            clock_.Clear();
            next_attempt_ns_ = now + kInterruptionTimeoutNs;
            break;
        case Interruption::kStopped:
            Report(MAJ_AUDIO_LOG_WARNING, "Audio stream stopped by the system");
            CloseStream();
            ScheduleAttempt(now, kStoppedRetryNs);
            return;
        case Interruption::kPausedAndResumed:
            stream.interrupted = true;
            next_attempt_ns_ = now;
            break;
        case Interruption::kResumed:
            if (stream.interrupted) {
                next_attempt_ns_ = now;
            }
            break;
        case Interruption::kNone:
            break;
        }
        if (stream.interrupted && now >= next_attempt_ns_) {
            // A new stream has a clock without the pause. The old one had to stay to receive the end of the interruption.
            Report(MAJ_AUDIO_LOG_INFO, "Audio stream opened again after an interruption");
            CloseStream();
        }
    }

    void CheckFastPath(int64_t now) {
        Stream& stream = *stream_;
        const int64_t age = now - stream.started_ns;
        const bool first_check = !stream.fast_checked && age > kFastCheckDelayNs && stream.last_callback_ns != 0;
        const bool route_changed = stream.route_changed.exchange(false) && age > kRouteSettlingNs;
        if (route_changed) {
            stream.route_check_end_ns = now + kRouteCheckNs;
        }
        const bool checks_route = now < stream.route_check_end_ns;
        if (!first_check && !checks_route && !stream.fast_status_changed.exchange(false)) {
            return;
        }
        const bool fast = IsFast(stream);
        if (fast != low_latency_) {
            Report(MAJ_AUDIO_LOG_INFO, "Audio stream %s the low-latency path", fast ? "entered" : "left");
            low_latency_ = fast;
        }
        stream.fast_checked = stream.fast_checked || first_check;
        if (fast) {
            return;
        }
        if (checks_route) {
            fast_refused_ = false;
            Lose(now, "the new audio route has no low-latency path for it");
        } else if (first_check && stream.must_be_fast) {
            fast_refused_ = true;
            Lose(now, "the low-latency path was refused after the start");
        }
    }

    void Lose(int64_t now, const std::string& reason) {
        Report(MAJ_AUDIO_LOG_WARNING, "Audio stream is opened again: %s", reason.c_str());
        CloseStream();
        reopening_ = true;
        ScheduleAttempt(now, 0);
    }

    // The first attempt after a healthy time is immediate; each further one waits longer.
    void ScheduleAttempt(int64_t now, int64_t shortest_delay) {
        next_attempt_ns_ = now + std::max(retry_delay_ns_, shortest_delay);
        retry_delay_ns_ = std::clamp(retry_delay_ns_ * 2, kFirstRetryNs, kLongestRetryNs);
    }

    void CountUnderflows() {
        uint32_t count = 0;
        if (OH_AudioRenderer_GetUnderflowCount(stream_->renderer, &count) == AUDIOSTREAM_SUCCESS && count > stream_->underflows) {
            underruns_ += static_cast<int32_t>(count - stream_->underflows);
            stream_->underflows = count;
        }
    }

    void SampleClock() {
        Stream& stream = *stream_;
        const uint32_t stalls = stalls_.load();
        if (stalls != handled_stalls_) {
            Report(MAJ_AUDIO_LOG_WARNING, "Audio stream stood still for %.0f ms",
                   static_cast<double>(stall_ns_.load(std::memory_order_relaxed)) / kMillisecond);
            MeasureClockAgain();
            stream.stood_still = true;
            handled_stalls_ = stalls;
        }
        ClockLine line;
        if (clock_.Read(&line) && IsStalled(line, MonotonicNow())) {
            // The reports of a device that stands still would move the line to where it stands.
            return;
        }
        int64_t position = 0;
        int64_t time = 0;
        const OH_AudioStream_Result result =
            newer_.get_timestamp_info != nullptr
                ? newer_.get_timestamp_info(stream.renderer, &position, &time)
                : OH_AudioRenderer_GetTimestamp(stream.renderer, CLOCK_MONOTONIC, &position, &time);
        if (result == AUDIOSTREAM_SUCCESS && position > 0 && time > 0) {
            AddClockReport(stream, position, time);
        }
        const int64_t now = MonotonicNow();
        const bool known = filter_.ready() && now - stream.clock_begin_ns > kShortestUnknownNs;
        if (known) {
            clock_.Publish(filter_.Follow(now));
        }
        if (!stream.described && (known || now - stream.started_ns > kSecond)) {
            stream.described = true;
            Describe(stream, now);
        }
    }

    void AddClockReport(Stream& stream, int64_t position, int64_t time) {
        // The position stands still until the device really plays.
        if (stream.first_position < 0) {
            stream.first_position = position;
        }
        stream.position_moved = stream.position_moved || position != stream.first_position;
        if (!stream.position_moved) {
            return;
        }
        const bool restarted = position < stream.highest_position - sample_rate_ / 10;
        const bool counted_silence = stream.stood_still && stream.base_frame + position > next_frame_.load(std::memory_order_relaxed);
        if (restarted || counted_silence) {
            ++stream.useless_reports;
            return;
        }
        stream.useless_reports = 0;
        stream.highest_position = std::max(stream.highest_position, position);
        const double jump = filter_.Add(static_cast<double>(stream.base_frame + position), time);
        if (std::abs(jump) > static_cast<double>(FramesIn(kInterruptionNs))) {
            // The device paused with audio in its buffers, or another route has another latency.
            Report(MAJ_AUDIO_LOG_WARNING, "Audio stream jumped by %.0f ms", jump * 1000 / sample_rate_);
            MeasureClockAgain();
        }
    }

    // Makes the position unknown until the device has reported a new one several times.
    void MeasureClockAgain() {
        clock_.Clear();
        filter_.Reset();
        stream_->clock_begin_ns = MonotonicNow();
        stream_->first_position = -1;
        stream_->position_moved = false;
    }

    // Logs what the device really gave, which is the only evidence of the path that a phone chose.
    void Describe(const Stream& stream, int64_t now) {
        int32_t total_ms = -1;
        int32_t hardware_ms = -1;
        if (newer_.get_latency != nullptr) {
            newer_.get_latency(stream.renderer, AUDIOSTREAM_LATENCY_TYPE_ALL, &total_ms);
            newer_.get_latency(stream.renderer, AUDIOSTREAM_LATENCY_TYPE_HARDWARE, &hardware_ms);
        }
        OH_AudioStream_FastStatus status = AUDIOSTREAM_FASTSTATUS_NORMAL;
        const bool has_status =
            newer_.get_fast_status != nullptr && newer_.get_fast_status(stream.renderer, &status) == AUDIOSTREAM_SUCCESS;
        char measured[32] = "unknown";
        ClockLine line;
        if (clock_.Read(&line)) {
            const double waiting = static_cast<double>(next_frame_.load(std::memory_order_relaxed)) - line.FrameAt(now);
            std::snprintf(measured, sizeof(measured), "%.1f ms", waiting * 1000 / sample_rate_);
        }
        Report(MAJ_AUDIO_LOG_INFO,
               "Audio stream: %s, %d Hz, latency mode %s, fast status %s, %d frames per callback, latency %d ms (hardware %d ms), "
               "measured %s",
               FormatName(stream.format), sample_rate_, HasFastMode(stream) ? "fast" : "normal",
               !has_status                              ? "unknown"
               : status == AUDIOSTREAM_FASTSTATUS_FAST ? "fast"
                                                        : "normal",
               callback_frames_.load(), total_ms, hardware_ms, measured);
    }

    const int32_t sample_rate_;
    const bool low_latency_wanted_;
    const int32_t callback_frames_wanted_;
    const NewerFunctions newer_;
    OutputSource* source_ = nullptr;

    // Used by the audio thread. A stream's callbacks end before those of the next one begin.
    float conversion_[kConversionFrames * kChannels];
    std::atomic<int64_t> next_frame_ { 0 };
    // When the last rendered frame would end if the callbacks were exactly on time.
    std::atomic<int64_t> playback_end_ns_ { 0 };
    // The stalls that callbacks ended, the length of the last one, and how many of them the monitor has handled.
    std::atomic<uint32_t> stalls_ { 0 };
    std::atomic<int64_t> stall_ns_ { 0 };
    std::atomic<uint32_t> handled_stalls_ { 0 };

    // Used by the monitor thread, and by Start before that thread exists.
    std::unique_ptr<Stream> stream_;
    ClockFilter filter_;
    std::minstd_rand random_;
    int64_t next_attempt_ns_ = 0;
    int64_t retry_delay_ns_ = 0;
    bool reopening_ = false;
    // The current route turned out to have no low-latency path although the stream was created with it.
    bool fast_refused_ = false;

    PublishedClock clock_;
    std::atomic<bool> running_ { false };
    std::atomic<bool> low_latency_ { false };
    std::atomic<int32_t> callback_frames_ { 0 };
    std::atomic<int32_t> underruns_ { 0 };
    std::atomic<int32_t> reopen_count_ { 0 };

    std::thread monitor_;
    std::mutex mutex_;
    std::condition_variable wake_;
    bool stopping_ = false;
    bool suspended_ = false;
};

} // namespace

std::unique_ptr<Output> CreateDeviceOutput(const MajAudioEngineConfig& config) {
    return std::make_unique<OhAudioOutput>(config);
}

} // namespace maj_audio

#endif
