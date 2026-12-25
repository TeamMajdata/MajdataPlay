#include "engine.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <limits>
#include <new>

#include "channel_sequence.h"
#include "channel_stream.h"
#include "log.h"

namespace maj_audio {
namespace {

constexpr int32_t kDefaultSampleRate = 48000;
constexpr int32_t kMinimumSampleRate = 8000;
constexpr int32_t kMaximumSampleRate = 192000;
constexpr float kMinimumSpeed = 0.25f;
constexpr float kMaximumSpeed = 4;
constexpr int64_t kStallNs = 100000000;
// How often the cleaner looks whether the audio thread has let go of a destroyed object: about once per callback.
constexpr std::chrono::milliseconds kCleanInterval { 5 };

// The object that must stay alive until the audio thread has applied a command.
Shared* TargetOf(const Command& command) {
    if (command.channel) {
        return command.channel;
    }
    return command.recorder;
}

} // namespace

// -------------------------------------------------------------------------------------------------------------- Lifetime

Engine::Engine(std::unique_ptr<Output> output, OfflineOutput* offline, int32_t sample_rate)
    : output_(std::move(output)), offline_(offline), sample_rate_(sample_rate) {}

MajAudioResult Engine::Create(const MajAudioEngineConfig& config, std::shared_ptr<Engine>* engine) {
    MajAudioEngineConfig complete = config;
    if (complete.sample_rate == 0) {
        complete.sample_rate = kDefaultSampleRate;
    }
    if (complete.sample_rate < kMinimumSampleRate || complete.sample_rate > kMaximumSampleRate || complete.callback_frames < 0
        || complete.offline_latency_frames < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    if (complete.output == MAJ_AUDIO_OUTPUT_OFFLINE) {
        auto* const offline = new (std::nothrow) OfflineOutput(complete.sample_rate, complete.offline_latency_frames);
        return offline ? Create(std::unique_ptr<Output>(offline), offline, complete.sample_rate, engine) : MAJ_AUDIO_ERROR_MEMORY;
    }
    if (complete.output != MAJ_AUDIO_OUTPUT_DEVICE) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::unique_ptr<Output> device = CreateDeviceOutput(complete);
    return device ? Create(std::move(device), nullptr, complete.sample_rate, engine) : MAJ_AUDIO_ERROR_DEVICE;
}

MajAudioResult Engine::Create(std::unique_ptr<Output> output, OfflineOutput* offline, int32_t sample_rate,
                              std::shared_ptr<Engine>* engine) {
    std::shared_ptr<Engine> created(new (std::nothrow) Engine(std::move(output), offline, sample_rate));
    if (!created) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    const MajAudioResult result = created->Start();
    if (result == MAJ_AUDIO_OK) {
        *engine = std::move(created);
    }
    return result;
}

MajAudioResult Engine::Start() {
    const auto body = [](void* self) { static_cast<Engine*>(self)->CleanUp(); };
    if (!commands_.Allocate() || !cleaner_.Start("MajAudio cleaner", body, this)) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    last_callback_ns_.store(MonotonicNow(), std::memory_order_relaxed);
    return output_->Start(this);
}

Engine::~Engine() {
    if (!closed_.load(std::memory_order_relaxed)) {
        Shutdown();
    }
    // Objects that another thread destroyed during the shutdown.
    FreeGarbage();
}

void Engine::Shutdown() {
    {
        std::lock_guard<std::mutex> lock(control_mutex_);
        closed_.store(true, std::memory_order_relaxed);
        for (const PendingGroup& group : groups_) {
            for (const PendingCommand& pending : group.commands) {
                Release(TargetOf(pending.command));
            }
        }
        groups_.clear();
    }
    {
        std::lock_guard<std::mutex> lock(output_mutex_);
        output_->Stop();
    }
    {
        std::lock_guard<std::mutex> lock(cleaner_mutex_);
        cleaner_stopping_ = true;
    }
    cleaner_wake_.notify_one();
    cleaner_.Join();
    {
        std::lock_guard<std::mutex> reclaim_lock(reclaim_mutex_);
        std::vector<Shared*> objects;
        {
            std::lock_guard<std::mutex> lock(control_mutex_);
            objects = objects_;
        }
        for (Shared* object : objects) {
            object->RequestStop();
        }
        for (Shared* object : objects) {
            object->WaitForStop();
        }
    }
    DropEverything();
    FreeGarbage();
}

void Engine::Release(Shared* object) {
    if (object && object->DropReference()) {
        garbage_.Push(object);
    }
}

int Engine::FreeGarbage() {
    std::lock_guard<std::mutex> reclaim_lock(reclaim_mutex_);
    return garbage_.FreeAll([this](Shared* object) {
        std::lock_guard<std::mutex> lock(control_mutex_);
        objects_.erase(std::remove(objects_.begin(), objects_.end(), object), objects_.end());
    });
}

void Engine::Destroy(Shared* object) {
    object->Close();
    object->RequestStop();
    bool has_cleaner = false;
    {
        std::lock_guard<std::mutex> lock(cleaner_mutex_);
        has_cleaner = !cleaner_stopping_;
        if (has_cleaner) {
            ++doomed_objects_;
        }
    }
    Release(object);
    if (has_cleaner) {
        cleaner_wake_.notify_one();
    } else {
        FreeGarbage();
    }
}

void Engine::CleanUp() {
    std::unique_lock<std::mutex> lock(cleaner_mutex_);
    while (!cleaner_stopping_) {
        if (doomed_objects_ == 0) {
            cleaner_wake_.wait(lock);
            continue;
        }
        lock.unlock();
        if (IsStalled()) {
            ApplyCommandsWithoutOutput();
        }
        const int freed = FreeGarbage();
        lock.lock();
        doomed_objects_ -= freed;
        if (doomed_objects_ > 0 && !cleaner_stopping_) {
            cleaner_wake_.wait_for(lock, kCleanInterval);
        }
    }
}

bool Engine::IsStalled() const {
    return MonotonicNow() - last_callback_ns_.load(std::memory_order_relaxed) > kStallNs;
}

// ---------------------------------------------------------------------------------------------------------------- Output

MajAudioResult Engine::SetSuspended(bool suspended) {
    std::lock_guard<std::mutex> lock(output_mutex_);
    output_->SetSuspended(suspended);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::SetMasterVolume(float volume) {
    if (!std::isfinite(volume) || volume < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    Command command = MakeCommandLocked(CommandType::kMasterVolume, nullptr);
    command.values[0] = std::min(volume, 1.0f);
    return PublishLocked(&command, 1) ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_BUSY;
}

MajAudioResult Engine::SetOutputMatrix(const float* gains) {
    if (!std::all_of(gains, gains + 4, [](float gain) { return std::isfinite(gain); })) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    Command command = MakeCommandLocked(CommandType::kOutputMatrix, nullptr);
    std::copy_n(gains, 4, command.values);
    return PublishLocked(&command, 1) ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_BUSY;
}

MajAudioResult Engine::GetStatus(MajAudioEngineStatus* status) {
    const OutputStatus output = output_->GetStatus();
    status->running = output.running;
    status->low_latency = output.low_latency;
    status->sample_rate = sample_rate_;
    status->callback_frames = output.callback_frames;
    status->active_channels = active_channels_.load(std::memory_order_relaxed);
    status->underruns = output.underruns;
    status->reopen_count = output.reopen_count;
    status->starvations = starvations_.load(std::memory_order_relaxed);
    status->reserved = 0;
    status->mixed_frames = mixed_frames_.load(std::memory_order_acquire);
    status->callbacks = callbacks_.load(std::memory_order_relaxed);
    status->latency_seconds = latency_seconds_.load(std::memory_order_relaxed);
    status->average_load = average_load_.load(std::memory_order_relaxed);
    status->peak_load = peak_load_.load(std::memory_order_relaxed);
    return MAJ_AUDIO_OK;
}

bool Engine::HeardFrame(double* frame) const {
    OutputClock clock {};
    if (!output_->GetClock(&clock)) {
        return false;
    }
    const double elapsed = static_cast<double>(std::max<int64_t>(Now() - clock.time_ns, 0)) / 1e9;
    const auto mixed = static_cast<double>(mixed_frames_.load(std::memory_order_acquire));
    *frame = std::min(clock.frame + elapsed * sample_rate_, mixed);
    return true;
}

// -------------------------------------------------------------------------------------------------------------- Commands

Command Engine::MakeCommandLocked(CommandType type, Channel* channel) {
    Command command {};
    command.type = type;
    command.serial = ++latest_serial_;
    command.channel = channel;
    return command;
}

bool Engine::PublishLocked(Command* commands, int count) {
    for (int i = 0; i < count; ++i) {
        commands[i].group = commands[0].serial;
        if (Shared* const target = TargetOf(commands[i])) {
            target->AddReference();
        }
    }
    bool published = commands_.Publish(commands, count);
    if (!published && !offline_ && IsStalled()) {
        // A suspended device never empties the queue, but the callers go on. The offline output is not stalled, only idle.
        ApplyCommandsWithoutOutput();
        published = commands_.Publish(commands, count);
    }
    if (!published) {
        std::for_each(commands, commands + count, [this](const Command& command) { Release(TargetOf(command)); });
    }
    return published;
}

Engine::PendingGroup* Engine::CurrentGroupLocked() {
    const std::thread::id thread = std::this_thread::get_id();
    const auto group = std::find_if(groups_.begin(), groups_.end(), [thread](const PendingGroup& it) { return it.thread == thread; });
    return group == groups_.end() ? nullptr : &*group;
}

MajAudioResult Engine::SubmitLocked(Command* commands, int count, const ChannelRequest& request) {
    Channel* const channel = commands[0].channel;
    if (PendingGroup* const group = CurrentGroupLocked()) {
        for (int i = 0; i < count; ++i) {
            channel->AddReference();
            group->commands.push_back({ commands[i], channel->request });
        }
    } else {
        if (!PublishLocked(commands, count)) {
            return MAJ_AUDIO_ERROR_BUSY;
        }
        std::for_each(commands, commands + count, [channel](const Command& command) { channel->OnSubmitted(command); });
    }
    channel->request = request;
    channel->request.revision = commands[count - 1].serial;
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::BeginGroup() {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (PendingGroup* const group = CurrentGroupLocked()) {
        ++group->depth;
    } else {
        groups_.push_back({ std::this_thread::get_id(), 1, {} });
    }
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::EndGroup() {
    std::lock_guard<std::mutex> lock(control_mutex_);
    PendingGroup* const group = CurrentGroupLocked();
    if (!group) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    if (--group->depth > 0) {
        return MAJ_AUDIO_OK;
    }
    const std::vector<PendingCommand> pending = std::move(group->commands);
    groups_.erase(groups_.begin() + (group - groups_.data()));
    if (pending.empty()) {
        return MAJ_AUDIO_OK;
    }

    std::vector<Command> commands;
    commands.reserve(pending.size());
    for (const PendingCommand& it : pending) {
        commands.push_back(it.command);
    }
    const bool published = PublishLocked(commands.data(), static_cast<int>(commands.size()));
    if (published) {
        for (const PendingCommand& it : pending) {
            it.command.channel->OnSubmitted(it.command);
        }
    } else {
        // Backwards, so that every channel ends with the request from before its first command in the group.
        for (auto it = pending.rbegin(); it != pending.rend(); ++it) {
            Channel* const channel = it->command.channel;
            if (channel->request.revision == it->command.serial) {
                channel->request = it->previous_request;
            }
        }
    }
    for (const PendingCommand& it : pending) {
        Release(it.command.channel);
    }
    return published ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_BUSY;
}

// -------------------------------------------------------------------------------------------------------------- Channels

MajAudioResult Engine::ToFrames(double seconds, int32_t* frames) const {
    const double value = std::round(seconds * sample_rate_);
    if (!(value >= 0 && value <= std::numeric_limits<int32_t>::max())) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *frames = static_cast<int32_t>(value);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::Register(MajAudioResult result, std::unique_ptr<Channel> created, Channel** channel) {
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    if (!created->allocated()) {
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *channel = created.release();
    objects_.push_back(*channel);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::CreateChannel(const std::shared_ptr<Track>& track, const MajAudioChannelConfig& config, Channel** channel) {
    StreamOptions options { sample_rate_, 0, config.enable_speed != 0, &starvations_ };
    const MajAudioResult result = ToFrames(config.pre_roll_seconds, &options.pre_roll);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    std::unique_ptr<Channel> created;
    if (config.mode == MAJ_AUDIO_CHANNEL_MEMORY && !options.enable_speed) {
        const MajAudioResult decoded = ClipChannel::Create(track.get(), sample_rate_, options.pre_roll, &created);
        return Register(decoded, std::move(created), channel);
    }
    if (config.mode == MAJ_AUDIO_CHANNEL_STREAM) {
        const MajAudioResult opened = StreamChannel::Create(track, options, &created);
        return Register(opened, std::move(created), channel);
    }
    return MAJ_AUDIO_ERROR_ARGUMENT;
}

MajAudioResult Engine::CreateChannel(const std::shared_ptr<Feed>& feed, Channel** channel) {
    const StreamOptions options { sample_rate_, 0, false, &starvations_ };
    std::unique_ptr<Channel> created;
    const MajAudioResult result = StreamChannel::Create(feed, options, &created);
    return Register(result, std::move(created), channel);
}

MajAudioResult Engine::CreateChannel(const MajAudioSequenceConfig& config, Channel** channel) {
    int32_t pre_roll = 0;
    MajAudioResult result = ToFrames(config.pre_roll_seconds, &pre_roll);
    std::unique_ptr<Channel> created;
    if (result == MAJ_AUDIO_OK) {
        result = SequenceChannel::Create(config, pre_roll, &created);
    }
    return Register(result, std::move(created), channel);
}

Engine::Outlook Engine::OutlookLocked(const Channel& channel) const {
    const ChannelRequest& request = channel.request;
    // In this order: the frame count is at least as recent as the state, and the history as recent as both.
    const ChannelState state = channel.state();
    const auto mixed = static_cast<double>(mixed_frames_.load(std::memory_order_acquire));
    Outlook outlook { state.playing, state.ended, 0 };
    if (state.serial < request.state_serial) {
        outlook.playing = request.playing;
    }
    if (state.serial < request.position_serial) {
        outlook.ended = false;
        outlook.position = request.position;
    } else {
        outlook.position = channel.history().PositionAt(mixed);
    }
    return outlook;
}

MajAudioResult Engine::Play(Channel* channel, bool restart) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    const Outlook outlook = OutlookLocked(*channel);
    // A stream that still stands at its start has already decoded it, so moving it there would only cause a delay.
    const bool at_start = !outlook.playing && !outlook.ended && outlook.position == 0;
    const bool rewind = (restart || outlook.ended) && !at_start;
    if (rewind && !channel->seekable()) {
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    const MajAudioResult prepared = channel->Prepare();
    if (prepared != MAJ_AUDIO_OK) {
        return prepared;
    }
    Command command = MakeCommandLocked(CommandType::kPlay, channel);
    command.flag = rewind;
    ChannelRequest request = channel->request;
    request.state_serial = command.serial;
    request.playing = true;
    if (rewind) {
        request.position_serial = command.serial;
        request.position = 0;
    }
    if (rewind || !outlook.playing) {
        request.start_serial = command.serial;
        request.start_position = rewind ? 0 : outlook.position;
    }
    return SubmitLocked(&command, 1, request);
}

MajAudioResult Engine::Pause(Channel* channel) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    Command command = MakeCommandLocked(CommandType::kPause, channel);
    ChannelRequest request = channel->request;
    request.state_serial = command.serial;
    request.playing = false;
    request.start_serial = 0;
    return SubmitLocked(&command, 1, request);
}

MajAudioResult Engine::Stop(Channel* channel) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    const Outlook outlook = OutlookLocked(*channel);
    if (!outlook.playing && !outlook.ended && outlook.position == 0) {
        return MAJ_AUDIO_OK;
    }
    Command commands[] = { MakeCommandLocked(CommandType::kPause, channel), MakeCommandLocked(CommandType::kSeek, channel) };
    ChannelRequest request = channel->request;
    request.playing = false;
    request.start_serial = 0;
    if (!channel->seekable()) {
        // A download cannot return to its start, but it must not go on playing either.
        request.state_serial = commands[0].serial;
        const MajAudioResult result = SubmitLocked(commands, 1, request);
        return result == MAJ_AUDIO_OK ? MAJ_AUDIO_ERROR_NOT_SUPPORTED : result;
    }
    request.state_serial = commands[1].serial;
    request.position_serial = commands[1].serial;
    request.position = 0;
    return SubmitLocked(commands, 2, request);
}

MajAudioResult Engine::IsPlaying(Channel* channel, bool* playing) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *playing = OutlookLocked(*channel).playing;
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::SetPosition(Channel* channel, double seconds) {
    if (!std::isfinite(seconds)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    if (!channel->seekable()) {
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    const MajAudioResult prepared = channel->Prepare();
    if (prepared != MAJ_AUDIO_OK) {
        return prepared;
    }
    const double frame = std::clamp(std::round(seconds * sample_rate_), 0.0, static_cast<double>(channel->length()));
    const Outlook outlook = OutlookLocked(*channel);
    Command command = MakeCommandLocked(CommandType::kSeek, channel);
    command.flag = outlook.playing;
    command.target = static_cast<int64_t>(frame);
    ChannelRequest request = channel->request;
    request.state_serial = command.serial;
    request.playing = outlook.playing;
    request.position_serial = command.serial;
    request.position = frame;
    request.start_position = frame;
    return SubmitLocked(&command, 1, request);
}

MajAudioResult Engine::GetPosition(Channel* channel, double* seconds) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *seconds = ToSeconds(OutlookLocked(*channel).position);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::GetHeardPosition(Channel* channel, double* seconds) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    double heard = 0;
    if (closed_.load(std::memory_order_relaxed) || !HeardFrame(&heard)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    const bool start_is_pending = channel->state().serial < channel->request.start_serial;
    *seconds = ToSeconds(start_is_pending ? channel->request.start_position : channel->history().PositionAt(heard));
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::GetLength(Channel* channel, double* seconds) {
    const int64_t length = channel->length();
    if (closed_.load(std::memory_order_relaxed) || length < 0) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *seconds = ToSeconds(static_cast<double>(length));
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::SetVolume(Channel* channel, float volume) {
    if (!std::isfinite(volume) || volume < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    if (volume == channel->request.volume) {
        return MAJ_AUDIO_OK;
    }
    Command command = MakeCommandLocked(CommandType::kVolume, channel);
    command.values[0] = volume;
    ChannelRequest request = channel->request;
    request.volume = volume;
    return SubmitLocked(&command, 1, request);
}

MajAudioResult Engine::GetVolume(Channel* channel, float* volume) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    *volume = channel->request.volume;
    return closed_.load(std::memory_order_relaxed) ? MAJ_AUDIO_ERROR_UNAVAILABLE : MAJ_AUDIO_OK;
}

MajAudioResult Engine::SetSpeed(Channel* channel, float speed) {
    if (!(speed >= kMinimumSpeed && speed <= kMaximumSpeed)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    if (speed == channel->request.speed) {
        return MAJ_AUDIO_OK;
    }
    if (!channel->has_speed()) {
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    const Outlook outlook = OutlookLocked(*channel);
    Command commands[] = { MakeCommandLocked(CommandType::kSpeed, channel), MakeCommandLocked(CommandType::kSeek, channel) };
    commands[0].values[0] = speed;
    ChannelRequest request = channel->request;
    request.speed = speed;
    if (outlook.playing || outlook.ended) {
        return SubmitLocked(commands, 1, request);
    }
    // Decodes again from here, because the buffered audio still has the old speed.
    commands[1].target = std::llround(outlook.position);
    request.state_serial = commands[1].serial;
    request.playing = false;
    request.position_serial = commands[1].serial;
    request.position = static_cast<double>(commands[1].target);
    return SubmitLocked(commands, 2, request);
}

MajAudioResult Engine::GetSpeed(Channel* channel, float* speed) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    *speed = channel->request.speed;
    return closed_.load(std::memory_order_relaxed) ? MAJ_AUDIO_ERROR_UNAVAILABLE : MAJ_AUDIO_OK;
}

MajAudioResult Engine::SetLoop(Channel* channel, bool loop) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    if (loop == channel->request.loop) {
        return MAJ_AUDIO_OK;
    }
    if (!channel->seekable()) {
        return MAJ_AUDIO_ERROR_NOT_SUPPORTED;
    }
    Command command = MakeCommandLocked(CommandType::kLoop, channel);
    command.flag = loop;
    ChannelRequest request = channel->request;
    request.loop = loop;
    return SubmitLocked(&command, 1, request);
}

MajAudioResult Engine::GetLoop(Channel* channel, bool* loop) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    *loop = channel->request.loop;
    return closed_.load(std::memory_order_relaxed) ? MAJ_AUDIO_ERROR_UNAVAILABLE : MAJ_AUDIO_OK;
}

// ------------------------------------------------------------------------------------------------------------- Recorders

MajAudioResult Engine::CreateRecorder(int32_t capacity_frames, Recorder** recorder) {
    if (capacity_frames < 1) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::unique_ptr<Recorder> created;
    const MajAudioResult result = Recorder::Create(capacity_frames, sample_rate_, &created);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *recorder = created.release();
    objects_.push_back(*recorder);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::StartRecorder(Recorder* recorder) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    if (recorder->recording()) {
        return MAJ_AUDIO_OK;
    }
    Command command = MakeCommandLocked(CommandType::kRecord, nullptr);
    command.recorder = recorder;
    command.target = Now();
    recorder->Start(command.serial);
    if (!PublishLocked(&command, 1)) {
        recorder->Stop();
        return MAJ_AUDIO_ERROR_BUSY;
    }
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::StopRecorder(Recorder* recorder) {
    std::lock_guard<std::mutex> lock(control_mutex_);
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    recorder->Stop();
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::ReadRecorder(Recorder* recorder, float* destination, int32_t frames, int32_t* read) {
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    *read = recorder->Read(destination, frames);
    return MAJ_AUDIO_OK;
}

MajAudioResult Engine::GetRecorderStatus(Recorder* recorder, MajAudioRecorderStatus* status) {
    if (closed_.load(std::memory_order_relaxed)) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    recorder->GetStatus(status);
    return MAJ_AUDIO_OK;
}

} // namespace maj_audio
