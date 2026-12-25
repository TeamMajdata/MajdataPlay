// Checks for the tests of the output and the tempo stretcher.
#pragma once

#include <cstdio>

inline int failure_count = 0;

// Reports a failed condition and continues, so one run shows every problem.
#define EXPECT(condition, ...)                                              \
    do {                                                                    \
        if (!(condition)) {                                                 \
            ++failure_count;                                                \
            std::printf("%s:%d: %s: ", __FILE__, __LINE__, #condition);     \
            std::printf(__VA_ARGS__);                                       \
            std::printf("\n");                                              \
        }                                                                   \
    } while (false)
