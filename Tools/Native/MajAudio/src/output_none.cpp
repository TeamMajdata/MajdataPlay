// The device output of platforms without an implementation, such as the hosts of the tests.
#include "output.h"

#if !defined(__OHOS__)

namespace maj_audio {

std::unique_ptr<Output> CreateDeviceOutput(const MajAudioEngineConfig&) {
    return nullptr;
}

} // namespace maj_audio

#endif
