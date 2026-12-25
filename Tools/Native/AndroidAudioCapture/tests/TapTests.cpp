// Exercise the same callback pointers and exported operations used in the player.
#include "../src/BassCapture.cpp"
#include <cassert>
#include <cstdio>
#include <thread>

namespace {
constexpr uint32_t channel = 0x80000001u;
constexpr uint32_t probe = 0x80000002u;
constexpr uint32_t dsp = 0x80000003u;
constexpr int frequency = 48000;
constexpr int frameBytes = 8;
constexpr int frames = 384;
constexpr int bytes = frames * frameBytes;
DspProc callback = nullptr;
StreamProc writeSilence = nullptr;
void* context = nullptr;
bool rejectProbe = false;
bool rejectAttach = false;
bool rejectRemoval = false;
bool invalidPosition = false;
bool invalidConversion = false;
uint64_t bufferedBytes = 4 * bytes;
int frees = 0;
}

extern "C" uint32_t BASS_StreamCreate(uint32_t rate, uint32_t channels, uint32_t flags,
                                       StreamProc proc, void* user) {
    assert(rate == frequency && channels == 2 && (flags == sampleFloat || flags == 0) && !user);
    writeSilence = proc;
    return rejectProbe ? 0 : probe;
}

extern "C" int32_t BASS_StreamFree(uint32_t stream) {
    assert(stream == probe && !callback);
    ++frees;
    return 1;
}

extern "C" int32_t BASS_ChannelPlay(uint32_t stream, int32_t restart) {
    assert(stream == probe && !restart);
    return 1;
}

extern "C" int32_t BASS_ChannelSetAttribute(uint32_t stream, uint32_t attribute, float value) {
    assert(stream == probe && attribute == 13 && value == 0);
    return 1;
}

extern "C" uint64_t BASS_ChannelGetPosition(uint32_t stream, uint32_t position) {
    assert(stream == probe);
    if (invalidPosition)
        return UINT64_MAX;
    return position == decodePosition ? bufferedBytes : 0;
}

extern "C" double BASS_ChannelBytes2Seconds(uint32_t stream, uint64_t count) {
    assert(stream == probe);
    return invalidConversion ? -1 : double(count) / (frequency * frameBytes);
}

extern "C" uint32_t BASS_ChannelSetDSP(uint32_t stream, DspProc proc, void* user, int32_t priority) {
    assert(stream == channel && priority == INT32_MIN + 1 && !callback);
    if (rejectAttach)
        return 0;
    callback = proc;
    context = user;
    return dsp;
}

extern "C" int32_t BASS_ChannelRemoveDSP(uint32_t stream, uint32_t id) {
    assert(stream == channel && id == dsp && callback);
    if (rejectRemoval)
        return 0;
    callback(id, stream, nullptr, 0, context);
    callback = nullptr;
    context = nullptr;
    return 1;
}

// Replay the device's 24 ms callback gap and the following two catch-up
// blocks. Playback was continuous even as the probe latency increased.
static void checkClock() {
    Tap tap(channel, frequency, frameBytes, bytes * 8);
    std::array<float, 2 * frames> pcm{};
    tap.dsp = dsp;
    const double due = 3.308649;
    const double deadline = due + .016;
    assert(tap.queue.push(pcm.data(), bytes, 3.327164, 0));
    assert(MajBassConfirmTime(&tap, deadline) < 0);
    assert(tap.queue.push(pcm.data(), bytes, 3.327270, 0));
    assert(MajBassConfirmTime(&tap, deadline) <= deadline);
    assert(tap.queue.push(pcm.data(), bytes, 3.327328, .008));
    assert(MajBassConfirmTime(&tap, deadline) <= deadline);
    tap.queue.reset();

    // True output loss survives the same check, even with uneven blocks.
    assert(tap.queue.push(pcm.data(), bytes / 2, due + .202, 0));
    assert(tap.queue.push(pcm.data(), bytes, due + .204, .004));
    assert(tap.queue.push(pcm.data(), bytes, due + .213, .012));
    assert(MajBassConfirmTime(&tap, deadline) < 0);
    assert(tap.queue.push(pcm.data(), bytes, due + .222, .024));
    const double confirmed = MajBassConfirmTime(&tap, deadline);
    assert(confirmed > due + .199999 && confirmed < due + .200001);
    assert(tap.queue.front() && tap.queue.front()->bytes == bytes / 2);
    tap.queue.reset();

    // A stopped tap must not leave its last block waiting for a successor.
    assert(tap.queue.push(pcm.data(), bytes, due + .2, 0));
    tap.dsp = 0;
    assert(MajBassConfirmTime(&tap, deadline) == due + .2);
    tap.dsp = dsp;
    tap.removed.store(true);
    assert(MajBassConfirmTime(&tap, deadline) == due + .2);
}

int main() {
    checkClock();
    assert(!MajBassOpen(0, frequency, frameBytes, frames));
    assert(!MajBassOpen(channel, 0, frameBytes, frames));
    assert(!MajBassOpen(channel, frequency, frameBytes, INT32_MAX));
    rejectProbe = true;
    assert(!MajBassOpen(channel, frequency, frameBytes, frames));
    rejectProbe = false;
    auto tap = MajBassOpen(channel, frequency, frameBytes, frames * 2);
    assert(tap);
    std::array<float, 2 * frames> pcm{};
    pcm.fill(.75f);
    assert(writeSilence(probe, pcm.data(), bytes, nullptr) == bytes);
    for (float sample : pcm)
        assert(sample == 0);
    rejectAttach = true;
    assert(!MajBassStart(tap));
    rejectAttach = false;
    assert(MajBassStart(tap) && !MajBassStart(tap));
    pcm.fill(.25f);
    callback(dsp, channel, pcm.data(), bytes, context);
    pcm.fill(.5f);
    invalidPosition = true;
    callback(dsp, channel, pcm.data(), bytes, context);
    callback(dsp, channel, pcm.data(), bytes, context);
    assert(MajBassDropped(tap) == frames);
    int size;
    double time, latency;
    const auto* ptr = static_cast<const float*>(MajBassFront(tap, &size, &time, &latency));
    assert(ptr && *ptr == .25f && size == bytes && time >= 0 && latency > .023 && latency < .025);
    assert(MajBassStop(tap) && MajBassStop(tap));
    assert(*ptr == .25f);
    MajBassPop(tap);
    ptr = static_cast<const float*>(MajBassFront(tap, &size, &time, &latency));
    assert(ptr && *ptr == .5f && latency < 0);
    MajBassPop(tap);
    assert(!MajBassFront(tap, &size, &time, &latency));
    assert(MajBassStart(tap) && MajBassDropped(tap) == 0);
    // A late callback can find less than one block left in the probe.
    // Zero queued latency must supersede the preceding nonzero reading.
    invalidPosition = false;
    for (uint64_t count : {0, bytes / 2, bytes, 2 * bytes}) {
        bufferedBytes = count;
        callback(dsp, channel, pcm.data(), bytes, context);
        assert(MajBassFront(tap, &size, &time, &latency));
        assert(latency == (count <= bytes ? 0.0 : double(frames) / frequency));
        MajBassPop(tap);
    }
    invalidConversion = true;
    callback(dsp, channel, pcm.data(), bytes, context);
    assert(MajBassFront(tap, &size, &time, &latency) && latency == -1);
    MajBassPop(tap);
    invalidConversion = false;
    rejectRemoval = true;
    assert(!MajBassClose(tap) && !frees);
    callback(dsp, channel, pcm.data(), bytes, context);
    rejectRemoval = false;
    assert(MajBassClose(tap) && frees == 1);

    // A device format change may release the channel before the recorder stops.
    tap = MajBassOpen(channel, frequency, frameBytes, frames);
    assert(tap && MajBassStart(tap));
    callback(dsp, channel, nullptr, 0, context);
    callback = nullptr;
    context = nullptr;
    assert(!MajBassFront(tap, &size, &time, &latency) && size < 0);
    assert(MajBassStop(tap) && MajBassClose(tap) && frees == 2);
    std::puts("PASS: DSP/probe lifecycle, block latency, final drain, queue loss, restart and failed removal");
}
