// Where a channel was on its timeline at every recent output frame.
#pragma once

#include <atomic>
#include <cstdint>
#include <memory>

namespace maj_audio {

// Written by the audio thread, read by any thread. Neither ever waits for the other.
class PositionHistory {
public:
    // The capacity is the number of changes that can be remembered; it must be a power of two.
    explicit PositionHistory(uint32_t capacity);

    bool allocated() const { return entries_ != nullptr; }

    // Says that the position moves by rate source frames per output frame from this output frame on. Start marks the
    // beginning of playback after a Play command, as opposed to a seek, a loop or a resumed starvation.
    void Push(int64_t frame, double position, double rate, bool start);

    // Gets the position that belongs to an output frame. When playback starts only after that frame, gets the position where
    // it will start, because nobody wants to know where the channel was before.
    double PositionAt(double frame) const;

private:
    struct Entry {
        // The number of the push that wrote the entry, or zero while it changes.
        std::atomic<uint64_t> number { 0 };
        std::atomic<int64_t> frame { 0 };
        std::atomic<double> position { 0 };
        std::atomic<double> rate { 0 };
        std::atomic<bool> start { false };
    };

    struct Values {
        int64_t frame;
        double position;
        double rate;
        bool start;
    };

    // Returns false when the entry has been overwritten.
    bool Read(uint64_t number, Values* values) const;

    const uint32_t capacity_;
    std::unique_ptr<Entry[]> entries_;
    std::atomic<uint64_t> count_ { 0 };
    // The latest values, for the audio thread only.
    Values latest_ {};
};

} // namespace maj_audio
