#pragma once
#include <algorithm>
#include <array>
#include <atomic>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <mutex>
#ifdef __ANDROID__
#include <android/log.h>
#endif

namespace maj {
// Stable negative results across the C ABI. Positive values remain generation
// tokens on open and packet counts on close. Zero denotes no recorded fault.
enum class SurfaceError : int {
    NoSession = -2,
    ReleaseTimeout = -3,
    Configuration = -4,
    SetupException = -5,
    DeviceUnavailable = -10,
    SessionBusy = -11,
    CodecUnavailable = -12,
    LibraryVersion = -13,
    CodecSetup = -14,
    NoWindow = -15,
    Allocation = -16,
    CodecOpen = -17,
    Swapchain = -20,
    Acquire = -21,
    SourceProbe = -22,
    TextureAccess = -23,
    CommandBuffer = -24,
    SourceChanged = -25,
    QueueSubmit = -26,
    Present = -27,
    DeviceReset = -28,
    QueueRelease = -29,
    Receive = -30,
    ParameterSets = -31,
    PacketOrder = -32,
    PacketCount = -33,
    SignalEnd = -34,
    Drain = -35,
    Extract = -36,
    Header = -37,
    Mux = -38,
    Trailer = -39,
    OutputIo = -40,
    NoOutput = -41
};

// Preserve logcat output while forwarding a bounded copy to the main thread.
// Never retain managed pointers or call into Unity from a native callback.
class LogBuffer {
    struct Entry {
        char message[512];
        int warning;
    };
    std::array<Entry, 32> entries{};
    size_t first = 0, count = 0;
    std::mutex mutex;

  public:
    void write(bool warning, const char* format, ...) __attribute__((format(printf, 3, 4))) {
        Entry entry{};
        entry.warning = warning ? 1 : 0;
        va_list args;
        va_start(args, format);
        vsnprintf(entry.message, sizeof(entry.message), format, args);
        va_end(args);
#ifdef __ANDROID__
        __android_log_write(warning ? ANDROID_LOG_WARN : ANDROID_LOG_INFO, "MajSurface", entry.message);
#endif
        std::lock_guard<std::mutex> lock(mutex);
        entries[(first + count) % entries.size()] = entry;
        if (count < entries.size())
            ++count;
        else
            first = (first + 1) % entries.size();
    }

    int read(char* destination, int capacity, int* warning) {
        if (!destination || capacity <= 0 || !warning)
            return 0;
        std::lock_guard<std::mutex> lock(mutex);
        if (!count)
            return 0;
        const auto& entry = entries[first];
        auto bytes = std::min(strlen(entry.message), static_cast<size_t>(capacity));
        memcpy(destination, entry.message, bytes);
        *warning = entry.warning;
        first = (first + 1) % entries.size();
        --count;
        return static_cast<int>(bytes);
    }
};

inline LogBuffer messages;
#define LOG(...) ::maj::messages.write(false, __VA_ARGS__)

// One session has exactly one root cause, even when the render, acquire and
// packet workers all observe a failure before teardown finishes.
class CaptureFailure {
    std::atomic<int> value{0};

  public:
    int code() const { return value.load(); }

    bool fail(SurfaceError reason, const char* stage, int detail = 0, const char* text = "") {
        int clear = 0;
        if (value.compare_exchange_strong(clear, static_cast<int>(reason)))
            messages.write(true, "Failure code=%d stage=%s detail=%d %s", code(), stage, detail, text);
        return false;
    }
};
} // namespace maj
