#include "channel_stream.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <new>
#include <utility>

namespace maj_audio {
namespace {

constexpr double kBufferSeconds = 0.4;
// A stream starts, and continues after it ran dry, with this much audio: enough to survive the next few callbacks while the
// worker catches up, too little to be noticed as a delay.
constexpr uint32_t kReadyBlocks = 8;
// Enough for a second of blocks at a changed speed, each of which has its own position.
constexpr uint32_t kHistoryCapacity = 256;
constexpr uint64_t kNoGeneration = ~uint64_t { 0 };

// How long the worker sleeps before it looks for free blocks, which the audio thread cannot announce. All of these are far
// below the length of the buffer.
constexpr int kSleepMilliseconds = 20;
constexpr int kSeekSleepMilliseconds = 2;
constexpr int kMaximumSleepMilliseconds = 100;

} // namespace

StreamChannel::StreamChannel(std::unique_ptr<BlockProducer> producer, std::shared_ptr<Feed> feed, int64_t length,
                             const StreamOptions& options)
    : Channel(options.pre_roll, kHistoryCapacity), producer_(std::move(producer)), feed_(std::move(feed)),
      enable_speed_(options.enable_speed), starvations_(*options.starvations), length_(length),
      finished_generation_(kNoGeneration), exhausted_generation_(kNoGeneration) {
    queue_.Allocate(static_cast<uint32_t>(std::ceil(kBufferSeconds * options.sample_rate / kBlockFrames)));
}

StreamChannel::~StreamChannel() {
    RequestStop();
    WaitForStop();
}

MajAudioResult StreamChannel::Finish(std::unique_ptr<Decoder> decoder, int32_t decoder_channels, std::shared_ptr<Feed> feed,
                                     int64_t track_length, const StreamOptions& options, std::unique_ptr<Channel>* channel) {
    const bool seekable = feed == nullptr;
    // The length of a download is only a claim until its end arrives.
    std::unique_ptr<StreamSource> source(new (std::nothrow) StreamSource(std::move(decoder), decoder_channels, options.pre_roll,
                                                                         seekable ? track_length : -1, seekable));
    std::unique_ptr<TempoStretcher> stretcher(options.enable_speed ? new (std::nothrow) TempoStretcher(options.sample_rate, kStereo)
                                                                   : nullptr);
    if (!source || (options.enable_speed && !stretcher)) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    std::unique_ptr<BlockProducer> producer(new (std::nothrow) BlockProducer(std::move(source), std::move(stretcher)));
    const int64_t length = track_length < 0 ? -1 : options.pre_roll + track_length;
    channel->reset(new (std::nothrow) StreamChannel(std::move(producer), std::move(feed), length, options));
    return *channel ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

MajAudioResult StreamChannel::Create(const std::shared_ptr<Track>& track, const StreamOptions& options,
                                     std::unique_ptr<Channel>* channel) {
    const int32_t channels = std::min(track->info().channels, kStereo);
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = track->CreateDecoder(options.sample_rate, channels, &decoder);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    return Finish(std::move(decoder), channels, nullptr, track->FrameCountAt(options.sample_rate), options, channel);
}

MajAudioResult StreamChannel::Create(const std::shared_ptr<Feed>& feed, const StreamOptions& options,
                                     std::unique_ptr<Channel>* channel) {
    MajAudioTrackInfo info {};
    info.struct_size = sizeof(info);
    std::unique_ptr<Decoder> decoder;
    const MajAudioResult result = Feed::CreateDecoder(feed, options.sample_rate, kStereo, &info, &decoder);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    int64_t track_length = -1;
    if (info.frame_count > 0 && info.sample_rate > 0) {
        track_length = std::llround(static_cast<double>(info.frame_count) * options.sample_rate / info.sample_rate);
    }
    return Finish(std::move(decoder), kStereo, feed, track_length, options, channel);
}

// -------------------------------------------------------------------------------------------------------- Control threads

MajAudioResult StreamChannel::Prepare() {
    if (thread_.started()) {
        return MAJ_AUDIO_OK;
    }
    const auto body = [](void* self) { static_cast<StreamChannel*>(self)->Decode(); };
    return thread_.Start("MajAudio stream", body, this) ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

void StreamChannel::OnSubmitted(const Command& command) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        switch (command.type) {
            case CommandType::kPlay:
                if (command.flag) {
                    work_.generation = command.serial;
                    work_.frame = 0;
                }
                work_.acknowledged_serial = command.serial;
                break;
            case CommandType::kPause:
                work_.acknowledged_serial = command.serial;
                break;
            case CommandType::kSeek:
                work_.generation = command.serial;
                work_.frame = command.target;
                work_.acknowledged_serial = command.serial;
                break;
            case CommandType::kSpeed:
                work_.speed = command.values[0];
                break;
            case CommandType::kLoop:
                work_.loop = command.flag;
                break;
            default:
                return;
        }
        ++work_.revision;
    }
    wake_.notify_one();
}

void StreamChannel::RequestStop() {
    if (feed_) {
        feed_->Abort();
    }
    {
        std::lock_guard<std::mutex> lock(mutex_);
        stopping_.store(true, std::memory_order_relaxed);
    }
    wake_.notify_one();
}

// ----------------------------------------------------------------------------------------------------------- Worker thread

void StreamChannel::Decode() {
    RequestTimelyScheduling();
    std::unique_lock<std::mutex> lock(mutex_);
    while (!stopping_.load(std::memory_order_relaxed)) {
        Work work = work_;
        const uint64_t restart = restart_generation_.load(std::memory_order_acquire);
        if (restart > work.generation) {
            work.generation = restart;
            work.frame = 0;
        }
        lock.unlock();
        const bool made_progress = DecodeOnce(work);
        lock.lock();
        if (made_progress) {
            sleep_milliseconds_ = 0;
        } else if (work.revision == work_.revision && !stopping_.load(std::memory_order_relaxed)) {
            Sleep(lock);
        }
    }
}

bool StreamChannel::DecodeOnce(const Work& work) {
    if (work.generation != decoded_generation_) {
        producer_->Seek(work.frame);
        decoded_generation_ = work.generation;
        blocks_of_generation_ = 0;
    }
    producer_->SetSpeed(work.speed);
    producer_->SetLoop(work.loop);
    if (producer_->finished()) {
        if (work.loop) {
            exhausted_generation_.store(decoded_generation_, std::memory_order_release);
        }
        return false;
    }
    AudioBlock* const block = queue_.Writable();
    if (!block) {
        return false;
    }
    finished_generation_.store(kNoGeneration, std::memory_order_relaxed);
    producer_->Produce(block);
    block->generation = decoded_generation_;
    queue_.Push();
    ++blocks_of_generation_;
    if (producer_->finished()) {
        if (!seekable()) {
            length_.store(producer_->source_position(), std::memory_order_relaxed);
        }
        // After the push, so that whoever sees this also sees the last block.
        finished_generation_.store(decoded_generation_, std::memory_order_release);
    }
    return true;
}

void StreamChannel::Sleep(std::unique_lock<std::mutex>& lock) {
    const ChannelState current = state();
    if (current.serial >= work_.acknowledged_serial && !current.playing) {
        // From this state on, the audio thread changes nothing before the next command, which wakes this thread. But it may have
        // done so since DecodeOnce, which nobody announces. Looking after the state was read finds all of that.
        if (!HasWork()) {
            wake_.wait(lock);
        }
        return;
    }
    // Outdated blocks go away in the next callback, so look again soon after a seek.
    const bool outdated = blocks_of_generation_ < queue_.size();
    const int shortest = outdated ? kSeekSleepMilliseconds : kSleepMilliseconds;
    sleep_milliseconds_ = std::clamp(2 * sleep_milliseconds_, shortest, kMaximumSleepMilliseconds);
    wake_.wait_for(lock, std::chrono::milliseconds(sleep_milliseconds_));
}

bool StreamChannel::HasWork() const {
    return restart_generation_.load(std::memory_order_acquire) > decoded_generation_ || (!producer_->finished() && !queue_.full());
}

// ------------------------------------------------------------------------------------------------------------ Audio thread

AudioBlock* StreamChannel::CurrentBlock() {
    AudioBlock* block = queue_.At(0);
    while (block && block->generation < generation_) {
        queue_.Pop();
        offset_ = 0;
        block = queue_.At(0);
    }
    // A later generation belongs to a command that this callback has not received yet.
    return block && block->generation == generation_ ? block : nullptr;
}

bool StreamChannel::Reposition(int64_t frame, uint64_t serial, bool requested) {
    if (!seekable()) {
        return false;
    }
    generation_ = serial;
    offset_ = 0;
    position_ = static_cast<double>(frame);
    dry_ = false;
    if (!requested) {
        restart_generation_.store(serial, std::memory_order_release);
    }
    // Frees the blocks at once, so the worker can use them while the channel waits or is paused.
    CurrentBlock();
    return true;
}

bool StreamChannel::Ready() {
    // Read before the queue, because the worker pushes the last block before it says that the track is over.
    const bool finished = finished_generation_.load(std::memory_order_acquire) == generation_;
    return CurrentBlock() && (finished || queue_.size() >= kReadyBlocks);
}

bool StreamChannel::HasDecoded(int32_t frames) {
    // The caller that renders may be the one that writes the download, so waiting for that could last forever.
    if (!seekable() || NothingFollows()) {
        return true;
    }
    if (!Ready()) {
        return false;
    }
    int32_t decoded = -offset_;
    uint32_t index = 0;
    for (const AudioBlock* block = queue_.At(0); block && decoded < frames; block = queue_.At(++index)) {
        decoded += block->frames;
    }
    return decoded >= frames || queue_.full();
}

double StreamChannel::rate() {
    if (dry_) {
        return 0;
    }
    const AudioBlock* const block = CurrentBlock();
    return block ? block->step : 1;
}

bool StreamChannel::NothingFollows() const {
    return exhausted_generation_.load(std::memory_order_acquire) == generation_
        || (!loop() && finished_generation_.load(std::memory_order_acquire) == generation_);
}

void StreamChannel::RunDry(int64_t frame) {
    if (!dry_) {
        dry_ = true;
        // Only this thread writes the counter.
        starvations_.store(starvations_.load(std::memory_order_relaxed) + 1, std::memory_order_relaxed);
        PushPosition(frame, position_, 0);
    }
}

void StreamChannel::MixAudio(float* destination, int32_t frames, int64_t first_frame) {
    if (dry_ && !Ready()) {
        if (NothingFollows() && !CurrentBlock()) {
            End(first_frame);
        }
        return;
    }
    dry_ = false;
    int32_t done = 0;
    while (true) {
        const bool nothing_follows = NothingFollows();
        AudioBlock* const block = CurrentBlock();
        if (!block) {
            if (nothing_follows) {
                End(first_frame + done);
            } else if (done < frames) {
                RunDry(first_frame + done);
            }
            return;
        }
        if (offset_ == 0) {
            position_ = block->position;
        }
        PushPosition(first_frame + done, position_, block->step);
        if (done == frames) {
            return;
        }
        const int32_t count = std::min(frames - done, block->frames - offset_);
        gain().Mix(destination + kStereo * done, block->samples + kStereo * offset_, count, done, 1);
        done += count;
        offset_ += count;
        position_ = block->position + offset_ * block->step;
        if (offset_ < block->frames) {
            continue;
        }
        position_ = block->end_position;
        const bool ends = block->ends_stream || (block->ends_pass && !loop());
        queue_.Pop();
        offset_ = 0;
        if (ends) {
            End(first_frame + done);
            return;
        }
    }
}

void StreamChannel::Peek(float* destination, int32_t frames) {
    int32_t offset = offset_;
    int32_t done = 0;
    for (uint32_t index = 0; done < frames; ++index) {
        const AudioBlock* const block = queue_.At(index);
        if (!block || block->generation != generation_) {
            return;
        }
        const int32_t count = std::min(frames - done, block->frames - offset);
        const float* const source = block->samples + kStereo * offset;
        std::copy(source, source + kStereo * count, destination + kStereo * done);
        done += count;
        offset = 0;
        if (block->ends_pass) {
            return;
        }
    }
}

} // namespace maj_audio
