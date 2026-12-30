// The objects behind the opaque handles of the public interface.
#pragma once

#include <atomic>
#include <memory>

#include "decoder.h"
#include "engine.h"

struct MajAudioEngine {
    std::shared_ptr<maj_audio::Engine> engine;
};

struct MajAudioTrack {
    std::shared_ptr<maj_audio::Track> track;
};

struct MajAudioDecoder {
    std::unique_ptr<maj_audio::Decoder> decoder;
};

struct MajAudioFeed {
    std::shared_ptr<maj_audio::Feed> feed;
    std::atomic<bool> ended;
};

// Channels and recorders keep the engine alive, so they can still be destroyed after it.
struct MajAudioChannel {
    std::shared_ptr<maj_audio::Engine> engine;
    maj_audio::Channel* channel;
};

struct MajAudioRecorder {
    std::shared_ptr<maj_audio::Engine> engine;
    maj_audio::Recorder* recorder;
};
