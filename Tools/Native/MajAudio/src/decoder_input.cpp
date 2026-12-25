#include "decoder_input.h"

#include <algorithm>
#include <cstring>

namespace maj_audio {
namespace {

constexpr size_t kId3HeaderSize = 10;
constexpr uint8_t kId3FooterFlag = 0x10;

// The size of the ID3v2 tag that starts here, zero when there is none.
size_t Id3TagSize(const uint8_t* data, size_t available) {
    if (available < kId3HeaderSize || std::memcmp(data, "ID3", 3) != 0) {
        return 0;
    }
    if ((data[6] | data[7] | data[8] | data[9]) & 0x80) {
        return 0;
    }
    const size_t content = size_t { data[6] } << 21 | size_t { data[7] } << 14 | size_t { data[8] } << 7 | data[9];
    return kId3HeaderSize + content + (data[5] & kId3FooterFlag ? kId3HeaderSize : 0);
}

} // namespace

MemoryInput::MemoryInput(const void* data, size_t size) : data_(static_cast<const uint8_t*>(data)), size_(size) {}

const uint8_t* MemoryInput::Peek(size_t, size_t* available) {
    *available = size_ - position_;
    return data_ + position_;
}

void MemoryInput::Skip(size_t size) {
    position_ += std::min(size, size_ - position_);
}

void MemoryInput::Seek(int64_t position) {
    position_ = static_cast<size_t>(std::clamp<int64_t>(position, 0, size()));
}

void SkipId3Tags(Input* input) {
    size_t available = 0;
    const uint8_t* data = input->Peek(kId3HeaderSize, &available);
    size_t size = Id3TagSize(data, available);
    while (size > 0) {
        input->Skip(size);
        data = input->Peek(kId3HeaderSize, &available);
        size = Id3TagSize(data, available);
    }
}

} // namespace maj_audio
