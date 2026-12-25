#include "../src/AudioQueue.hpp"
#include <cassert>
#include <cstdio>
#include <thread>
#include <vector>

using maj::AudioQueue;

static void check(AudioQueue& q, const uint8_t* ref, uint32_t size, double t) {
    auto* item = q.front();
    assert(item && item->bytes == size && item->time == t && item->latency == .025);
    assert(std::memcmp(q.data(*item), ref, size) == 0);
    q.pop();
}

int main() {
    std::array<uint8_t, 33> ref{};
    for (uint32_t i = 0; i < ref.size(); ++i)
        ref[i] = uint8_t(i + 1);
    AudioQueue q(32);
    assert(q.valid() && !q.front());
    assert(!q.push(nullptr, 4, 0, 0) && !q.push(ref.data(), 0, 0, 0));
    assert(!q.push(ref.data(), 33, 0, 0));
    assert(q.push(ref.data(), 14, 1, .025));
    assert(q.push(ref.data() + 1, 12, 2, .025));
    assert(!q.push(ref.data(), 12, 3, .025));
    check(q, ref.data(), 14, 1);
    assert(q.push(ref.data() + 2, 12, 3, .025));
    check(q, ref.data() + 1, 12, 2);
    check(q, ref.data() + 2, 12, 3);
    assert(!q.front() && q.push(ref.data(), 32, 4, .025));
    q.reset();
    assert(!q.front());
    AudioQueue smallBlocks(16384);
    for (int i = 0; i < 4096; ++i)
        assert(smallBlocks.push(ref.data(), 1, i, .025));
    assert(!smallBlocks.push(ref.data(), 1, 0, .025));
    for (int i = 0; i < 4096; ++i)
        check(smallBlocks, ref.data(), 1, i);

    // Pass the 32-bit byte cursor through zero with varying unaligned lengths.
    AudioQueue live(65536);
    constexpr int updates = 1200000;
    std::thread worker([&live] {
        std::vector<uint8_t> packet(8192);
        for (int i = 1; i <= updates; ++i) {
            uint32_t len = 2048 + (i * 37) % 6144;
            memset(packet.data(), i & 255, len);
            while (!live.push(packet.data(), len, i, .025))
                std::this_thread::yield();
        }
    });
    std::vector<uint8_t> expected(8192);
    for (int i = 1; i <= updates; ++i) {
        uint32_t len = 2048 + (i * 37) % 6144;
        memset(expected.data(), i & 255, len);
        while (!live.front())
            std::this_thread::yield();
        check(live, expected.data(), len, i);
    }
    worker.join();
    assert(!live.front());
    std::puts("PASS: queue bounds, restart, backpressure, contiguous wrap and 1,200,000 concurrent blocks");
}
