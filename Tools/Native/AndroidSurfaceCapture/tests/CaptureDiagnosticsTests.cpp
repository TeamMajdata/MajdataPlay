#include "../src/CaptureDiagnostics.hpp"
#include <cassert>
#include <thread>
#include <string>

using namespace maj;

int main() {
    CaptureFailure failure;
    char output[512]{};
    int warning = -1;
    assert(failure.code() == 0);
    assert(!failure.fail(SurfaceError::Present, "vkQueuePresentKHR", -7));
    assert(!failure.fail(SurfaceError::Drain, "drain"));
    assert(failure.code() == -27);
    assert(!messages.read(nullptr, 512, &warning));
    assert(!messages.read(output, -1, &warning));
    auto size = messages.read(output, sizeof(output), &warning);
    assert(size > 0 && warning == 1);
    assert(std::string(output, size).find("code=-27 stage=vkQueuePresentKHR detail=-7") != std::string::npos);
    assert(messages.read(output, sizeof(output), &warning) == 0);

    CaptureFailure concurrent;
    std::thread gpu([&] { concurrent.fail(SurfaceError::Acquire, "acquire"); });
    std::thread encoder([&] { concurrent.fail(SurfaceError::Receive, "receive"); });
    gpu.join();
    encoder.join();
    assert(concurrent.code() == -21 || concurrent.code() == -30);
    assert(messages.read(output, sizeof(output), &warning) > 0);
    assert(!messages.read(output, sizeof(output), &warning));
    for (int i = 0; i < 80; ++i)
        LOG("entry %d", i);
    for (int i = 48; i < 80; ++i) {
        auto length = messages.read(output, sizeof(output), &warning);
        assert(warning == 0 && std::string(output, length) == "entry " + std::to_string(i));
    }
    LOG("%s", std::string(1024, 'x').c_str());
    assert(messages.read(output, sizeof(output), &warning) == 511);
    LOG("test");
    output[2] = '!';
    assert(messages.read(output, 2, &warning) == 2 && output[2] == '!');
    assert(!messages.read(output, sizeof(output), &warning));
}
