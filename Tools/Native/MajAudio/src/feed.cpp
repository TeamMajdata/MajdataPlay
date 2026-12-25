#include "feed.h"

#include <algorithm>
#include <cstring>

#include "log.h"

namespace maj_audio {
namespace {

constexpr int32_t kDefaultCapacity = 1 << 20;

} // namespace

std::shared_ptr<Feed> Feed::Create(int64_t content_length, int32_t capacity) {
    const int32_t size = capacity > 0 ? capacity : kDefaultCapacity;
    return std::make_shared<FeedQueue>(std::max<int64_t>(0, content_length), static_cast<size_t>(size));
}

int32_t FeedQueue::Write(const void* data, int32_t size) {
    const std::lock_guard<std::mutex> lock(mutex_);
    if (ended_ || aborted_) {
        return MAJ_AUDIO_ERROR_UNAVAILABLE;
    }
    const size_t accepted = std::min(static_cast<size_t>(std::max(size, 0)), buffer_.size() - size_);
    const size_t end = (start_ + size_) % buffer_.size();
    const size_t first = std::min(accepted, buffer_.size() - end);
    const auto* bytes = static_cast<const uint8_t*>(data);
    std::copy_n(bytes, first, buffer_.data() + end);
    std::copy_n(bytes + first, accepted - first, buffer_.data());
    size_ += accepted;
    if (accepted > 0) {
        changed_.notify_one();
    }
    return static_cast<int32_t>(accepted);
}

void FeedQueue::End(bool failed) {
    if (failed) {
        Log(MAJ_AUDIO_LOG_WARNING, "The download failed, so its audio ends early");
    }
    const std::lock_guard<std::mutex> lock(mutex_);
    ended_ = true;
    changed_.notify_one();
}

void FeedQueue::Abort() {
    const std::lock_guard<std::mutex> lock(mutex_);
    aborted_ = true;
    changed_.notify_one();
}

bool FeedQueue::Read(std::vector<uint8_t>* destination) {
    std::unique_lock<std::mutex> lock(mutex_);
    changed_.wait(lock, [this] { return size_ > 0 || ended_ || aborted_; });
    if (aborted_ || size_ == 0) {
        return false;
    }
    const size_t first = std::min(size_, buffer_.size() - start_);
    destination->insert(destination->end(), buffer_.data() + start_, buffer_.data() + start_ + first);
    destination->insert(destination->end(), buffer_.data(), buffer_.data() + size_ - first);
    start_ = 0;
    size_ = 0;
    return true;
}

bool FeedQueue::aborted() {
    const std::lock_guard<std::mutex> lock(mutex_);
    return aborted_;
}

} // namespace maj_audio
