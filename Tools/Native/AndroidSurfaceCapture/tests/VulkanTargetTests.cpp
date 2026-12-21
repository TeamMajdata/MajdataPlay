#include "../src/VulkanTarget.hpp"
#include <cassert>
#include <string>

using namespace maj;

namespace {
std::vector<VkResult> images, fences;
unsigned resets = 0;
std::atomic<bool> stopped{false};
bool stall = false;

VkResult next(std::vector<VkResult>& results) {
    assert(!results.empty());
    auto result = results.front();
    results.erase(results.begin());
    return result;
}
} // namespace

// Exercise the production acquire loop with scripted WSI and fence results.
VkResult vkAcquireNextImageKHR(VkDevice, VkSwapchainKHR, uint64_t timeout, VkSemaphore, VkFence, uint32_t*) {
    assert(timeout > 0 && timeout <= 1'000'000);
    return stall ? VK_TIMEOUT : next(images);
}
VkResult vkWaitForFences(VkDevice, uint32_t, const VkFence*, VkBool32, uint64_t timeout) {
    assert(timeout > 0 && timeout <= 10'000'000);
    return next(fences);
}
VkResult vkResetFences(VkDevice, uint32_t, const VkFence*) {
    ++resets;
    return VK_SUCCESS;
}
void vkDestroyFence(VkDevice, VkFence, const VkAllocationCallbacks*) {
}
void vkDestroySemaphore(VkDevice, VkSemaphore, const VkAllocationCallbacks*) {
}
void vkDestroySwapchainKHR(VkDevice, VkSwapchainKHR, const VkAllocationCallbacks*) {
}
void vkDestroySurfaceKHR(VkInstance, VkSurfaceKHR, const VkAllocationCallbacks*) {
}

int main() {
    VkSurfaceCapabilitiesKHR caps{};
    assert(requestedImages(caps) == 2);
    assert(!allowPrefetch(9, caps.minImageCount));
    caps.maxImageCount = 1;
    assert(requestedImages(caps) == 1);
    caps.minImageCount = caps.maxImageCount = 3;
    assert(requestedImages(caps) == 3 && !allowPrefetch(3, caps.minImageCount));
    caps.maxImageCount = 0;
    assert(requestedImages(caps) == 4 && allowPrefetch(4, caps.minImageCount));

    {
        VulkanTarget target;
        // Two frames succeed, then a transient dequeue failure. Once acquired,
        // the image must be retained across a late fence and reset only once.
        images = {VK_SUCCESS, VK_SUCCESS, VK_TIMEOUT, VK_NOT_READY, VK_SUBOPTIMAL_KHR};
        fences = {VK_SUCCESS, VK_SUCCESS, VK_TIMEOUT, VK_SUCCESS};
        for (unsigned i = 1; i <= 3; ++i) {
            assert(target.acquire(stopped) == VK_SUCCESS);
            assert(resets == i);
        }
        assert(images.empty() && fences.empty());
        images = {VK_ERROR_OUT_OF_DATE_KHR};
        assert(target.acquire(stopped) == VK_ERROR_OUT_OF_DATE_KHR);
        images = {VK_SUCCESS};
        fences = {VK_ERROR_DEVICE_LOST};
        assert(target.acquire(stopped) == VK_ERROR_DEVICE_LOST);
        assert(resets == 3);
    }
    char message[512]{};
    int warning = -1;
    auto length = messages.read(message, sizeof(message), &warning);
    assert(!warning && std::string(message, length) == "Acquire retries image=2 fence=1");

    VulkanTarget target;
    stopped.store(true);
    assert(target.acquire(stopped) == VK_TIMEOUT); // No Vulkan call during shutdown.
    stopped.store(false);
    stall = true;
    auto start = std::chrono::steady_clock::now();
    assert(target.acquire(stopped) == VK_TIMEOUT);
    assert(std::chrono::steady_clock::now() - start >= std::chrono::milliseconds(500));
    assert(resets == 3);
}
