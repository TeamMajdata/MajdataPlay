// Mixes all channels into one output, and applies the commands of the public interface to them.
#pragma once

#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <memory>
#include <mutex>
#include <thread>
#include <utility>
#include <vector>

#include "channel.h"
#include "channel_memory.h"
#include "decoder.h"
#include "engine_commands.h"
#include "engine_mix.h"
#include "engine_shared.h"
#include "engine_thread.h"
#include "maj_audio.h"
#include "output.h"
#include "output_offline.h"
#include "recorder.h"

namespace maj_audio {

// Lives until the last handle of the engine, a channel or a recorder is destroyed, but does nothing after Shutdown.
class Engine : public OutputSource {
public:
    static MajAudioResult Create(const MajAudioEngineConfig& config, std::shared_ptr<Engine>* engine);
    // Uses an output that the caller made, which must work at the given rate.
    static MajAudioResult Create(std::unique_ptr<Output> output, int32_t sample_rate, std::shared_ptr<Engine>* engine) {
        return Create(std::move(output), nullptr, sample_rate, engine);
    }
    ~Engine() override;

    // Stops the output and all threads, and silences every channel and recorder for good.
    void Shutdown();

    MajAudioResult SetSuspended(bool suspended);
    MajAudioResult SetMasterVolume(float volume);
    MajAudioResult SetOutputMatrix(const float* gains);
    MajAudioResult GetStatus(MajAudioEngineStatus* status);
    MajAudioResult RenderOffline(float* destination, int32_t frames);
    MajAudioResult BeginGroup();
    MajAudioResult EndGroup();

    MajAudioResult CreateChannel(const std::shared_ptr<Track>& track, const MajAudioChannelConfig& config, Channel** channel);
    MajAudioResult CreateChannel(const std::shared_ptr<Feed>& feed, Channel** channel);
    MajAudioResult CreateChannel(const MajAudioSequenceConfig& config, Channel** channel);
    MajAudioResult CreateRecorder(int32_t capacity_frames, Recorder** recorder);
    // Destroys a channel or a recorder. Another thread frees it once the audio thread has let go of it.
    void Destroy(Shared* object);

    MajAudioResult Play(Channel* channel, bool restart);
    MajAudioResult Pause(Channel* channel);
    MajAudioResult Stop(Channel* channel);
    MajAudioResult IsPlaying(Channel* channel, bool* playing);
    MajAudioResult SetPosition(Channel* channel, double seconds);
    MajAudioResult GetPosition(Channel* channel, double* seconds);
    MajAudioResult GetHeardPosition(Channel* channel, double* seconds);
    MajAudioResult GetLength(Channel* channel, double* seconds);
    MajAudioResult SetVolume(Channel* channel, float volume);
    MajAudioResult GetVolume(Channel* channel, float* volume);
    MajAudioResult SetSpeed(Channel* channel, float speed);
    MajAudioResult GetSpeed(Channel* channel, float* speed);
    MajAudioResult SetLoop(Channel* channel, bool loop);
    MajAudioResult GetLoop(Channel* channel, bool* loop);

    MajAudioResult StartRecorder(Recorder* recorder);
    MajAudioResult StopRecorder(Recorder* recorder);
    MajAudioResult ReadRecorder(Recorder* recorder, float* destination, int32_t frames, int32_t* read);
    MajAudioResult GetRecorderStatus(Recorder* recorder, MajAudioRecorderStatus* status);

    // Audio thread.
    void Render(float* destination, int32_t frames, int64_t first_frame, int64_t gap_frames) override;

private:
    // The state of a channel once all submitted commands are applied.
    struct Outlook {
        bool playing;
        bool ended;
        double position;
    };

    struct PendingCommand {
        Command command;
        // What the channel's request returns to when the group cannot be submitted.
        ChannelRequest previous_request;
    };

    // The commands that a thread has collected since it began a group.
    struct PendingGroup {
        std::thread::id thread;
        int depth;
        std::vector<PendingCommand> commands;
    };

    // Offline is the output itself, or null when that is a device.
    Engine(std::unique_ptr<Output> output, OfflineOutput* offline, int32_t sample_rate);
    static MajAudioResult Create(std::unique_ptr<Output> output, OfflineOutput* offline, int32_t sample_rate,
                                 std::shared_ptr<Engine>* engine);
    MajAudioResult Start();

    // ---- Control threads. Methods named Locked require the control mutex.

    // Converts the length of a pre-roll.
    MajAudioResult ToFrames(double seconds, int32_t* frames) const;
    MajAudioResult Register(MajAudioResult result, std::unique_ptr<Channel> created, Channel** channel);
    Outlook OutlookLocked(const Channel& channel) const;
    Command MakeCommandLocked(CommandType type, Channel* channel);
    PendingGroup* CurrentGroupLocked();
    // Hands commands of one channel to the audio thread, or to the group of the calling thread, and records the request.
    MajAudioResult SubmitLocked(Command* commands, int count, const ChannelRequest& request);
    // Makes the commands take effect together. Returns false when the queue is full.
    bool PublishLocked(Command* commands, int count);
    bool HeardFrame(double* frame) const;
    // Gets the time of the output: a real clock, or that of the offline output.
    int64_t Now() const { return offline_ ? offline_->Now() : MonotonicNow(); }
    double ToSeconds(double frames) const { return frames / sample_rate_; }

    // ---- Freeing of objects

    // Drops a reference on any thread.
    void Release(Shared* object);
    void CleanUp();
    // Frees everything that has no references left and returns the number of objects.
    int FreeGarbage();
    // Returns whether the output has not asked for audio for so long that nobody would notice a silent callback.
    bool IsStalled() const;
    // Takes the place of the audio thread while no callbacks arrive, so that commands and destroyed objects do not pile up.
    void ApplyCommandsWithoutOutput();
    // Requires the pump mutex.
    void PumpLocked();

    // ---- Audio thread

    void ApplyCommands(int64_t frame);
    void Apply(const Command& command, int64_t frame);
    void ApplyMasterVolume(float volume);
    void ApplyOutputMatrix(const float* gains);
    void HaltClosedChannels();
    void StartReadyGroups(int64_t frame);
    void AddToMix(Channel* channel);
    void RemoveFromMix(Channel* channel);
    void MixChannels(float* destination, int32_t frames, int64_t first_frame);
    void Capture(const CapturedAudio& audio);
    void RemoveRecorder(Recorder* recorder);
    void DropEverything();
    void MeasureLoad(int64_t started_ns, int32_t frames);

    const std::unique_ptr<Output> output_;
    OfflineOutput* const offline_;
    const int32_t sample_rate_;

    // The mutexes are taken in this order: reclaim, control, pump. The audio thread takes none of them.

    // Guards the requests of all channels, the pending groups, the list of objects and the producing end of the queue.
    std::mutex control_mutex_;
    std::atomic<bool> closed_ { false };
    uint64_t latest_serial_ = 0;
    std::vector<PendingGroup> groups_;
    std::vector<Shared*> objects_;
    CommandQueue commands_;

    // Keeps objects alive while the engine shuts them down.
    std::mutex reclaim_mutex_;
    GarbageStack garbage_;

    // Excludes other control threads that take the place of the audio thread, among them the offline output.
    std::mutex pump_mutex_;

    // Serializes suspending with stopping the output.
    std::mutex output_mutex_;

    // Frees destroyed objects, which may have to wait for their worker threads.
    WorkerThread cleaner_;
    std::mutex cleaner_mutex_;
    std::condition_variable cleaner_wake_;
    int doomed_objects_ = 0;
    bool cleaner_stopping_ = false;

    // Set while the audio thread, or a control thread in its place, uses the members below.
    std::atomic<bool> mixing_ { false };
    IntrusiveList<Channel> channels_;
    IntrusiveList<Recorder> recorders_;
    uint64_t group_checks_ = 0;
    int64_t next_frame_ = 0;
    GainRamp master_ { 1 };
    OutputMatrix matrix_;
    int64_t busy_ns_ = 0;

    // Used by the audio thread only, even while it finds the members above in use: the gaps that callbacks reported which
    // could not mix.
    int64_t unmixed_gap_frames_ = 0;

    // Published by the audio thread.
    std::atomic<int64_t> mixed_frames_ { 0 };
    std::atomic<int64_t> callbacks_ { 0 };
    std::atomic<int64_t> last_callback_ns_ { 0 };
    std::atomic<int32_t> active_channels_ { 0 };
    std::atomic<int32_t> starvations_ { 0 };
    std::atomic<double> latency_seconds_ { -1 };
    std::atomic<double> average_load_ { 0 };
    std::atomic<double> peak_load_ { 0 };
};

} // namespace maj_audio
