#include "VulkanTarget.hpp"
#include "SurfaceEncoder.hpp"
#include "IUnityGraphics.h"
#include "IUnityGraphicsVulkan.h"
#include <memory>
#include <iterator>
#include <pthread.h>

namespace {
using namespace maj;
IUnityGraphics* graphics = nullptr;
IUnityGraphicsVulkanV2* unity = nullptr;
int eventBase = 0;
std::mutex lifecycle;
UnityVulkanInstance activeDevice{};

// Commands carry a session generation and a slot number, never a native
// pointer into a session. Delayed events cannot address a subsequent song.
constexpr uint32_t slotBits = 4;
constexpr uint32_t slotMask = (1u << slotBits) - 1u;
constexpr int64_t probeTimestamp = -1;
struct Frame {
    std::atomic<bool> pending{false};
    void* texture = nullptr;
    int64_t pts = 0;
};

struct Session {
    CaptureFailure failure;
    Encoder encoder{failure};
    std::unique_ptr<VulkanTarget> output;
    uint32_t generation = 0;
    std::atomic<bool> probed{false};
    std::atomic<bool> released{false};
    // Guarded by lifecycle. After a lost teardown event, retire graphics
    // resources at the next queue callback or device shutdown.
    bool abandoned = false;
    UnityVulkanInstance instance{};
    std::atomic<bool> gpuDone{false};
    std::atomic<bool> hasImage{false};
    std::atomic<bool> acquiring{false};
    std::atomic<bool> presenting{false};
    unsigned imageBusy = 0, queueBusy = 0, packetsBusy = 0;
    std::thread acquireWorker;
    std::mutex mutex;
    std::condition_variable cv;
    std::condition_variable imageReady;
    unsigned lateImages = 0;
    double lateWaitMs = 0;
    double worstWaitMs = 0;
    Frame requests[12];
    int width = 0, height = 0;
    unsigned submitted = 0;
    std::atomic<unsigned> lost{0};
    double presentMs = 0, acquireMs = 0, recordMs = 0;
    double maxPresent = 0;

    ~Session() {
        if (acquireWorker.joinable())
            stopAcquire();
    }
    bool good() const { return !gpuDone.load() && !encoder.failed(); }
    void requestImage() {
        {
            std::lock_guard<std::mutex> lock(mutex);
            acquiring.store(true);
        }
        cv.notify_one();
    }
    void acquireLoop() {
        pthread_setname_np(pthread_self(), "MajAcquire");
        for (;;) {
            std::unique_lock<std::mutex> lock(mutex);
            cv.wait(lock, [&] { return acquiring.load() || gpuDone.load(); });
            if (gpuDone.load())
                return;
            acquiring.store(false);
            lock.unlock();
            auto then = nanoseconds();
            VkResult r = output->acquire(gpuDone);
            if (gpuDone.load())
                return;
            if (r != VK_SUCCESS) {
                failure.fail(SurfaceError::Acquire, "swapchain acquire", r);
                imageReady.notify_one();
                return;
            }
            acquireMs += (nanoseconds() - then) * 1e-6;
            {
                std::lock_guard<std::mutex> readyLock(mutex);
                hasImage.store(true);
            }
            imageReady.notify_one();
        }
    }

    // Called only when a prefetch is late. Let the worker publish a signalled
    // image for at most a small fraction of one 60 Hz frame. Never spin, wait
    // for a packet, or make the main thread wait for the encoder.
    bool takeImage() {
        if (hasImage.exchange(false))
            return true;
        ++lateImages;
        auto start = nanoseconds();
        std::unique_lock<std::mutex> lock(mutex);
        imageReady.wait_for(lock, std::chrono::microseconds(1800),
                            [&] { return hasImage.load() || !good(); });
        auto delay = (nanoseconds() - start) * 1e-6;
        lateWaitMs += delay;
        worstWaitMs = std::max(delay, worstWaitMs);
        return hasImage.exchange(false);
    }

    void stopAcquire() {
        {
            std::lock_guard<std::mutex> lock(mutex);
            gpuDone.store(true);
        }
        cv.notify_one();
        if (acquireWorker.joinable())
            acquireWorker.join();
    }
    bool prepare() {
        instance = activeDevice;
        if (!instance.device)
            return failure.fail(SurfaceError::DeviceUnavailable, "Unity Vulkan device");
        output.reset(new VulkanTarget());
        if (!output->create(instance.instance, instance.physicalDevice, instance.device, instance.queueFamilyIndex,
                            encoder.surface(), width, height))
            return failure.fail(SurfaceError::Swapchain, "swapchain creation");
        auto result = output->acquire(gpuDone);
        if (result != VK_SUCCESS)
            return failure.fail(SurfaceError::Acquire, "first swapchain acquire", result);
        hasImage.store(true);
        acquireWorker = std::thread([this] { acquireLoop(); });
        return true;
    }
    bool validImage(const UnityVulkanImage& source) const {
        return source.image && (source.usage & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) &&
               source.samples == VK_SAMPLE_COUNT_1_BIT && source.format == VK_FORMAT_R8G8B8A8_UNORM &&
               source.extent.width == static_cast<uint32_t>(width) &&
               source.extent.height == static_cast<uint32_t>(height);
    }
    bool probe(void* texture) {
        UnityVulkanImage source{};
        if (!unity->AccessTexture(texture, UnityVulkanWholeImage, VK_IMAGE_LAYOUT_UNDEFINED, 0, 0,
                                  kUnityVulkanResourceAccess_ObserveOnly, &source) ||
            !validImage(source)) {
            LOG("Cannot read source %ux%u format=%u usage=%x samples=%u", source.extent.width,
                source.extent.height, source.format, source.usage, source.samples);
            return false;
        }
        LOG("Source %ux%u format=%u usage=%x samples=%u", source.extent.width, source.extent.height, source.format,
            source.usage, source.samples);
        return true;
    }
    enum class Transfer { Pending, Skipped, Error };
    Transfer record(Frame* frame) {
        if (!output || gpuDone.load())
            return Transfer::Error;
        if (presenting.load()) {
            ++queueBusy;
            ++lost;
            return Transfer::Skipped;
        }
        if (!encoder.available()) {
            ++packetsBusy;
            ++lost;
            return Transfer::Skipped;
        }
        if (!takeImage()) {
            ++imageBusy;
            ++lost;
            return Transfer::Skipped;
        }
        presenting.store(true);
        output->activate();
        if (output->canPrefetch())
            requestImage();
        auto then = nanoseconds();
        unity->EnsureOutsideRenderPass();
        UnityVulkanImage source{};
        if (!unity->AccessTexture(frame->texture, UnityVulkanWholeImage, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                                  VK_PIPELINE_STAGE_TRANSFER_BIT, VK_ACCESS_TRANSFER_READ_BIT,
                                  kUnityVulkanResourceAccess_PipelineBarrier, &source)) {
            failure.fail(SurfaceError::TextureAccess, "AccessTexture transfer");
            return Transfer::Error;
        }
        UnityVulkanRecordingState state{};
        if (!unity->CommandRecordingState(&state, kUnityVulkanGraphicsQueueAccess_DontCare) ||
            !state.commandBuffer) {
            failure.fail(SurfaceError::CommandBuffer, "CommandRecordingState");
            return Transfer::Error;
        }
        if (!validImage(source)) {
            failure.fail(SurfaceError::SourceChanged, "camera color changed");
            return Transfer::Error;
        }
        // AccessTexture inserts the barrier. Use its requested layout even when
        // the Unity image descriptor does not report a tracked layout.
        constexpr VkImageLayout transfer = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
        auto cmd = state.commandBuffer;
        output->transition(cmd, true);
        // The resolved MRP texture uses Unity's render-target orientation.
        // Reverse Y in the same transfer instead of a full-screen shader pass.
        VkImageBlit region{};
        region.srcSubresource = region.dstSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
        region.srcOffsets[1] = {width, height, 1};
        region.dstOffsets[0] = {0, height, 0};
        region.dstOffsets[1] = {width, 0, 1};
        vkCmdBlitImage(cmd, source.image, transfer, output->target(), VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1,
                       &region, VK_FILTER_NEAREST);
        output->transition(cmd, false);
        recordMs += (nanoseconds() - then) * 1e-6;
        return Transfer::Pending;
    }
    void present(Frame* frame) {
        auto then = nanoseconds();
        if (output->submit(instance.graphicsQueue, failure)) {
            ++submitted;
            encoder.notify(frame->pts);
            if (!output->canPrefetch())
                requestImage();
        }
        double dt = (nanoseconds() - then) * 1e-6;
        presentMs += dt;
        maxPresent = std::max(maxPresent, dt);
        presenting.store(false);
        frame->pending.store(false);
    }
    void releaseGraphics(bool unused = false) {
        if (gpuDone.load())
            return;
        stopAcquire();
        if (output) {
            if (!unused) {
                auto result = vkQueueWaitIdle(instance.graphicsQueue);
                if (result != VK_SUCCESS)
                    failure.fail(SurfaceError::QueueRelease, "vkQueueWaitIdle", result);
            }
            output.reset();
        }
        auto frames = std::max(submitted, 1u);
        LOG("Late image waits=%u totalMs=%.4f maxMs=%.4f", lateImages, lateWaitMs, worstWaitMs);
        LOG("Busy reasons image=%u queue=%u packets=%u events=%u", imageBusy, queueBusy, packetsBusy,
            lost.load() - imageBusy - queueBusy - packetsBusy);
        LOG("submitted=%u busy=%u avgAcquireMs=%.3f avgRecordMs=%.3f avgPresentMs=%.3f maxPresentMs=%.3f",
            submitted, lost.load(), acquireMs / frames, recordMs / frames, presentMs / frames, maxPresent);
        released.store(true);
    }
};

// Open and close run on workers. Render events and device notifications are
// ordered by Unity. The graphics queue is accessed only from AccessQueue.
std::shared_ptr<Session> current;
uint32_t nextGeneration = 0;

std::shared_ptr<Session> find(uint32_t generation) {
    auto owner = std::atomic_load(&current);
    if (!owner || owner->generation != generation)
        return {};
    return owner;
}

Frame* resolve(Session& owner, uintptr_t token) {
    const auto index = token & slotMask;
    if (index >= std::size(owner.requests))
        return nullptr;
    auto& request = owner.requests[index];
    return request.pending.load() ? &request : nullptr;
}

static void UNITY_INTERFACE_API submit(int, void* data) {
    const auto token = reinterpret_cast<uintptr_t>(data);
    auto owner = find(token >> slotBits);
    if (!owner || owner->gpuDone.load())
        return;
    if (auto* request = resolve(*owner, token))
        owner->present(request);
}

// Caller owns the lifecycle lock and has exclusive access to the queue.
void release(const std::shared_ptr<Session>& owner) {
    owner->releaseGraphics();
    if (owner->abandoned)
        std::atomic_store(&current, std::shared_ptr<Session>{});
}

static void UNITY_INTERFACE_API teardown(int, void* data) {
    std::lock_guard<std::mutex> guard(lifecycle);
    if (auto owner = find(reinterpret_cast<uintptr_t>(data)))
        release(owner);
}

static void UNITY_INTERFACE_API record(int event, void* data) {
    const auto token = reinterpret_cast<uintptr_t>(data);
    if (event == eventBase + 1) {
        if (unity)
            unity->AccessQueue(teardown, event, data, true);
        return;
    }
    auto owner = find(token >> slotBits);
    if (!owner || !owner->good())
        return;
    auto* request = resolve(*owner, token);
    if (!request)
        return;
    if (request->pts == probeTimestamp) {
        if (owner->probe(request->texture))
            owner->probed.store(true);
        else
            owner->failure.fail(SurfaceError::SourceProbe, "probe camera texture");
        request->pending.store(false);
        return;
    }
    const auto result = owner->record(request);
    if (result == Session::Transfer::Pending) {
        unity->AccessQueue(submit, event, data, true);
    } else {
        if (result == Session::Transfer::Error)
            owner->failure.fail(SurfaceError::DeviceUnavailable, "transfer without target");
        request->pending.store(false);
    }
}
static void UNITY_INTERFACE_API initialize(UnityGfxDeviceEventType event) {
    if (!unity || !graphics)
        return;
    std::lock_guard<std::mutex> guard(lifecycle);
    if (event == kUnityGfxDeviceEventShutdown || event == kUnityGfxDeviceEventBeforeReset) {
        auto owner = std::atomic_load(&current);
        if (owner && !owner->gpuDone.load()) {
            owner->failure.fail(SurfaceError::DeviceReset, "Unity graphics reset");
            release(owner);
        }
        activeDevice = {};
    }
    if ((event == kUnityGfxDeviceEventInitialize || event == kUnityGfxDeviceEventAfterReset) &&
        graphics->GetRenderer() == kUnityGfxRendererVulkan) {
        activeDevice = unity->Instance();
        UnityVulkanPluginEventConfig config{};
        config.renderPassPrecondition = kUnityVulkanRenderPass_EnsureOutside;
        config.graphicsQueueAccess = kUnityVulkanGraphicsQueueAccess_DontCare;
        config.flags = kUnityVulkanEventConfigFlag_EnsurePreviousFrameSubmission;
        unity->ConfigureEvent(eventBase, &config);
        unity->ConfigureEvent(eventBase + 1, &config);
    }
}
} // namespace

#define EXPORT extern "C" UNITY_INTERFACE_EXPORT
EXPORT void UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* interfaces) {
    graphics = interfaces->Get<IUnityGraphics>();
    unity = interfaces->Get<IUnityGraphicsVulkanV2>();
    if (!graphics || !unity)
        return;
    eventBase = graphics->ReserveEventIDRange(2);
    graphics->RegisterDeviceEventCallback(initialize);
    initialize(kUnityGfxDeviceEventInitialize);
}
EXPORT void UNITY_INTERFACE_API UnityPluginUnload() {
    if (graphics && unity)
        graphics->UnregisterDeviceEventCallback(initialize);
    std::lock_guard<std::mutex> guard(lifecycle);
    if (auto owner = std::atomic_exchange(&current, std::shared_ptr<Session>{})) {
        owner->releaseGraphics();
        owner->encoder.finish();
    }
    activeDevice = {};
    unity = nullptr;
    graphics = nullptr;
}

// C ABI: all enum/flag arguments are signed 32-bit integers. Use intptr-sized
// handles only for opaque data, never C long for timestamps or file offsets.
EXPORT int MajSurfaceOpen(void* output, WritePacket write, Seek seek, const char* component, int hevc, int width,
                          int height, int rate, int bitrate, int cbr) {
    std::lock_guard<std::mutex> guard(lifecycle);
    if (!unity || !graphics || !activeDevice.device)
        return static_cast<int>(SurfaceError::DeviceUnavailable);
    if (std::atomic_load(&current))
        return static_cast<int>(SurfaceError::SessionBusy);
    if (!component || !*component || width < 2 || height < 2 || width % 2 || height % 2 || rate <= 0 ||
        rate > 240 || bitrate <= 0)
        return static_cast<int>(SurfaceError::Configuration);
    try {
        auto owner = std::make_shared<Session>();
        owner->width = width;
        owner->height = height;
        if (!owner->encoder.open(output, write, seek, component, hevc, width, height, rate, bitrate, cbr))
            return owner->failure.code();
        if (!owner->prepare())
            return owner->failure.code();
        // Keep all tokens positive even on a 32-bit player.
        if (++nextGeneration > (INT32_MAX >> slotBits))
            nextGeneration = 1;
        owner->generation = nextGeneration;
        std::atomic_store(&current, owner);
        return owner->generation;
    } catch (const std::exception& e) {
        messages.write(true, "Surface setup failed: %s", e.what());
        return static_cast<int>(SurfaceError::SetupException);
    }
}
EXPORT UnityRenderingEventAndData MajSurfaceCallback(int* id) {
    *id = eventBase;
    return record;
}
EXPORT void* MajSurfacePrepare(int generation, void* texture, int64_t pts) {
    auto owner = find(generation);
    if (!owner || !texture || !owner->good())
        return nullptr;
    for (size_t i = 0; i < std::size(owner->requests); ++i) {
        auto& frame = owner->requests[i];
        if (!frame.pending.load()) {
            frame.texture = texture;
            frame.pts = pts;
            frame.pending.store(true);
            return reinterpret_cast<void*>((owner->generation << slotBits) | i);
        }
    }
    ++owner->lost;
    return nullptr;
}
// The caller supplies a byte buffer. Its lifetime ends at return. A message
// is a counted UTF-8 string (no terminator) with an int32 severity flag.
EXPORT int MajSurfaceReadLog(char* destination, int capacity, int* warning) {
    return messages.read(destination, capacity, warning);
}
// Count only packets accepted by the intermediate muxer, never merely
// scheduled render events or images successfully presented to the surface.
EXPORT int MajSurfaceWritten(int generation) {
    auto owner = find(generation);
    if (!owner)
        return static_cast<int>(SurfaceError::NoSession);
    if (auto code = owner->failure.code())
        return code;
    return owner->encoder.outputCount();
}
EXPORT int MajSurfaceState(int generation) {
    auto owner = find(generation);
    if (!owner)
        return static_cast<int>(SurfaceError::NoSession);
    if (owner->released.load())
        return 2;
    if (auto code = owner->failure.code())
        return code;
    if (owner->gpuDone.load())
        return static_cast<int>(SurfaceError::DeviceReset);
    return owner->probed.load() ? 1 : 0;
}
EXPORT int MajSurfaceClose(int generation, int unused) {
    std::lock_guard<std::mutex> guard(lifecycle);
    auto owner = find(generation);
    if (!owner)
        return static_cast<int>(SurfaceError::NoSession);
    // Probes only observe texture metadata and never use a WSI image in a
    // command buffer. Failed opens can therefore retire without a queue flush.
    if (unused)
        owner->releaseGraphics(true);
    if (!owner->released.load()) {
        // No queue access from the close worker. Keep the swapchain alive
        // until Unity delivers teardown, but join the only thread that can
        // call managed AVIO now, before the host releases its GCHandle.
        owner->failure.fail(SurfaceError::ReleaseTimeout, "render release timeout");
        owner->abandoned = true;
        owner->encoder.finish();
        return static_cast<int>(SurfaceError::ReleaseTimeout);
    }
    owner->encoder.finish();
    const auto count = owner->encoder.outputCount();
    std::atomic_store(&current, std::shared_ptr<Session>{});
    if (auto code = owner->failure.code())
        return code;
    return unused || count > 0 ? count : static_cast<int>(SurfaceError::NoOutput);
}
