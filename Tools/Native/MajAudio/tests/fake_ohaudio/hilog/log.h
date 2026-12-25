// The part of the OpenHarmony log interface that output_ohaudio.cpp uses.
#pragma once

extern "C" {
typedef enum { LOG_APP = 0 } LogType;
typedef enum { LOG_DEBUG = 3, LOG_INFO = 4, LOG_WARN = 5, LOG_ERROR = 6 } LogLevel;
int OH_LOG_Print(LogType, LogLevel, unsigned int domain, const char* tag, const char* format, ...);
}
