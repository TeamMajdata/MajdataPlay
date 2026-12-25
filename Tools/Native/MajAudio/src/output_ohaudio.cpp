// The device output of OpenHarmony: one OHAudio stream that a monitor thread watches and replaces when it fails.
#include "output.h"

// The host test compiles this file against a simulated OHAudio library.
#if defined(__OHOS__) || defined(MAJ_AUDIO_FAKE_OHAUDIO)

#include <algorithm>
#include <atomic>
#include <chrono>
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
constexpr int64_t kStallNs = kSecond;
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
constexpr int kBackwardReportsBeforeReopen = 5;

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

enum class Interruption { kNone, kPaused, kStopped, kResumed };

class OhAudioOutput;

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

    // Written by the system's threads. The callbacks render only while the stream is open.
    std::atomic<bool> open { false };
    std::atomic<int> running_callbacks { 0 };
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
    bool position_moved = false;
    int64_t highest_position = 0;
    int backward_reports = 0;
    int64_t route_check_end_ns = 0;
    uint32_t underflows = 0;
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
        if (!OpenStream()) {
            return MAJ_AUDIO_ERROR_DEVICE;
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
        ClockLine line;
        if (!clock_.Read(&line)) {
            return false;
        }
        clock->time_ns = MonotonicNow();
        // While the device stalls, the line runs on, but nothing can be heard before it was rendered.
        clock->frame = std::min(line.FrameAt(clock->time_ns), static_cast<double>(next_frame_.load(std::memory_order_relaxed)));
        return true;
    }

    OutputStatus GetStatus() const override {
        return { running_, low_latency_, sample_rate_, callback_frames_, underruns_, reopen_count_ };
    }

private:
    // ------------------------------------------------------------------------------------------- Callbacks of the system

    static OH_AudioData_Callback_Result OnWriteData(OH_AudioRenderer*, void* user_data, void* data, int32_t size) {
        Stream& stream = *static_cast<Stream*>(user_data);
        // CloseStream clears the flag and then waits for the count, so it misses no callback that saw the flag set.
        stream.running_callbacks.fetch_add(1);
        if (stream.open.load()) {
            stream.output->Render(stream, data, size);
        } else {
            std::memset(data, 0, static_cast<size_t>(size));
        }
        stream.running_callbacks.fetch_sub(1);
        return AUDIO_DATA_CALLBACK_RESULT_VALID;
    }

    static void OnInterrupt(OH_AudioRenderer*, void* user_data, OH_AudioInterrupt_ForceType type, OH_AudioInterrupt_Hint hint) {
        Stream& stream = *static_cast<Stream*>(user_data);
        // Without force the system only suggests to pause, and a game keeps playing. The end is always a suggestion.
        if (hint == AUDIOSTREAM_INTERRUPT_HINT_RESUME) {
            stream.interruption = Interruption::kResumed;
        } else if (type == AUDIOSTREAM_INTERRUPT_FORCE && hint == AUDIOSTREAM_INTERRUPT_HINT_PAUSE) {
            stream.interruption = Interruption::kPaused;
        } else if (type == AUDIOSTREAM_INTERRUPT_FORCE && hint == AUDIOSTREAM_INTERRUPT_HINT_STOP) {
            stream.interruption = Interruption::kStopped;
        }
    }

    static void OnError(OH_AudioRenderer*, void* user_data, OH_AudioStream_Result error) {
        static_cast<Stream*>(user_data)->error = error;
    }

    static void OnDeviceChange(OH_AudioRenderer*, void* user_data, OH_AudioStream_DeviceChangeReason) {
        static_cast<Stream*>(user_data)->route_changed = true;
    }

    static void OnFastStatusChange(OH_AudioRenderer*, void* user_data, OH_AudioStream_FastStatus) {
        static_cast<Stream*>(user_data)->fast_status_changed = true;
    }

    void Render(Stream& stream, void* data, int32_t size) {
        const int64_t now = MonotonicNow();
        const bool converts = stream.format == AUDIOSTREAM_SAMPLE_S16LE;
        const int32_t frame_size = kChannels * static_cast<int32_t>(converts ? sizeof(int16_t) : sizeof(float));
        const int32_t frames = size / frame_size;
        int64_t first_frame = next_frame_.load(std::memory_order_relaxed);
        int64_t gap_frames = 0;
        if (!stream.rendered) {
            stream.rendered = true;
            const int64_t playback_end = playback_end_ns_.load(std::memory_order_relaxed);
            if (playback_end != 0 && now > playback_end) {
                gap_frames = FramesIn(now - playback_end);
            }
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
        playback_end_ns_.store(now + frames * kSecond / sample_rate_, std::memory_order_relaxed);
        stream.last_callback_ns.store(now, std::memory_order_relaxed);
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
        requests.push_back({ AUDIOSTREAM_SAMPLE_S16LE, AUDIOSTREAM_LATENCY_MODE_FAST, normal_frames, false });
        return requests;
    }

    bool OpenStream() {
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
            return StartStream(std::move(stream));
        }
        Report(MAJ_AUDIO_LOG_ERROR, "No audio stream could be created");
        return false;
    }

    std::unique_ptr<Stream> CreateStream(const StreamRequest& request) {
        OH_AudioStreamBuilder* builder = nullptr;
        if (OH_AudioStreamBuilder_Create(&builder, AUDIOSTREAM_TYPE_RENDERER) != AUDIOSTREAM_SUCCESS || builder == nullptr) {
            return nullptr;
        }
        auto stream = std::make_unique<Stream>(this);
        stream->format = request.format;
        stream->must_be_fast = request.must_be_fast;
        const bool configured = OH_AudioStreamBuilder_SetSamplingRate(builder, sample_rate_) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetChannelCount(builder, kChannels) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetSampleFormat(builder, request.format) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetEncodingType(builder, AUDIOSTREAM_ENCODING_TYPE_RAW) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetRendererInfo(builder, AUDIOSTREAM_USAGE_GAME) == AUDIOSTREAM_SUCCESS
                                && OH_AudioStreamBuilder_SetLatencyMode(builder, request.latency_mode) == AUDIOSTREAM_SUCCESS
                                && SetCallbacks(builder, stream.get());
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

    bool SetCallbacks(OH_AudioStreamBuilder* builder, Stream* stream) {
        bool succeeded;
        if (newer_.set_interrupt_callback != nullptr && newer_.set_error_callback != nullptr) {
            succeeded = newer_.set_interrupt_callback(builder, OnInterrupt, stream) == AUDIOSTREAM_SUCCESS
                        && newer_.set_error_callback(builder, OnError, stream) == AUDIOSTREAM_SUCCESS;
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
            succeeded = OH_AudioStreamBuilder_SetRendererCallback(builder, callbacks, stream) == AUDIOSTREAM_SUCCESS;
        }
        if (newer_.set_fast_status_callback != nullptr) {
            newer_.set_fast_status_callback(builder, OnFastStatusChange, stream);
        }
        OH_AudioStreamBuilder_SetRendererOutputDeviceChangeCallback(builder, OnDeviceChange, stream);
        return succeeded && OH_AudioStreamBuilder_SetRendererWriteDataCallback(builder, OnWriteData, stream) == AUDIOSTREAM_SUCCESS;
    }

    bool StartStream(std::unique_ptr<Stream> stream) {
        int32_t frames = 0;
        OH_AudioRenderer_GetFrameSizeInCallback(stream->renderer, &frames);
        callback_frames_ = frames;
        low_latency_ = HasFastMode(*stream);
        stream->base_frame = next_frame_.load(std::memory_order_relaxed);
        stream->started_ns = MonotonicNow();
        stream->open = true;
        stream_ = std::move(stream);
        const OH_AudioStream_Result result = OH_AudioRenderer_Start(stream_->renderer);
        if (result != AUDIOSTREAM_SUCCESS) {
            Report(MAJ_AUDIO_LOG_WARNING, "Starting the audio stream failed with error %d", result);
            CloseStream();
            return false;
        }
        running_ = true;
        return true;
    }

    void CloseStream() {
        running_ = false;
        clock_.Clear();
        filter_.Reset();
        stream_->open = false;
        while (stream_->running_callbacks.load() != 0) {
            std::this_thread::sleep_for(std::chrono::microseconds(200));
        }
        CountUnderflows();
        OH_AudioRenderer_Stop(stream_->renderer);
        OH_AudioRenderer_Release(stream_->renderer);
        // A callback that the system delivers late still finds its stream.
        closed_stream_ = std::move(stream_);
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
            if (!OpenStream()) {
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
        if (now - stream_->started_ns < kStartPhaseNs) {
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
        } else if (stream.backward_reports >= kBackwardReportsBeforeReopen) {
            // Which frame the new count starts at is unknown, and only a new stream has a known beginning.
            Lose(now, "the device restarted its position");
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
        if (filter_.ready()) {
            clock_.Publish(filter_.Follow(now));
        }
        if (!stream.described && (filter_.ready() || now - stream.started_ns > kSecond)) {
            stream.described = true;
            Describe(stream, now);
        }
    }

    void AddClockReport(Stream& stream, int64_t position, int64_t time) {
        // The position stands still until the device really plays.
        if (stream.highest_position == 0) {
            stream.highest_position = position;
        }
        stream.position_moved = stream.position_moved || position != stream.highest_position;
        if (!stream.position_moved) {
            return;
        }
        if (position < stream.highest_position - sample_rate_ / 10) {
            ++stream.backward_reports;
            return;
        }
        stream.backward_reports = 0;
        stream.highest_position = std::max(stream.highest_position, position);
        filter_.Add(static_cast<double>(stream.base_frame + position), time);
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

    // Used by the monitor thread, and by Start before that thread exists.
    std::unique_ptr<Stream> stream_;
    std::unique_ptr<Stream> closed_stream_;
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
