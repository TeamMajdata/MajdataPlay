// The log queue that the caller drains with MajAudio_ReadLog.
#pragma once

#include "maj_audio.h"

namespace maj_audio {

// Takes a lock and formats text, so never call it on the audio thread. The queue keeps the latest messages.
void Log(MajAudioLogLevel level, const char* format, ...) __attribute__((format(printf, 2, 3)));

} // namespace maj_audio
