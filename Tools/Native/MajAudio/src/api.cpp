// Checks the arguments of the public interface and forwards the calls.
#include <algorithm>
#include <new>

#include "decoder.h"
#include "engine.h"
#include "engine_handles.h"
#include "maj_audio.h"

using namespace maj_audio;

namespace {

// Returns whether the caller knows at least the current members of a structure.
template <typename Structure>
bool IsComplete(const Structure* structure) {
    return structure && structure->struct_size >= sizeof(Structure);
}

template <typename Handle, typename Object>
int32_t MakeHandle(MajAudioResult result, const std::shared_ptr<Engine>& engine, Object* object, Handle** handle) {
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    *handle = new (std::nothrow) Handle { engine, object };
    if (!*handle) {
        engine->Destroy(object);
        return MAJ_AUDIO_ERROR_MEMORY;
    }
    return MAJ_AUDIO_OK;
}

} // namespace

int32_t MajAudio_GetApiVersion(void) {
    return MAJ_AUDIO_API_VERSION;
}

// ---------------------------------------------------------------------------------------------------------------- Engine

int32_t MajAudio_EngineCreate(const MajAudioEngineConfig* config, MajAudioEngine** engine) {
    if (!engine) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *engine = nullptr;
    if (!IsComplete(config)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::shared_ptr<Engine> created;
    const MajAudioResult result = Engine::Create(*config, &created);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    *engine = new (std::nothrow) MajAudioEngine { std::move(created) };
    return *engine ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

void MajAudio_EngineDestroy(MajAudioEngine* engine) {
    if (engine) {
        engine->engine->Shutdown();
        delete engine;
    }
}

int32_t MajAudio_EngineSetSuspended(MajAudioEngine* engine, int32_t suspended) {
    return engine ? engine->engine->SetSuspended(suspended != 0) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineSetMasterVolume(MajAudioEngine* engine, float volume) {
    return engine ? engine->engine->SetMasterVolume(volume) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineSetOutputMatrix(MajAudioEngine* engine, const float* matrix) {
    return engine && matrix ? engine->engine->SetOutputMatrix(matrix) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineGetStatus(MajAudioEngine* engine, MajAudioEngineStatus* status) {
    return engine && IsComplete(status) ? engine->engine->GetStatus(status) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineRender(MajAudioEngine* engine, float* destination, int32_t frames) {
    return engine && destination && frames > 0 ? engine->engine->RenderOffline(destination, frames) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineBeginGroup(MajAudioEngine* engine) {
    return engine ? engine->engine->BeginGroup() : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_EngineEndGroup(MajAudioEngine* engine) {
    return engine ? engine->engine->EndGroup() : MAJ_AUDIO_ERROR_ARGUMENT;
}

// ------------------------------------------------------------------------------------------------- Tracks and decoders

int32_t MajAudio_TrackOpen(const void* data, int64_t size, MajAudioTrack** track) {
    if (!track) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *track = nullptr;
    if (!data || size <= 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::shared_ptr<Track> opened;
    const MajAudioResult result = Track::Open(data, static_cast<size_t>(size), &opened);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    *track = new (std::nothrow) MajAudioTrack { std::move(opened) };
    return *track ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

int32_t MajAudio_TrackGetInfo(MajAudioTrack* track, MajAudioTrackInfo* info) {
    if (!track || !IsComplete(info)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    const uint32_t size = info->struct_size;
    *info = track->track->info();
    info->struct_size = size;
    return MAJ_AUDIO_OK;
}

void MajAudio_TrackRelease(MajAudioTrack* track) {
    delete track;
}

int32_t MajAudio_DecoderCreate(MajAudioTrack* track, int32_t sample_rate, int32_t channels, MajAudioDecoder** decoder) {
    if (!decoder) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *decoder = nullptr;
    if (!track || sample_rate < 0 || channels < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::unique_ptr<Decoder> created;
    const MajAudioResult result = track->track->CreateDecoder(sample_rate, channels, &created);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    *decoder = new (std::nothrow) MajAudioDecoder { std::move(created) };
    return *decoder ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

int32_t MajAudio_DecoderRead(MajAudioDecoder* decoder, float* destination, int32_t frames) {
    if (!decoder || !destination || frames < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    return frames > 0 ? decoder->decoder->Read(destination, frames) : 0;
}

int32_t MajAudio_DecoderSeek(MajAudioDecoder* decoder, int64_t frame) {
    return decoder && frame >= 0 ? decoder->decoder->Seek(frame) : MAJ_AUDIO_ERROR_ARGUMENT;
}

void MajAudio_DecoderDestroy(MajAudioDecoder* decoder) {
    delete decoder;
}

int32_t MajAudio_FeedCreate(int64_t content_length, int32_t capacity, MajAudioFeed** feed) {
    if (!feed) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *feed = nullptr;
    if (content_length < 0 || capacity < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    std::shared_ptr<Feed> created = Feed::Create(content_length, capacity);
    if (created) {
        *feed = new (std::nothrow) MajAudioFeed { std::move(created), false };
    }
    return *feed ? MAJ_AUDIO_OK : MAJ_AUDIO_ERROR_MEMORY;
}

int32_t MajAudio_FeedWrite(MajAudioFeed* feed, const void* data, int32_t size) {
    if (!feed || size < 0 || (size > 0 && !data)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    return feed->feed->Write(data, size);
}

int32_t MajAudio_FeedEnd(MajAudioFeed* feed, int32_t failed) {
    if (!feed) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    if (!feed->ended.exchange(true)) {
        feed->feed->End(failed != 0);
    }
    return MAJ_AUDIO_OK;
}

void MajAudio_FeedRelease(MajAudioFeed* feed) {
    if (feed) {
        // A writer that gives up without a word did not complete the file.
        MajAudio_FeedEnd(feed, 1);
        delete feed;
    }
}

// -------------------------------------------------------------------------------------------------------------- Channels

int32_t MajAudio_ChannelCreate(MajAudioEngine* engine, MajAudioTrack* track, const MajAudioChannelConfig* config,
                               MajAudioChannel** channel) {
    if (!channel) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *channel = nullptr;
    if (!engine || !track || !IsComplete(config)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    Channel* created = nullptr;
    const MajAudioResult result = engine->engine->CreateChannel(track->track, *config, &created);
    return MakeHandle(result, engine->engine, created, channel);
}

int32_t MajAudio_ChannelCreateFromFeed(MajAudioEngine* engine, MajAudioFeed* feed, MajAudioChannel** channel) {
    if (!channel) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *channel = nullptr;
    if (!engine || !feed) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    // Copies, because this call may block until after both handles are gone.
    const std::shared_ptr<Engine> owner = engine->engine;
    const std::shared_ptr<Feed> source = feed->feed;
    Channel* created = nullptr;
    const MajAudioResult result = owner->CreateChannel(source, &created);
    return MakeHandle(result, owner, created, channel);
}

int32_t MajAudio_ChannelCreateSequence(MajAudioEngine* engine, const MajAudioSequenceConfig* config, MajAudioChannel** channel) {
    if (!channel) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *channel = nullptr;
    if (!engine || !IsComplete(config)) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    Channel* created = nullptr;
    const MajAudioResult result = engine->engine->CreateChannel(*config, &created);
    return MakeHandle(result, engine->engine, created, channel);
}

void MajAudio_ChannelDestroy(MajAudioChannel* channel) {
    if (channel) {
        channel->engine->Destroy(channel->channel);
        delete channel;
    }
}

int32_t MajAudio_ChannelPlay(MajAudioChannel* channel, int32_t restart) {
    return channel ? channel->engine->Play(channel->channel, restart != 0) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelPause(MajAudioChannel* channel) {
    return channel ? channel->engine->Pause(channel->channel) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelStop(MajAudioChannel* channel) {
    return channel ? channel->engine->Stop(channel->channel) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelIsPlaying(MajAudioChannel* channel) {
    if (!channel) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    bool playing = false;
    const MajAudioResult result = channel->engine->IsPlaying(channel->channel, &playing);
    if (result != MAJ_AUDIO_OK) {
        return result;
    }
    return playing ? 1 : 0;
}

int32_t MajAudio_ChannelSetPosition(MajAudioChannel* channel, double seconds) {
    return channel ? channel->engine->SetPosition(channel->channel, seconds) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetPosition(MajAudioChannel* channel, double* seconds) {
    return channel && seconds ? channel->engine->GetPosition(channel->channel, seconds) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetHeardPosition(MajAudioChannel* channel, double* seconds) {
    return channel && seconds ? channel->engine->GetHeardPosition(channel->channel, seconds) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetLength(MajAudioChannel* channel, double* seconds) {
    return channel && seconds ? channel->engine->GetLength(channel->channel, seconds) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelSetVolume(MajAudioChannel* channel, float volume) {
    return channel ? channel->engine->SetVolume(channel->channel, volume) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetVolume(MajAudioChannel* channel, float* volume) {
    return channel && volume ? channel->engine->GetVolume(channel->channel, volume) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelSetSpeed(MajAudioChannel* channel, float speed) {
    return channel ? channel->engine->SetSpeed(channel->channel, speed) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetSpeed(MajAudioChannel* channel, float* speed) {
    return channel && speed ? channel->engine->GetSpeed(channel->channel, speed) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelSetLoop(MajAudioChannel* channel, int32_t loop) {
    return channel ? channel->engine->SetLoop(channel->channel, loop != 0) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_ChannelGetLoop(MajAudioChannel* channel, int32_t* loop) {
    if (!channel || !loop) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    bool value = false;
    const MajAudioResult result = channel->engine->GetLoop(channel->channel, &value);
    *loop = value;
    return result;
}

// ------------------------------------------------------------------------------------------------------------- Recorders

int32_t MajAudio_RecorderCreate(MajAudioEngine* engine, int32_t capacity_frames, MajAudioRecorder** recorder) {
    if (!recorder) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    *recorder = nullptr;
    if (!engine) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    Recorder* created = nullptr;
    const MajAudioResult result = engine->engine->CreateRecorder(capacity_frames, &created);
    return MakeHandle(result, engine->engine, created, recorder);
}

void MajAudio_RecorderDestroy(MajAudioRecorder* recorder) {
    if (recorder) {
        recorder->engine->Destroy(recorder->recorder);
        delete recorder;
    }
}

int32_t MajAudio_RecorderStart(MajAudioRecorder* recorder) {
    return recorder ? recorder->engine->StartRecorder(recorder->recorder) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_RecorderStop(MajAudioRecorder* recorder) {
    return recorder ? recorder->engine->StopRecorder(recorder->recorder) : MAJ_AUDIO_ERROR_ARGUMENT;
}

int32_t MajAudio_RecorderRead(MajAudioRecorder* recorder, float* destination, int32_t frames) {
    if (!recorder || !destination || frames < 0) {
        return MAJ_AUDIO_ERROR_ARGUMENT;
    }
    int32_t read = 0;
    const MajAudioResult result = recorder->engine->ReadRecorder(recorder->recorder, destination, frames, &read);
    return result == MAJ_AUDIO_OK ? read : result;
}

int32_t MajAudio_RecorderGetStatus(MajAudioRecorder* recorder, MajAudioRecorderStatus* status) {
    return recorder && IsComplete(status) ? recorder->engine->GetRecorderStatus(recorder->recorder, status)
                                          : MAJ_AUDIO_ERROR_ARGUMENT;
}
