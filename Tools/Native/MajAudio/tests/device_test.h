// Checks for the tests of the output and the tempo stretcher.
#pragma once

#include <cstdio>
#include <cstdlib>
#include <vector>

#include <sys/wait.h>
#include <unistd.h>

inline int failure_count = 0;

struct Scenario {
    const char* name;
    void (*run)();
};

// Runs the scenarios at the same time, each in a process of its own, because the simulated device is global and runs in real
// time. Returns the exit code of the test.
template <size_t Count>
int RunScenarios(const Scenario (&scenarios)[Count], void (*print_log)()) {
    std::vector<pid_t> children;
    for (const Scenario& scenario : scenarios) {
        const pid_t child = fork();
        if (child == 0) {
            scenario.run();
            if (failure_count > 0) {
                std::printf("scenario \"%s\" failed; its log:\n", scenario.name);
                print_log();
            }
            std::exit(failure_count == 0 ? 0 : 1);
        }
        children.push_back(child);
    }
    int failed = 0;
    for (size_t index = 0; index < Count; ++index) {
        int status = 0;
        waitpid(children[index], &status, 0);
        if (status != 0) {
            ++failed;
            std::printf("scenario \"%s\" ended with status %d\n", scenarios[index].name, status);
        }
    }
    return failed == 0 ? 0 : 1;
}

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
