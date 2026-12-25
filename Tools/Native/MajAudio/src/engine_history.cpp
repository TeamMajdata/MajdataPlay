#include "engine_history.h"

#include <cmath>
#include <new>

namespace maj_audio {
namespace {

// Positions that agree this well need no entry of their own. A frame has about 20 microseconds.
constexpr double kToleranceFrames = 0.01;

} // namespace

PositionHistory::PositionHistory(uint32_t capacity) : capacity_(capacity), entries_(new (std::nothrow) Entry[capacity]) {
    if (entries_) {
        Push(0, 0, 0, false);
    }
}

void PositionHistory::Push(int64_t frame, double position, double rate, bool start) {
    const uint64_t count = count_.load(std::memory_order_relaxed);
    if (count > 0 && !start && rate == latest_.rate) {
        const double expected = latest_.position + static_cast<double>(frame - latest_.frame) * latest_.rate;
        if (std::abs(expected - position) < kToleranceFrames) {
            return;
        }
    }
    latest_ = { frame, position, rate, start };

    // A reader that sees any of the new values also sees that the entry was invalidated before, because each of them is
    // released after that and acquired before the reader checks the number again.
    Entry& entry = entries_[count & (capacity_ - 1)];
    entry.number.store(0, std::memory_order_relaxed);
    entry.frame.store(frame, std::memory_order_release);
    entry.position.store(position, std::memory_order_release);
    entry.rate.store(rate, std::memory_order_release);
    entry.start.store(start, std::memory_order_release);
    entry.number.store(count + 1, std::memory_order_release);
    count_.store(count + 1, std::memory_order_release);
}

bool PositionHistory::Read(uint64_t number, Values* values) const {
    const Entry& entry = entries_[(number - 1) & (capacity_ - 1)];
    if (entry.number.load(std::memory_order_acquire) != number) {
        return false;
    }
    values->frame = entry.frame.load(std::memory_order_acquire);
    values->position = entry.position.load(std::memory_order_acquire);
    values->rate = entry.rate.load(std::memory_order_acquire);
    values->start = entry.start.load(std::memory_order_acquire);
    return entry.number.load(std::memory_order_relaxed) == number;
}

double PositionHistory::PositionAt(double frame) const {
    while (true) {
        const uint64_t newest = count_.load(std::memory_order_acquire);
        const uint64_t oldest = newest > capacity_ ? newest - capacity_ + 1 : 1;
        Values values {};
        double earliest = 0;
        bool found_any = false;
        for (uint64_t number = newest; number >= oldest && Read(number, &values); --number) {
            const double elapsed = frame - static_cast<double>(values.frame);
            if (elapsed >= 0) {
                return values.position + elapsed * values.rate;
            }
            if (values.start) {
                return values.position;
            }
            earliest = values.position;
            found_any = true;
        }
        if (found_any) {
            return earliest;
        }
        // The audio thread overwrote all of them while this thread was suspended.
    }
}

} // namespace maj_audio
