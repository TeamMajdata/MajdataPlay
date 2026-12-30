#include "engine_commands.h"

#include <new>

namespace maj_audio {

bool CommandQueue::Allocate() {
    commands_.reset(new (std::nothrow) Command[kCapacity]);
    return commands_ != nullptr;
}

bool CommandQueue::Publish(const Command* commands, int count) {
    const uint64_t start = written_.load(std::memory_order_relaxed);
    const uint64_t used = start - read_.load(std::memory_order_acquire);
    if (used + static_cast<uint64_t>(count) > kCapacity) {
        return false;
    }
    for (int i = 0; i < count; ++i) {
        commands_[(start + static_cast<uint64_t>(i)) % kCapacity] = commands[i];
    }
    written_.store(start + static_cast<uint64_t>(count), std::memory_order_release);
    return true;
}

} // namespace maj_audio
