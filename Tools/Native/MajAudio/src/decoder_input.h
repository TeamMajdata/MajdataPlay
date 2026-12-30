// The encoded bytes that the packet readers consume, from memory or from a download.
#pragma once

#include <cstddef>
#include <cstdint>

namespace maj_audio {

class Input {
public:
    virtual ~Input() = default;
    // Returns the next bytes without consuming them, and how many there are: at least the wanted number, or all that are left
    // before the end. May block. The pointer stays valid until the next call.
    virtual const uint8_t* Peek(size_t wanted, size_t* available) = 0;
    virtual void Skip(size_t size) = 0;
    virtual bool CanSeek() const = 0;
    virtual void Seek(int64_t position) = 0;
    virtual int64_t position() const = 0;
    // The size of the whole file, zero when it is unknown.
    virtual int64_t size() const = 0;
};

class MemoryInput : public Input {
public:
    MemoryInput(const void* data, size_t size);
    const uint8_t* Peek(size_t wanted, size_t* available) override;
    void Skip(size_t size) override;
    bool CanSeek() const override { return true; }
    void Seek(int64_t position) override;
    int64_t position() const override { return static_cast<int64_t>(position_); }
    int64_t size() const override { return static_cast<int64_t>(size_); }

private:
    const uint8_t* data_;
    size_t size_;
    size_t position_ = 0;
};

// Skips the ID3v2 tags at the current position, whatever the size of the pictures in them.
void SkipId3Tags(Input* input);

} // namespace maj_audio
