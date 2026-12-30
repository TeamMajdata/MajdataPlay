// Waveform-similarity overlap-add that keeps transients in place.
//
// The output plays pieces of the input at their original pitch. While a piece plays, its content moves away from the place
// that the speed demands: ahead of it when slowing down, behind it when speeding up. When the distance reaches a limit, the
// output crossfades to another piece at the place where the waveforms match best. Two rules keep attacks tight. A splice
// never skips, repeats or fades an onset, and before an onset an extra splice makes it sound exactly when it should.
#include "tempo.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

namespace maj_audio {
namespace {

// Decisions are made at multiples of this many output frames, so they do not depend on how the caller cuts the audio.
constexpr int32_t kStep = 64;
constexpr int32_t kLanes = 16;

constexpr double kMinimumSpeed = 0.25;
constexpr double kMaximumSpeed = 4;

constexpr double kFadeSeconds = 0.008;
constexpr double kMatchSeconds = 0.012;
// Half of the range in which the best match is searched. The range holds one period of 67 Hz.
constexpr double kSearchSeconds = 0.0075;
constexpr double kShortestLimitSeconds = 0.0085;
constexpr double kLimitSeconds = 0.016;
constexpr double kLimitExponent = 0.6;
// Beyond the limit by this much, for example within a drum roll, a splice may harm an onset.
constexpr double kPatienceSeconds = 0.025;
constexpr double kShortestJumpSeconds = 0.002;
// How far behind the mapped position a piece can start: before an onset at the lowest speed.
constexpr double kFarthestRepeatSeconds = 0.15;

constexpr double kOnsetFadeSeconds = 0.004;
constexpr double kOnsetSearchSeconds = 0.0015;
constexpr double kOnsetToleranceSeconds = 0.002;
// The part after an onset that belongs to its attack.
constexpr double kAttackSeconds = 0.005;
constexpr int32_t kOnsetHistory = 12;
constexpr float kOnsetRatio = 6;
constexpr float kOnsetFloor = 1e-7f;
constexpr float kOnsetEdge = 0.25f;

// Prefers the middle of the range among equally good matches, such as the periods of a tone.
constexpr float kDistancePenalty = 0.01f;

float DotProduct(const float* first, const float* second, int32_t count) {
    // Separate sums let the compiler use vector registers without reordering floating-point additions on its own.
    float sums[kLanes] = {};
    for (int32_t index = 0; index < count; index += kLanes) {
        for (int32_t lane = 0; lane < kLanes; ++lane) {
            sums[lane] += first[index + lane] * second[index + lane];
        }
    }
    float total = 0;
    for (const float sum : sums) {
        total += sum;
    }
    return total;
}

int64_t RoundToFrame(double position) {
    return static_cast<int64_t>(std::llround(position));
}

struct Splice {
    // The input frame to continue with, or -1 for no splice.
    int64_t target = -1;
    int32_t fade_frames = 0;
    // How well both pieces match, from 0 to 1.
    float similarity = 0;
};

} // namespace

struct TempoStretcher::State {
    State(int32_t sample_rate, int32_t channel_count);

    void Reset();
    void SetSpeed(double value);
    void Write(const float* source, int32_t frames);
    void Finish();
    void ProduceUntil(size_t frames);
    int64_t InputEndNeeded() const;
    size_t QueuedFrames() const { return output.size() / static_cast<size_t>(channels) - read_frames; }
    int32_t Read(float* destination, int32_t frames, double* position);

    int32_t Frames(double seconds) const { return static_cast<int32_t>(std::lround(seconds * rate)); }
    // Rounds up to whole steps, which are also whole vectors.
    int32_t Steps(double seconds) const { return (Frames(seconds) + kStep - 1) / kStep * kStep; }
    // The input frame that the speed demands at an output frame.
    double MappedPosition(int64_t output_frame) const {
        return map_input + static_cast<double>(output_frame - map_output) * speed;
    }
    const float* InputAt(int64_t frame) const { return input.data() + (frame - origin) * channels; }
    const float* MonoAt(int64_t frame) const { return mono.data() + (frame - origin); }

    bool Step();
    void FindOnsets(int64_t end);
    void AddOnset(int64_t block_start);
    int64_t NextOnset(int64_t from, int64_t end) const;
    int64_t EarliestRepeat() const;
    Splice PlanSplice(double mapped, int64_t horizon) const;
    Splice PlanOnsetSplice(double mapped, int64_t onset) const;
    Splice PlanRegularSplice(double mapped, int64_t onset) const;
    Splice FindMatch(int64_t lowest, int64_t highest, double preferred, int32_t fade_frames) const;
    void Copy(int32_t frames);
    void Crossfade(const Splice& splice);
    void DropPlayedInput();

    const double rate;
    const int32_t channels;
    const int32_t fade_frames;
    const int32_t match_frames;
    const int32_t search_frames;
    const int32_t shortest_jump;
    const int32_t onset_fade_frames;
    const int32_t onset_search_frames;
    const int32_t attack_frames;
    // Silence behind the end of the input, enough for the lookahead at any speed.
    const int32_t padding_frames;

    double speed = 1;
    int64_t limit_frames = 0;
    int64_t lookahead_frames = 0;

    // The input from frame origin on, interleaved and mixed to mono.
    std::vector<float> input;
    std::vector<float> mono;
    int64_t origin = 0;
    // The end of the input that was written, including the padding after Finish.
    int64_t input_end = 0;
    int64_t total_frames = 0;
    bool finished = false;

    // The next input frame that the current piece plays, and the number of output frames produced so far.
    int64_t content = 0;
    int64_t produced = 0;
    // A pair of corresponding frames; a change of the speed starts from a new one.
    double map_input = 0;
    int64_t map_output = 0;

    std::vector<int64_t> onsets;
    float block_energies[kOnsetHistory] = {};
    int64_t analyzed_blocks = 0;

    // Produced audio, of which read_frames frames are already read.
    struct MapPoint {
        int64_t output_frame;
        double input_frame;
        double speed;
    };
    std::vector<float> output;
    size_t read_frames = 0;
    int64_t read_position = 0;
    std::vector<MapPoint> map_points;
};

TempoStretcher::State::State(int32_t sample_rate, int32_t channel_count)
    : rate(sample_rate),
      channels(channel_count),
      fade_frames(Steps(kFadeSeconds)),
      match_frames(Steps(kMatchSeconds)),
      search_frames(Frames(kSearchSeconds)),
      shortest_jump(Frames(kShortestJumpSeconds)),
      onset_fade_frames(Steps(kOnsetFadeSeconds)),
      onset_search_frames(Frames(kOnsetSearchSeconds)),
      attack_frames(Frames(kAttackSeconds)),
      padding_frames(Frames(0.25)) {
    const size_t capacity = static_cast<size_t>(sample_rate);
    input.reserve(capacity * static_cast<size_t>(channels));
    mono.reserve(capacity);
    output.reserve(capacity * static_cast<size_t>(channels));
    onsets.reserve(64);
    map_points.reserve(16);
    Reset();
}

void TempoStretcher::State::Reset() {
    input.clear();
    mono.clear();
    output.clear();
    onsets.clear();
    map_points.clear();
    std::fill(std::begin(block_energies), std::end(block_energies), 0.0f);
    origin = input_end = total_frames = content = produced = map_output = analyzed_blocks = read_position = 0;
    read_frames = 0;
    map_input = 0;
    finished = false;
    SetSpeed(speed);
}

void TempoStretcher::State::SetSpeed(double value) {
    map_input = MappedPosition(produced);
    map_output = produced;
    speed = std::clamp(value, kMinimumSpeed, kMaximumSpeed);
    // Pieces get shorter as the speed moves away from 1, because the content drifts away faster.
    const double limit = std::max(kShortestLimitSeconds, kLimitSeconds * std::pow(std::abs(speed - 1), kLimitExponent));
    limit_frames = Frames(limit);
    // Everything a decision looks at: the farthest match, and the onsets that are close enough to matter.
    lookahead_frames = limit_frames + search_frames + match_frames + fade_frames + onset_fade_frames
                       + static_cast<int64_t>(std::ceil((fade_frames + onset_fade_frames) * std::max(1.0, speed))) + 4 * kStep;
    if (!map_points.empty() && map_points.back().output_frame == produced) {
        map_points.pop_back();
    }
    map_points.push_back({ produced, map_input, speed });
}

void TempoStretcher::State::Write(const float* source, int32_t frames) {
    const size_t start = mono.size();
    input.insert(input.end(), source, source + static_cast<size_t>(frames) * static_cast<size_t>(channels));
    mono.resize(start + static_cast<size_t>(frames));
    float* mixed = mono.data() + start;
    if (channels == 2) {
        for (int32_t index = 0; index < frames; ++index) {
            mixed[index] = 0.5f * (source[2 * index] + source[2 * index + 1]);
        }
    } else {
        for (int32_t index = 0; index < frames; ++index) {
            float sum = 0;
            for (int32_t channel = 0; channel < channels; ++channel) {
                sum += source[index * channels + channel];
            }
            mixed[index] = sum / static_cast<float>(channels);
        }
    }
    input_end += frames;
}

void TempoStretcher::State::Finish() {
    if (finished) {
        return;
    }
    finished = true;
    total_frames = input_end;
    input.resize(input.size() + static_cast<size_t>(padding_frames) * static_cast<size_t>(channels));
    mono.resize(mono.size() + static_cast<size_t>(padding_frames));
    input_end += padding_frames;
}

int64_t TempoStretcher::State::InputEndNeeded() const {
    const double mapped = MappedPosition(produced);
    return std::max(content, static_cast<int64_t>(std::ceil(mapped))) + lookahead_frames;
}

void TempoStretcher::State::ProduceUntil(size_t frames) {
    while (QueuedFrames() < frames && Step()) {
    }
}

int32_t TempoStretcher::State::Read(float* destination, int32_t frames, double* position) {
    ProduceUntil(static_cast<size_t>(frames));
    while (map_points.size() > 1 && map_points[1].output_frame <= read_position) {
        map_points.erase(map_points.begin());
    }
    const MapPoint& point = map_points.front();
    *position = point.input_frame + static_cast<double>(read_position - point.output_frame) * point.speed;
    const size_t count = std::min(static_cast<size_t>(frames), QueuedFrames());
    const size_t width = static_cast<size_t>(channels);
    if (count > 0) {
        std::memcpy(destination, output.data() + read_frames * width, count * width * sizeof(float));
    }
    read_frames += count;
    read_position += static_cast<int64_t>(count);
    if (QueuedFrames() == 0) {
        output.clear();
        read_frames = 0;
    } else if (read_frames >= static_cast<size_t>(rate)) {
        output.erase(output.begin(), output.begin() + static_cast<std::ptrdiff_t>(read_frames * width));
        read_frames = 0;
    }
    return static_cast<int32_t>(count);
}

// Produces the next few output frames. Returns false when that needs more input, or at the end.
bool TempoStretcher::State::Step() {
    const double mapped = MappedPosition(produced);
    if (finished && mapped >= static_cast<double>(total_frames)) {
        return false;
    }
    const int64_t horizon = InputEndNeeded();
    if (input_end < horizon) {
        return false;
    }
    FindOnsets(horizon);
    const Splice splice = PlanSplice(mapped, horizon);
    const int64_t before = produced;
    if (splice.target >= 0) {
        Crossfade(splice);
    } else {
        Copy(kStep);
    }
    if (finished) {
        // The output ends where the input does. The tolerance keeps rounding from adding a frame.
        const double frames_left = std::ceil((static_cast<double>(total_frames) - mapped) / speed - 1e-6);
        const int64_t excess = produced - before - static_cast<int64_t>(frames_left);
        if (excess > 0) {
            output.resize(output.size() - static_cast<size_t>(excess * channels));
        }
    }
    DropPlayedInput();
    return true;
}

// ---------------------------------------------------------------------------------------------------------------- Onsets

// Finds sudden rises of the energy up to an input frame.
void TempoStretcher::State::FindOnsets(int64_t end) {
    while ((analyzed_blocks + 1) * kStep <= end) {
        const int64_t start = analyzed_blocks * kStep;
        // The slope of the waveform shows attacks better than its level, which is mostly bass.
        const float* samples = MonoAt(start);
        const float previous = start > origin ? samples[-1] : 0.0f;
        float slopes[kStep];
        slopes[0] = samples[0] - previous;
        for (int32_t index = 1; index < kStep; ++index) {
            slopes[index] = samples[index] - samples[index - 1];
        }
        const float energy = DotProduct(slopes, slopes, kStep) / kStep;
        // The maximum spans a whole period of a bass tone, whose energy pulsates.
        const float recent = *std::max_element(std::begin(block_energies), std::end(block_energies));
        if (energy > kOnsetFloor && energy > kOnsetRatio * recent) {
            AddOnset(start);
        }
        block_energies[analyzed_blocks % kOnsetHistory] = energy;
        ++analyzed_blocks;
    }
}

// Locates the first steep slope, which can lie in the block before the one that showed the rise.
void TempoStretcher::State::AddOnset(int64_t block_start) {
    const int64_t first = std::max(origin + 1, block_start - kStep);
    const int64_t end = block_start + kStep;
    float steepest = 0;
    for (int64_t frame = std::max(first, block_start); frame < end; ++frame) {
        steepest = std::max(steepest, std::abs(*MonoAt(frame) - *MonoAt(frame - 1)));
    }
    for (int64_t frame = first; frame < end; ++frame) {
        if (std::abs(*MonoAt(frame) - *MonoAt(frame - 1)) >= kOnsetEdge * steepest) {
            if (onsets.empty() || onsets.back() < frame) {
                onsets.push_back(frame);
            }
            return;
        }
    }
}

// Returns the first onset in a range, where the end of the input counts as one, or -1.
int64_t TempoStretcher::State::NextOnset(int64_t from, int64_t end) const {
    const auto next = std::lower_bound(onsets.begin(), onsets.end(), from);
    int64_t onset = next != onsets.end() ? *next : -1;
    if (onset < 0 && finished && total_frames >= from) {
        onset = total_frames;
    }
    return onset < end ? onset : -1;
}

// Returns the first input frame that can be played again without repeating the last attack.
int64_t TempoStretcher::State::EarliestRepeat() const {
    const auto next = std::lower_bound(onsets.begin(), onsets.end(), content);
    return next != onsets.begin() ? *(next - 1) + attack_frames : 0;
}

// ---------------------------------------------------------------------------------------------------------------- Splices

Splice TempoStretcher::State::PlanSplice(double mapped, int64_t horizon) const {
    const double distance = static_cast<double>(content) - mapped;
    if (speed == 1) {
        // The distance that another speed left behind disappears at once and for good.
        if (std::abs(distance) >= 1) {
            const int64_t target = std::max(origin, RoundToFrame(mapped));
            return FindMatch(target, target, mapped, fade_frames);
        }
        return {};
    }
    // More input than this may or may not have been written yet, and must not influence the result.
    const int64_t onset = NextOnset(content, horizon - match_frames);
    if (std::abs(distance) > static_cast<double>(limit_frames + Frames(kPatienceSeconds))) {
        return PlanRegularSplice(mapped, -1);
    }
    if (onset >= 0) {
        const double due = (static_cast<double>(onset) - mapped) / speed;
        const double natural = static_cast<double>(onset - content);
        const double time_left = std::min(due, natural) - onset_fade_frames;
        const bool misplaced = std::abs(natural - due) > Frames(kOnsetToleranceSeconds);
        if (misplaced && time_left >= 0 && time_left < kStep) {
            return PlanOnsetSplice(mapped, onset);
        }
        if (time_left < fade_frames + 2 * kStep) {
            return {};
        }
    }
    const bool beyond_limit = speed > 1 ? distance <= -static_cast<double>(limit_frames) : distance >= static_cast<double>(limit_frames);
    return beyond_limit ? PlanRegularSplice(mapped, onset) : Splice {};
}

// Chooses the piece that plays the onset at the time when it is due.
Splice TempoStretcher::State::PlanOnsetSplice(double mapped, int64_t onset) const {
    const double ideal = static_cast<double>(onset) - (static_cast<double>(onset) - mapped) / speed;
    const int64_t earliest = std::max(origin, EarliestRepeat());
    const int64_t latest = onset - onset_fade_frames;
    const int64_t lowest = std::max(earliest, RoundToFrame(ideal) - onset_search_frames);
    const int64_t highest = std::min(latest, RoundToFrame(ideal) + onset_search_frames);
    if (lowest > highest) {
        // Another attack is in the way. Moving closer to the right time still helps, unless the gain is tiny.
        const double gain = std::abs(static_cast<double>(content) - ideal) - std::abs(static_cast<double>(earliest) - ideal);
        if (earliest > latest || gain < shortest_jump) {
            return {};
        }
        return FindMatch(earliest, earliest, ideal, onset_fade_frames);
    }
    return FindMatch(lowest, highest, ideal, onset_fade_frames);
}

// Chooses the piece that brings the content to the other side of the mapped position.
Splice TempoStretcher::State::PlanRegularSplice(double mapped, int64_t onset) const {
    const double preferred = mapped + static_cast<double>(speed > 1 ? limit_frames : -limit_frames);
    const bool careful = std::abs(static_cast<double>(content) - mapped) <= static_cast<double>(limit_frames + Frames(kPatienceSeconds));
    int64_t lowest = std::max(origin, RoundToFrame(preferred) - search_frames);
    int64_t highest = std::max(lowest, RoundToFrame(preferred) + search_frames);
    if (careful && speed > 1 && onset >= 0) {
        // Leaves room for the splice that puts the onset in its place.
        highest = std::min(highest, onset - fade_frames - onset_fade_frames - 2 * kStep);
        if (highest < content + shortest_jump) {
            return {};
        }
        lowest = std::min(lowest, std::max(content + shortest_jump, highest - 2 * search_frames));
    } else if (careful && speed < 1) {
        lowest = std::max(lowest, EarliestRepeat());
        if (lowest > content - shortest_jump) {
            return {};
        }
        highest = std::max(highest, std::min(content - shortest_jump, lowest + 2 * search_frames));
        highest = std::min(highest, std::max(lowest, content - shortest_jump));
    }
    return FindMatch(lowest, highest, preferred, fade_frames);
}

// Finds the input frame from which the waveform resembles the continuation of the current piece most.
Splice TempoStretcher::State::FindMatch(int64_t lowest, int64_t highest, double preferred, int32_t splice_fade) const {
    const float* reference = MonoAt(content);
    // Differences below this level are inaudible, so silence matches everywhere equally well.
    const float silence = 1e-8f * static_cast<float>(match_frames);
    const float reference_energy = DotProduct(reference, reference, match_frames) + silence;
    double energy = DotProduct(MonoAt(lowest), MonoAt(lowest), match_frames);
    const float reach = static_cast<float>(std::max<int64_t>(search_frames, highest - lowest));
    Splice best;
    best.fade_frames = splice_fade;
    float best_score = -2;
    for (int64_t target = lowest; target <= highest; ++target) {
        const float* candidate = MonoAt(target);
        const float candidate_energy = static_cast<float>(std::max(energy, 0.0)) + silence;
        const float similarity = DotProduct(reference, candidate, match_frames) / std::sqrt(reference_energy * candidate_energy);
        const float distance = static_cast<float>(static_cast<double>(target) - preferred) / reach;
        const float score = similarity - kDistancePenalty * distance * distance;
        if (score > best_score) {
            best_score = score;
            best.target = target;
            best.similarity = std::clamp(similarity, 0.0f, 1.0f);
        }
        const double leaving = candidate[0];
        const double entering = candidate[match_frames];
        energy += entering * entering - leaving * leaving;
    }
    return best;
}

// ---------------------------------------------------------------------------------------------------------------- Output

void TempoStretcher::State::Copy(int32_t frames) {
    const float* source = InputAt(content);
    output.insert(output.end(), source, source + static_cast<size_t>(frames * channels));
    content += frames;
    produced += frames;
}

void TempoStretcher::State::Crossfade(const Splice& splice) {
    const float* old_piece = InputAt(content);
    const float* new_piece = InputAt(splice.target);
    const size_t start = output.size();
    output.resize(start + static_cast<size_t>(splice.fade_frames * channels));
    float* destination = output.data() + start;
    for (int32_t index = 0; index < splice.fade_frames; ++index) {
        const float phase = (static_cast<float>(index) + 0.5f) / static_cast<float>(splice.fade_frames);
        const float rising = phase * phase * (3 - 2 * phase);
        const float falling = 1 - rising;
        // Pieces that do not match add up to less power, which the factor makes up for.
        const float power = rising * rising + falling * falling + 2 * splice.similarity * rising * falling;
        const float factor = 1 / std::sqrt(power);
        for (int32_t channel = 0; channel < channels; ++channel) {
            const int32_t sample = index * channels + channel;
            destination[sample] = factor * (falling * old_piece[sample] + rising * new_piece[sample]);
        }
    }
    content = splice.target + splice.fade_frames;
    produced += splice.fade_frames;
}

// Removes input that no later piece can contain, in large portions to move little memory.
void TempoStretcher::State::DropPlayedInput() {
    const int64_t earliest = std::min(content, static_cast<int64_t>(MappedPosition(produced))) - Frames(kFarthestRepeatSeconds);
    const int64_t surplus = std::min(earliest, analyzed_blocks * kStep - 2 * kStep) - origin;
    if (surplus < Frames(0.25) || surplus < input_end - origin - surplus) {
        return;
    }
    input.erase(input.begin(), input.begin() + static_cast<std::ptrdiff_t>(surplus * channels));
    mono.erase(mono.begin(), mono.begin() + static_cast<std::ptrdiff_t>(surplus));
    origin += surplus;
    const auto first_kept = std::lower_bound(onsets.begin(), onsets.end(), origin);
    onsets.erase(onsets.begin(), first_kept);
}

// ------------------------------------------------------------------------------------------------------------- Interface

TempoStretcher::TempoStretcher(int32_t sample_rate, int32_t channels) : state_(std::make_unique<State>(sample_rate, channels)) {}

TempoStretcher::~TempoStretcher() = default;

void TempoStretcher::Reset() {
    state_->Reset();
}

void TempoStretcher::SetSpeed(double speed) {
    if (speed != state_->speed) {
        state_->SetSpeed(speed);
    }
}

double TempoStretcher::speed() const {
    return state_->speed;
}

void TempoStretcher::Write(const float* source, int32_t frames) {
    state_->Write(source, frames);
}

void TempoStretcher::Finish() {
    state_->Finish();
}

int32_t TempoStretcher::available() const {
    // Only producing the audio shows how much there is, because the length of a step depends on the signal.
    state_->ProduceUntil(SIZE_MAX);
    return static_cast<int32_t>(state_->QueuedFrames());
}

int32_t TempoStretcher::wanted() const {
    if (state_->finished) {
        return 0;
    }
    // Enough for one more regular splice, so that writing this much always produces audio.
    const int64_t missing = state_->InputEndNeeded() + state_->fade_frames - state_->input_end;
    return static_cast<int32_t>(std::max<int64_t>(0, missing));
}

int32_t TempoStretcher::Read(float* destination, int32_t frames, double* position) {
    return state_->Read(destination, frames, position);
}

} // namespace maj_audio
