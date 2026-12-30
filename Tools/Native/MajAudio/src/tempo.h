// Changes the speed of audio without changing its pitch.
#pragma once

#include <cstdint>
#include <memory>

namespace maj_audio {

// Never used on the audio thread. Allocates only in the constructor and while its input grows beyond any earlier size.
class TempoStretcher {
public:
    TempoStretcher(int32_t sample_rate, int32_t channels);
    ~TempoStretcher();
    TempoStretcher(const TempoStretcher&) = delete;
    TempoStretcher& operator=(const TempoStretcher&) = delete;

    // Drops all buffered audio and counts input frames from zero again. Keeps the speed.
    void Reset();
    // Sets the speed from 0.25 to 4 for the audio that is produced from now on.
    void SetSpeed(double speed);
    double speed() const;
    // Appends interleaved input frames.
    void Write(const float* source, int32_t frames);
    // Declares the end of the input, so Read can return the rest of it.
    void Finish();
    // Returns the frames that Read can return now, and the input frames that are worth writing before the next Read.
    int32_t available() const;
    int32_t wanted() const;
    // Writes up to the given number of frames and returns the count. Position receives the input frame, counted from the last
    // Reset, that the first written frame corresponds to. It must not drift: over any length, the output frames times the
    // speed match the input position within half an overlap. The first output frame after a Reset is input frame zero.
    int32_t Read(float* destination, int32_t frames, double* position);

private:
    struct State;
    std::unique_ptr<State> state_;
};

} // namespace maj_audio
