// A thread whose creation can fail without exceptions.
#pragma once

#include <pthread.h>

namespace maj_audio {

class WorkerThread {
public:
    WorkerThread() = default;
    ~WorkerThread() { Join(); }
    WorkerThread(const WorkerThread&) = delete;
    WorkerThread& operator=(const WorkerThread&) = delete;

    // The name has at most 15 characters. Returns false when the system cannot create the thread.
    bool Start(const char* name, void (*body)(void*), void* context);
    void Join();
    bool started() const { return started_; }

private:
    static void* Run(void* self);

    pthread_t thread_ {};
    const char* name_ = nullptr;
    void (*body_)(void*) = nullptr;
    void* context_ = nullptr;
    bool started_ = false;
};

// Asks the system to run the calling thread in time although other threads keep the processor busy. For threads that have a
// deadline and use little of the processor. Without effect where the system has no such setting.
void RequestTimelyScheduling();

} // namespace maj_audio
