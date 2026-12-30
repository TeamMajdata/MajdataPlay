#include "engine_thread.h"

#if defined(__OHOS__)
#include <dlfcn.h>
#include <qos/qos.h>

#include "log.h"
#endif

namespace maj_audio {
namespace {

// Decoders put large tables on the stack, and the default stack of musl is small.
constexpr size_t kStackBytes = 1024 * 1024;

} // namespace

bool WorkerThread::Start(const char* name, void (*body)(void*), void* context) {
    name_ = name;
    body_ = body;
    context_ = context;
    pthread_attr_t attributes;
    if (pthread_attr_init(&attributes) != 0) {
        return false;
    }
    pthread_attr_setstacksize(&attributes, kStackBytes);
    started_ = pthread_create(&thread_, &attributes, &WorkerThread::Run, this) == 0;
    pthread_attr_destroy(&attributes);
    return started_;
}

void WorkerThread::Join() {
    if (started_) {
        pthread_join(thread_, nullptr);
        started_ = false;
    }
}

void* WorkerThread::Run(void* self) {
    auto* const thread = static_cast<WorkerThread*>(self);
#if defined(__APPLE__)
    pthread_setname_np(thread->name_);
#else
    pthread_setname_np(pthread_self(), thread->name_);
#endif
    thread->body_(thread->context_);
    return nullptr;
}

#if defined(__OHOS__)

void RequestTimelyScheduling() {
    using SetThreadQoS = decltype(&OH_QoS_SetThreadQoS);
    static const auto set_thread_qos = [] {
        void* const library = dlopen("libqos.so", RTLD_NOW);
        return library ? reinterpret_cast<SetThreadQoS>(dlsym(library, "OH_QoS_SetThreadQoS")) : nullptr;
    }();
    // The level for work with a time limit. The one above it is for interaction and drawing, which must not wait for this thread:
    // a stream has as long as its buffer lasts, not only until the next audio callback or picture.
    if (set_thread_qos && set_thread_qos(QOS_DEADLINE_REQUEST) != 0) {
        Log(MAJ_AUDIO_LOG_WARNING, "The system refused to schedule a stream thread with priority");
    }
}

#else

void RequestTimelyScheduling() {}

#endif

} // namespace maj_audio
