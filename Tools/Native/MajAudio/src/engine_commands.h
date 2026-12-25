// Commands from any thread to the audio thread.
#pragma once

#include <atomic>
#include <cstdint>
#include <memory>

namespace maj_audio {

class Channel;
class Recorder;

enum class CommandType : uint8_t {
    kPlay,
    kPause,
    kSeek,
    kVolume,
    // Reaches the worker of a stream when it is submitted; the audio thread has nothing to do.
    kSpeed,
    kLoop,
    kMasterVolume,
    kOutputMatrix,
    kRecord
};

struct Command {
    CommandType type;
    // Play: return to the start first. Seek: the channel is playing. Loop: the new state.
    bool flag;
    // Increases with every command, so it also tells apart what a stream decoded before and after a seek.
    uint64_t serial;
    // Equal for commands that were submitted together.
    uint64_t group;
    Channel* channel;
    Recorder* recorder;
    // Seek: the target in frames of the timeline. Record: the time of the start in nanoseconds.
    int64_t target;
    float values[4];
};

// A bounded queue. Producers must exclude each other; the audio thread is the only consumer.
class CommandQueue {
public:
    static constexpr int kCapacity = 2048;

    bool Allocate();
    // Makes all commands visible at once, or none of them when they do not fit.
    bool Publish(const Command* commands, int count);
    // Calls the handler for every command that was published before the call.
    template <typename Handler>
    void Drain(Handler&& handler) {
        const uint64_t end = written_.load(std::memory_order_acquire);
        uint64_t index = read_.load(std::memory_order_relaxed);
        for (; index != end; ++index) {
            handler(commands_[index % kCapacity]);
        }
        read_.store(index, std::memory_order_release);
    }

private:
    std::unique_ptr<Command[]> commands_;
    std::atomic<uint64_t> written_ { 0 };
    std::atomic<uint64_t> read_ { 0 };
};

} // namespace maj_audio
