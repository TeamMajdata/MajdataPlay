#include "output_clock.h"

#include <algorithm>
#include <cmath>

namespace maj_audio {
namespace {

constexpr double kNanosecondsPerSecond = 1e9;
// The time over which exact reports are averaged. Coarse reports need more: longer in proportion to their spread.
constexpr double kAveragingNs = 1.5e9;
constexpr double kExactSpreadSeconds = 0.001;
constexpr double kMaximumAveragingFactor = 4;
constexpr double kMinimumCorrectionNs = 0.25e9;
constexpr double kInitialSpreadSeconds = 0.005;
constexpr double kMinimumGateSeconds = 0.002;
constexpr double kGateSpreads = 4;
constexpr double kSpreadGain = 0.05;
// Crystals of audio devices deviate by less than this.
constexpr double kMaximumDrift = 1e-3;
constexpr int kReportsBeforeDrift = 50;

} // namespace

double ClockLine::FrameAt(int64_t time) const {
    const double elapsed = static_cast<double>(time - time_ns);
    const double remaining = correction_ns > 0 ? std::clamp(1 - elapsed / correction_ns, 0.0, 1.0) : 0.0;
    return frame + frames_per_ns * elapsed + correction * remaining;
}

ClockFilter::ClockFilter(int32_t sample_rate) : nominal_rate_(sample_rate / kNanosecondsPerSecond) {
    Reset();
}

void ClockFilter::Reset() {
    // The drift survives, because it belongs to the device rather than to one of its streams.
    accepted_ = 0;
    outlier_count_ = 0;
    has_line_ = false;
    spread_ = kInitialSpreadSeconds * kNanosecondsPerSecond * nominal_rate_;
}

double ClockFilter::PredictAt(int64_t time_ns) const {
    return frame_ + (nominal_rate_ + drift_) * static_cast<double>(time_ns - time_ns_);
}

double ClockFilter::Add(double frame, int64_t time_ns) {
    if (accepted_ > 0 && time_ns <= last_report_ns_) {
        return 0;
    }
    last_report_ns_ = time_ns;
    if (accepted_ == 0) {
        frame_ = frame;
        time_ns_ = time_ns;
        accepted_ = 1;
        return 0;
    }
    const double elapsed = static_cast<double>(time_ns - time_ns_);
    const double predicted = PredictAt(time_ns);
    const double residual = frame - predicted;
    const double minimum_gate = kMinimumGateSeconds * kNanosecondsPerSecond * nominal_rate_;
    const double gate = std::max(minimum_gate, kGateSpreads * spread_);
    // The bound lets one wild report widen the gate only a little, while lasting noise opens it.
    spread_ += kSpreadGain * (std::min(std::abs(residual), 2 * gate) - spread_);
    if (std::abs(residual) > gate) {
        return AddOutlier(residual, time_ns);
    }
    outlier_count_ = 0;
    ++accepted_;
    const double spread_factor = spread_ / (kExactSpreadSeconds * kNanosecondsPerSecond * nominal_rate_);
    const double averaging_ns = kAveragingNs * std::clamp(spread_factor, 1.0, kMaximumAveragingFactor);
    const double gain = std::min(1.0, std::max(1.0 / accepted_, elapsed / averaging_ns));
    if (accepted_ > kReportsBeforeDrift) {
        const double limit = kMaximumDrift * nominal_rate_;
        drift_ = std::clamp(drift_ + gain * gain / 4 * residual / elapsed, -limit, limit);
    }
    frame_ = predicted + gain * residual;
    time_ns_ = time_ns;
    return 0;
}

double ClockFilter::AddOutlier(double residual, int64_t time_ns) {
    if (outlier_count_ == kConfirmations) {
        std::rotate(outliers_.begin(), outliers_.begin() + 1, outliers_.end());
        --outlier_count_;
    }
    outliers_[outlier_count_++] = residual;
    if (outlier_count_ < kConfirmations) {
        return 0;
    }
    const auto [lowest, highest] = std::minmax_element(outliers_.begin(), outliers_.end());
    const double minimum_gate = kMinimumGateSeconds * kNanosecondsPerSecond * nominal_rate_;
    if (*highest - *lowest > std::max(minimum_gate, kGateSpreads * spread_)) {
        return 0;
    }
    // The reports agree with each other but not with the line: the device lost or skipped audio.
    double sum = 0;
    for (const double outlier : outliers_) {
        sum += outlier;
    }
    const double jump = sum / kConfirmations;
    frame_ = PredictAt(time_ns) + jump;
    time_ns_ = time_ns;
    accepted_ = kConfirmations;
    outlier_count_ = 0;
    return jump;
}

bool ClockFilter::ready() const {
    return accepted_ >= kConfirmations;
}

ClockLine ClockFilter::Follow(int64_t now_ns) {
    ClockLine line { now_ns, PredictAt(now_ns), nominal_rate_ + drift_, 0, 0 };
    if (has_line_) {
        line.correction = line_.FrameAt(now_ns) - line.frame;
        // Fading over at least twice the length of the correction keeps the clock at half speed or more.
        line.correction_ns = std::max(kMinimumCorrectionNs, 2 * std::abs(line.correction) / nominal_rate_);
    }
    line_ = line;
    has_line_ = true;
    return line;
}

void PublishedClock::Publish(const ClockLine& line) {
    Write(line, true);
}

void PublishedClock::Clear() {
    Write({}, false);
}

void PublishedClock::Write(const ClockLine& line, bool known) {
    const uint64_t number = latest_.load(std::memory_order_relaxed) + 1;
    Slot& slot = slots_[number % kSlots];
    // Releasing every value lets a reader that sees a new one also see that this slot was about to be reused.
    slot.time_ns.store(line.time_ns, std::memory_order_release);
    slot.frame.store(line.frame, std::memory_order_release);
    slot.frames_per_ns.store(line.frames_per_ns, std::memory_order_release);
    slot.correction.store(line.correction, std::memory_order_release);
    slot.correction_ns.store(line.correction_ns, std::memory_order_release);
    slot.known.store(known, std::memory_order_release);
    latest_.store(number, std::memory_order_release);
}

bool PublishedClock::Read(ClockLine* line) const {
    uint64_t number = latest_.load(std::memory_order_acquire);
    while (true) {
        const Slot& slot = slots_[number % kSlots];
        line->time_ns = slot.time_ns.load(std::memory_order_acquire);
        line->frame = slot.frame.load(std::memory_order_acquire);
        line->frames_per_ns = slot.frames_per_ns.load(std::memory_order_acquire);
        line->correction = slot.correction.load(std::memory_order_acquire);
        line->correction_ns = slot.correction_ns.load(std::memory_order_acquire);
        const bool known = slot.known.load(std::memory_order_acquire);
        const uint64_t latest = latest_.load(std::memory_order_acquire);
        // The writer reuses this slot only while it makes the line after the next kSlots - 1 ones.
        if (latest - number < kSlots - 1) {
            return known;
        }
        number = latest;
    }
}

} // namespace maj_audio
