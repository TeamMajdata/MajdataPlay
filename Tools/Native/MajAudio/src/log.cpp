#include "log.h"

#include <algorithm>
#include <cstdarg>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>

namespace maj_audio {
namespace {

constexpr size_t kMaximumMessages = 256;
constexpr size_t kMaximumLength = 1024;

struct Message {
    MajAudioLogLevel level;
    std::string text;
};

struct LogQueue {
    std::mutex mutex;
    std::deque<Message> messages;
};

LogQueue& Queue() {
    // Never destroyed, because worker threads may still log while the process ends.
    static LogQueue* const queue = new LogQueue;
    return *queue;
}

// Shortens a length so that it does not end inside a UTF-8 sequence.
size_t CutUtf8(const std::string& text, size_t length) {
    if (length >= text.size()) {
        return text.size();
    }
    while (length > 0 && (static_cast<unsigned char>(text[length]) & 0xC0) == 0x80) {
        --length;
    }
    return length;
}

} // namespace

void Log(MajAudioLogLevel level, const char* format, ...) {
    char text[kMaximumLength];
    va_list arguments;
    va_start(arguments, format);
    const int length = std::vsnprintf(text, sizeof(text), format, arguments);
    va_end(arguments);
    if (length < 0) {
        return;
    }
    LogQueue& queue = Queue();
    std::lock_guard<std::mutex> lock(queue.mutex);
    if (queue.messages.size() == kMaximumMessages) {
        queue.messages.pop_front();
    }
    queue.messages.push_back({ level, text });
}

} // namespace maj_audio

int32_t MajAudio_ReadLog(int32_t* level, char* text, int32_t capacity) {
    if (!text || capacity < 1) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    text[0] = '\0';
    maj_audio::LogQueue& queue = maj_audio::Queue();
    std::lock_guard<std::mutex> lock(queue.mutex);
    if (queue.messages.empty()) {
        return 0;
    }
    const maj_audio::Message& message = queue.messages.front();
    const size_t length = maj_audio::CutUtf8(message.text, static_cast<size_t>(capacity) - 1);
    std::memcpy(text, message.text.data(), length);
    text[length] = '\0';
    if (level) {
        *level = message.level;
    }
    queue.messages.pop_front();
    return static_cast<int32_t>(length);
}
