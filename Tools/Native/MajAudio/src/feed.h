// The queue between the thread that downloads a file and the one that decodes it.
#pragma once

#include <condition_variable>
#include <cstddef>
#include <cstdint>
#include <mutex>
#include <vector>

#include "decoder.h"

namespace maj_audio {

class FeedQueue : public Feed {
public:
    FeedQueue(int64_t content_length, size_t capacity) : content_length_(content_length), buffer_(capacity) {}
    int32_t Write(const void* data, int32_t size) override;
    void End(bool failed) override;
    void Abort() override;

    // Waits for data and appends all of it to the destination. Returns false at the end and after Abort.
    bool Read(std::vector<uint8_t>* destination);
    bool aborted();
    // Zero when it is unknown.
    int64_t content_length() const { return content_length_; }

private:
    const int64_t content_length_;
    std::mutex mutex_;
    std::condition_variable changed_;
    // A ring.
    std::vector<uint8_t> buffer_;
    size_t start_ = 0;
    size_t size_ = 0;
    bool ended_ = false;
    bool aborted_ = false;
};

} // namespace maj_audio
