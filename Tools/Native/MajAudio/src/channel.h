// The playback state that all kinds of channels share.
#pragma once

#include <array>
#include <atomic>
#include <cstdint>

#include "engine_commands.h"
#include "engine_history.h"
#include "engine_mix.h"
#include "engine_shared.h"
#include "maj_audio.h"

namespace maj_audio {

// What the callers of the interface asked for. Each part counts until the audio thread has applied the command with its serial.
struct ChannelRequest {
    // The serial of the latest command of any type.
    uint64_t revision = 0;
    uint64_t state_serial = 0;
    bool playing = false;
    uint64_t position_serial = 0;
    double position = 0;
    // The latest command that starts playback, and the position from which it does.
    uint64_t start_serial = 0;
    double start_position = 0;

    float volume = 1;
    float speed = 1;
    bool loop = false;
};

// What the audio thread has made of the commands so far.
struct ChannelState {
    // The latest command that was applied, not counting changes of the volume, speed and loop.
    uint64_t serial;
    // Set while the channel plays or waits for its group.
    bool playing;
    bool ended;
};

class Channel : public Shared {
public:
    Channel(int32_t pre_roll, uint32_t history_capacity) : pre_roll_(pre_roll), history_(history_capacity) {}

    // ---- Control threads. The engine calls these under its control mutex.

    ChannelRequest request;
    // Makes ready for playback. Called before a command that needs decoded audio.
    virtual MajAudioResult Prepare() { return MAJ_AUDIO_OK; }
    // Called after a command was handed to the audio thread.
    virtual void OnSubmitted(const Command&) {}

    // ---- Any thread

    virtual bool allocated() const { return history_.allocated(); }
    virtual bool seekable() const { return true; }
    virtual bool has_speed() const { return false; }
    // The length of the timeline in frames, or a negative value while it is unknown.
    virtual int64_t length() const = 0;
    ChannelState state() const;
    const PositionHistory& history() const { return history_; }

    // ---- Audio thread

    // Links of the mixer's list of channels that are not idle.
    Channel* next = nullptr;
    Channel* previous = nullptr;
    bool in_mix = false;
    // Marks channels whose group the mixer has already examined.
    uint64_t group_check = 0;

    // Applies a command at the start of a callback whose first frame is given.
    void Apply(const Command& command, int64_t frame);
    bool playing() const { return playback_ == Playback::kPlaying; }
    bool waiting() const { return playback_ == Playback::kWaiting; }
    // Returns whether the mixer still has to call Mix.
    bool active() const { return playback_ != Playback::kIdle || tail_frames_ > 0; }
    uint64_t group() const { return group_; }
    // Returns whether a waiting channel has audio to start with.
    virtual bool Ready() = 0;
    // Returns whether the offline output can render this many frames without outrunning a worker thread.
    virtual bool HasDecoded(int32_t) { return true; }
    // Starts a waiting channel.
    void Start(int64_t frame);
    // Makes the state of a channel visible that keeps waiting.
    void Announce(int64_t frame);
    // Silences the channel because its handle was destroyed.
    void Halt();
    // Keeps the position during output frames that were never mixed, from the first frame until the next one that is.
    void Hold(int64_t from, int64_t until);
    // Adds the audio of the next frames.
    void Mix(float* destination, int32_t frames, int64_t first_frame);

protected:
    // Moves to a frame. The serial is that of the command. Requested says that control threads already know about the move,
    // otherwise the audio thread discovered the need itself. Returns false when the channel cannot move.
    virtual bool Reposition(int64_t frame, uint64_t serial, bool requested) = 0;
    // The position of the next frame, and how far the position moves per output frame.
    virtual double position() const = 0;
    virtual double rate() { return 1; }
    // Adds the audio of a playing channel and moves on. Calls End when the timeline ends.
    virtual void MixAudio(float* destination, int32_t frames, int64_t first_frame) = 0;
    // Adds the next frames without a gain and without moving. Used for the fade of audio that is cut off.
    virtual void Peek(float* destination, int32_t frames) = 0;

    void End(int64_t frame);
    void PushPosition(int64_t frame, double position, double rate) { history_.Push(frame, position, rate, false); }
    const GainRamp& gain() const { return gain_; }
    bool loop() const { return loop_; }

    const int32_t pre_roll_;

private:
    enum class Playback { kIdle, kWaiting, kPlaying };

    // About two milliseconds: short enough to be unnoticed, long enough not to click.
    static constexpr int32_t kTailFrames = 96;

    void ApplyPlay(const Command& command);
    void ApplyPause(int64_t frame);
    void ApplySeek(const Command& command, int64_t frame);
    void Wait(uint64_t group, bool is_start);
    // Turns the audio that would have followed into a short fade that plays on top of whatever comes next.
    void CutOff();
    void MixTail(float* destination, int32_t frames);
    void Publish();

    PositionHistory history_;
    // The serial, and the flags of ChannelState in the two lowest bits.
    std::atomic<uint64_t> published_ { 0 };

    Playback playback_ = Playback::kIdle;
    uint64_t serial_ = 0;
    uint64_t group_ = 0;
    bool ended_ = false;
    bool loop_ = false;
    // Set when the waiting channel was started by a Play command rather than moved by a seek.
    bool is_start_ = false;
    bool announced_ = false;
    // Set while the channel contributed to the latest output, so that a change now would be heard as a jump.
    bool audible_ = false;
    GainRamp gain_ { 1 };

    std::array<float, kTailFrames * kStereo> tail_ {};
    int32_t tail_frames_ = 0;
};

} // namespace maj_audio
