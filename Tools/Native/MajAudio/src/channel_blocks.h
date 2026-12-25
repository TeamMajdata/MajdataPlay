// Decoded audio on its way from the worker thread of a stream to the audio thread.
#pragma once

#include <atomic>
#include <cstdint>
#include <memory>

#include "engine_mix.h"

namespace maj_audio {

constexpr int32_t kBlockFrames = 256;

struct AudioBlock {
    // The serial of the command that moved the stream to this audio.
    uint64_t generation;
    // The timeline frame of the first sample, and the timeline frames per output frame.
    double position;
    double step;
    int32_t frames;
    // The timeline frame after the last sample. At the end of a pass this is the exact end, whatever the steps add up to.
    double end_position;
    // The track ends after this block, where the channel either loops or ends.
    bool ends_pass;
    // Nothing can follow this block, even if the channel loops.
    bool ends_stream;
    float samples[kBlockFrames * kStereo];
};

// A ring of blocks with one writer, the worker, and one reader, the audio thread.
class BlockQueue {
public:
    bool Allocate(uint32_t capacity);
    bool allocated() const { return blocks_ != nullptr; }

    // Worker: gets the block to fill, or null while the queue is full. Push makes it visible to the reader.
    AudioBlock* Writable();
    void Push();

    // Audio thread: gets a block by its distance from the oldest one, or null when there are fewer.
    AudioBlock* At(uint32_t index);
    void Pop();

    // Both threads: the number of blocks, which the other thread may be changing.
    uint32_t size() const;
    bool full() const { return size() == capacity_; }

private:
    uint32_t capacity_ = 0;
    std::unique_ptr<AudioBlock[]> blocks_;
    std::atomic<uint64_t> written_ { 0 };
    std::atomic<uint64_t> read_ { 0 };
};

} // namespace maj_audio
