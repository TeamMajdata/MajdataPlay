#include <ctime>

#include "output.h"

namespace maj_audio {

int64_t MonotonicNow() {
    timespec now {};
    clock_gettime(CLOCK_MONOTONIC, &now);
    return static_cast<int64_t>(now.tv_sec) * 1000000000 + now.tv_nsec;
}

} // namespace maj_audio
