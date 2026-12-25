#pragma once

#include <array>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <memory>
#include <new>

namespace maj {
// SPSC. The device thread owns write/cursor. The recorder's serialized
// reader holds the front block until it has copied the samples out.
class AudioQueue {
public:
    struct Block {
        uint32_t start;
        uint32_t bytes;
        double time;
        double latency;
    };

    explicit AudioQueue(uint32_t bytes) {
        // Power-of-two storage keeps the mapping valid across uint32_t wrap.
        if (!bytes || bytes > (1u << 29))
            return;
        capacity = 1;
        while (capacity < bytes)
            capacity <<= 1;
        samples.reset(new (std::nothrow) uint8_t[capacity]());
    }

    bool valid() const { return samples != nullptr; }

    // Reset only with capture stopped and the reader locked out.
    void reset() {
        write.store(0);
        read.store(0);
        cursor = 0;
    }

    bool push(const void* source, uint32_t bytes, double time, double latency) {
        const uint32_t next = write.load(std::memory_order_relaxed);
        const uint32_t first = read.load(std::memory_order_acquire);
        if (!source || !bytes || bytes > capacity || next - first == blocks.size())
            return false;

        // Pad at wrap so each returned sample range stays contiguous. The
        // oldest live block bounds storage even while a reader is suspended.
        const uint32_t room = capacity - (cursor & (capacity - 1));
        const uint32_t start = room < bytes ? cursor + room : cursor;
        if (first != next && start - blocks[first % blocks.size()].start > capacity - bytes)
            return false;
        std::memcpy(address(start), source, bytes);
        blocks[next % blocks.size()] = {start, bytes, time, latency};
        cursor = start + bytes;
        write.store(next + 1, std::memory_order_release);
        return true;
    }

    // The consumer can inspect later timestamps without releasing the head.
    const Block* front(uint32_t offset = 0) const {
        const uint32_t first = read.load(std::memory_order_relaxed);
        if (offset >= write.load(std::memory_order_acquire) - first)
            return nullptr;
        return &blocks[(first + offset) % blocks.size()];
    }

    const void* data(const Block& block) const { return address(block.start); }

    void pop() {
        read.store(read.load(std::memory_order_relaxed) + 1, std::memory_order_release);
    }

private:
    uint8_t* address(uint32_t start) const { return samples.get() + (start & (capacity - 1)); }
    static_assert(std::atomic<uint32_t>::is_always_lock_free, "Audio indices must be lock-free");
    // Four seconds of metadata even with a device period of one millisecond.
    std::array<Block, 4096> blocks;
    std::unique_ptr<uint8_t[]> samples;
    uint32_t capacity = 0;
    uint32_t cursor = 0;
    std::atomic<uint32_t> write{0};
    std::atomic<uint32_t> read{0};
};
} // namespace maj
