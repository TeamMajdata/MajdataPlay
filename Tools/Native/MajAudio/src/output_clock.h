// Turns the coarse position reports of an audio device into a smooth clock.
#pragma once

#include <array>
#include <atomic>
#include <cstdint>

namespace maj_audio {

// The heard frame as a function of time. The correction, which starts at the difference to the previous line and fades to
// zero, joins two lines without a step.
struct ClockLine {
    int64_t time_ns;
    double frame;
    double frames_per_ns;
    double correction;
    double correction_ns;

    double FrameAt(int64_t time) const;
};

// Fits a line to reports that are quantized, late, repeated or sometimes wrong. Used by one thread.
class ClockFilter {
public:
    explicit ClockFilter(int32_t sample_rate);
    // Forgets the reports of a closed stream.
    void Reset();
    // Adds a report of the frame that was heard at the time. A report that repeats the previous time adds nothing. Returns by
    // how many frames the clock moved because several reports agreed on another line, or zero.
    double Add(double frame, int64_t time_ns);
    // Returns whether enough reports were consistent.
    bool ready() const;
    // Gets the clock from now on. The lines of successive calls join, and none of them ever runs backwards.
    ClockLine Follow(int64_t now_ns);

private:
    static constexpr int kConfirmations = 5;

    double PredictAt(int64_t time_ns) const;
    double AddOutlier(double residual, int64_t time_ns);

    const double nominal_rate_;
    // The deviation of the device's clock from its nominal rate, in frames per nanosecond.
    double drift_ = 0;
    // The estimated frame at the time of the last accepted report.
    double frame_ = 0;
    int64_t time_ns_ = 0;
    int64_t last_report_ns_ = 0;
    // The typical distance of a report from the line, in frames.
    double spread_ = 0;
    int accepted_ = 0;
    std::array<double, kConfirmations> outliers_ {};
    int outlier_count_ = 0;
    ClockLine line_ {};
    bool has_line_ = false;
};

// Hands the latest line from one thread to any number of readers without locks.
class PublishedClock {
public:
    void Publish(const ClockLine& line);
    // Makes the clock unknown.
    void Clear();
    // Returns false while the clock is unknown.
    bool Read(ClockLine* line) const;

private:
    struct Slot {
        std::atomic<int64_t> time_ns { 0 };
        std::atomic<double> frame { 0 };
        std::atomic<double> frames_per_ns { 0 };
        std::atomic<double> correction { 0 };
        std::atomic<double> correction_ns { 0 };
        std::atomic<bool> known { false };
    };
    static constexpr uint64_t kSlots = 4;

    void Write(const ClockLine& line, bool known);

    std::array<Slot, kSlots> slots_;
    // The number of the latest line; its remainder selects the slot.
    std::atomic<uint64_t> latest_ { 0 };
};

} // namespace maj_audio
