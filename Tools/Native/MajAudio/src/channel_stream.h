// A channel that a worker thread decodes ahead of playback.
#pragma once

#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <memory>
#include <mutex>

#include "channel.h"
#include "channel_blocks.h"
#include "channel_producer.h"
#include "engine_thread.h"

namespace maj_audio {

struct StreamOptions {
    int32_t sample_rate;
    int32_t pre_roll;
    bool enable_speed;
    // Counts how often a stream ran dry. Must outlive the channel.
    std::atomic<int32_t>* starvations;
};

class StreamChannel : public Channel {
public:
    // Opens the track, but starts to decode only when the channel is first used.
    static MajAudioResult Create(const std::shared_ptr<Track>& track, const StreamOptions& options, std::unique_ptr<Channel>* channel);
    // Blocks until the format of the download is known.
    static MajAudioResult Create(const std::shared_ptr<Feed>& feed, const StreamOptions& options, std::unique_ptr<Channel>* channel);
    ~StreamChannel() override;

    MajAudioResult Prepare() override;
    void OnSubmitted(const Command& command) override;

    bool allocated() const override { return Channel::allocated() && queue_.allocated() && producer_ != nullptr; }
    bool seekable() const override { return feed_ == nullptr; }
    bool has_speed() const override { return enable_speed_; }
    int64_t length() const override { return length_.load(std::memory_order_relaxed); }

    void RequestStop() override;
    void WaitForStop() override { thread_.Join(); }

    bool Ready() override;
    bool HasDecoded(int32_t frames) override;

protected:
    bool Reposition(int64_t frame, uint64_t serial, bool requested) override;
    double position() const override { return position_; }
    double rate() override;
    void MixAudio(float* destination, int32_t frames, int64_t first_frame) override;
    void Peek(float* destination, int32_t frames) override;

private:
    // What the worker shall decode.
    struct Work {
        // Tells whether anything changed since the worker looked.
        uint64_t revision = 0;
        uint64_t generation = 0;
        int64_t frame = 0;
        double speed = 1;
        bool loop = false;
        // The latest command that the audio thread will acknowledge in the channel's state.
        uint64_t acknowledged_serial = 0;
    };

    StreamChannel(std::unique_ptr<BlockProducer> producer, std::shared_ptr<Feed> feed, int64_t length, const StreamOptions& options);
    static MajAudioResult Finish(std::unique_ptr<Decoder> decoder, int32_t decoder_channels, std::shared_ptr<Feed> feed,
                                 int64_t track_length, const StreamOptions& options, std::unique_ptr<Channel>* channel);

    // ---- Worker thread
    void Decode();
    // Follows the latest request and produces one block. Returns whether there was anything to do.
    bool DecodeOnce(const Work& work);
    // Waits until there may be something to do again.
    void Sleep(std::unique_lock<std::mutex>& lock);
    // Returns whether the audio thread left something to do since the latest DecodeOnce.
    bool HasWork() const;

    // ---- Audio thread
    // Gets the oldest block that belongs to the current position, and drops outdated ones.
    AudioBlock* CurrentBlock();
    bool NothingFollows() const;
    void RunDry(int64_t frame);

    const std::unique_ptr<BlockProducer> producer_;
    const std::shared_ptr<Feed> feed_;
    const bool enable_speed_;
    std::atomic<int32_t>& starvations_;
    std::atomic<int64_t> length_;
    BlockQueue queue_;

    std::mutex mutex_;
    std::condition_variable wake_;
    Work work_;
    std::atomic<bool> stopping_ { false };
    WorkerThread thread_;

    // Written by the audio thread when it restarts a track that ended before a Play command arrived.
    std::atomic<uint64_t> restart_generation_ { 0 };
    // Written by the worker: the generation whose track is over, and the one that cannot continue even if it loops.
    std::atomic<uint64_t> finished_generation_;
    std::atomic<uint64_t> exhausted_generation_;

    // Worker thread only.
    uint64_t decoded_generation_ = 0;
    uint32_t blocks_of_generation_ = 0;
    // The length of the latest sleep, or zero when there was something to do after it.
    int sleep_milliseconds_ = 0;

    // Audio thread only.
    uint64_t generation_ = 0;
    // The frames of the current block that were already mixed.
    int32_t offset_ = 0;
    double position_ = 0;
    bool dry_ = false;
};

} // namespace maj_audio
