#include "channel_blocks.h"

#include <new>

namespace maj_audio {

bool BlockQueue::Allocate(uint32_t capacity) {
    capacity_ = capacity;
    blocks_.reset(new (std::nothrow) AudioBlock[capacity]);
    return allocated();
}

AudioBlock* BlockQueue::Writable() {
    const uint64_t written = written_.load(std::memory_order_relaxed);
    if (written - read_.load(std::memory_order_acquire) == capacity_) {
        return nullptr;
    }
    return &blocks_[written % capacity_];
}

void BlockQueue::Push() {
    written_.store(written_.load(std::memory_order_relaxed) + 1, std::memory_order_release);
}

AudioBlock* BlockQueue::At(uint32_t index) {
    const uint64_t read = read_.load(std::memory_order_relaxed);
    if (read + index >= written_.load(std::memory_order_acquire)) {
        return nullptr;
    }
    return &blocks_[(read + index) % capacity_];
}

void BlockQueue::Pop() {
    read_.store(read_.load(std::memory_order_relaxed) + 1, std::memory_order_release);
}

uint32_t BlockQueue::size() const {
    const uint64_t read = read_.load(std::memory_order_acquire);
    return static_cast<uint32_t>(written_.load(std::memory_order_acquire) - read);
}

} // namespace maj_audio
