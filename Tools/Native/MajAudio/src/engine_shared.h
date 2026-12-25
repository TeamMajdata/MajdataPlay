// Ownership of objects that the audio thread uses but must not free.
#pragma once

#include <atomic>
#include <cstdint>

namespace maj_audio {

// Counts its references: the caller's handle, every queued command, and the mixer while it uses the object. Whoever drops the
// last one puts the object on the garbage stack, from where a thread that may block frees it.
class Shared {
public:
    Shared() = default;
    virtual ~Shared() = default;
    Shared(const Shared&) = delete;
    Shared& operator=(const Shared&) = delete;

    void AddReference() { references_.fetch_add(1, std::memory_order_relaxed); }
    // Returns whether that was the last reference.
    bool DropReference() { return references_.fetch_sub(1, std::memory_order_acq_rel) == 1; }

    // Marks an object whose handle was destroyed. The mixer drops it in the next callback.
    void Close() { closed_.store(true, std::memory_order_release); }
    bool closed() const { return closed_.load(std::memory_order_acquire); }

    // Tells the object's own thread to end, without waiting for it.
    virtual void RequestStop() {}
    // Waits until the object's own thread has ended.
    virtual void WaitForStop() {}

private:
    friend class GarbageStack;

    std::atomic<int32_t> references_ { 1 };
    std::atomic<bool> closed_ { false };
    Shared* next_garbage_ = nullptr;
};

// Lets any thread, including the audio thread, hand over objects without blocking.
class GarbageStack {
public:
    void Push(Shared* object) {
        object->next_garbage_ = head_.load(std::memory_order_relaxed);
        while (!head_.compare_exchange_weak(object->next_garbage_, object, std::memory_order_release, std::memory_order_relaxed)) {
        }
    }

    // Frees everything on the stack, after the callback has seen it, and returns the number of objects.
    template <typename Callback>
    int FreeAll(Callback&& before_free) {
        int count = 0;
        Shared* object = head_.exchange(nullptr, std::memory_order_acquire);
        while (object) {
            Shared* const next = object->next_garbage_;
            before_free(object);
            delete object;
            object = next;
            ++count;
        }
        return count;
    }

private:
    std::atomic<Shared*> head_ { nullptr };
};

// A list for the audio thread, which cannot allocate nodes. Items have the members next and previous.
template <typename Item>
class IntrusiveList {
public:
    Item* first() const { return first_; }

    void Append(Item* item) {
        item->previous = last_;
        item->next = nullptr;
        (last_ ? last_->next : first_) = item;
        last_ = item;
    }

    void Remove(Item* item) {
        (item->previous ? item->previous->next : first_) = item->next;
        (item->next ? item->next->previous : last_) = item->previous;
        item->next = nullptr;
        item->previous = nullptr;
    }

private:
    Item* first_ = nullptr;
    Item* last_ = nullptr;
};

} // namespace maj_audio
