#pragma once
#define VK_USE_PLATFORM_ANDROID_KHR
#include <vulkan/vulkan.h>
#include <chrono>
#include <thread>
#include <vector>
#include "CaptureDiagnostics.hpp"
#define CHECK_VK(call)                                                                                            \
    do {                                                                                                          \
        VkResult code_ = (call);                                                                                  \
        if (code_ != VK_SUCCESS) {                                                                                \
            LOG("%s: VkResult=%d", #call, (int)code_);                                                            \
            return false;                                                                                         \
        }                                                                                                         \
    } while (0)

namespace maj {
// Some encoder surfaces report min=max=0. The returned image count then
// tells us nothing about how many buffers the producer may hold at once.
inline uint32_t requestedImages(const VkSurfaceCapabilitiesKHR& caps) {
    auto count = caps.minImageCount ? caps.minImageCount + 1 : 2u;
    return caps.maxImageCount ? std::min(count, caps.maxImageCount) : count;
}

inline bool allowPrefetch(uint32_t count, uint32_t minimum) {
    // WSI allows another acquire while at most count - minimum images are held.
    return minimum != 0 && count > minimum;
}

// An acquisition worker may prepare the next WSI image while the GPU is
// processing the current one. Only promote signalled images to active slots.
// Each present semaphore belongs to one swapchain image until re-acquired.
class VulkanTarget {
    VkInstance instance = VK_NULL_HANDLE;
    VkDevice device = VK_NULL_HANDLE;
    VkSurfaceKHR surface = VK_NULL_HANDLE;
    VkSwapchainKHR swap = VK_NULL_HANDLE;
    VkFence ready = VK_NULL_HANDLE;
    std::vector<VkImage> images;
    std::vector<VkSemaphore> signal;
    bool acquired = false;
    std::mutex swapAccess;
    uint32_t nextSlot = 0;
    uint32_t slot = 0;
    bool prefetch = false;
    unsigned imageRetries = 0, fenceRetries = 0;

  public:
    VkFormat format = VK_FORMAT_UNDEFINED;
    VkExtent2D extent{};
    VulkanTarget() = default;
    VulkanTarget(const VulkanTarget&) = delete;
    VulkanTarget& operator=(const VulkanTarget&) = delete;
    bool create(VkInstance vk, VkPhysicalDevice gpu, VkDevice logical, uint32_t family, ANativeWindow* window,
                uint32_t width, uint32_t height) {
        instance = vk;
        device = logical;
        VkAndroidSurfaceCreateInfoKHR ci{VK_STRUCTURE_TYPE_ANDROID_SURFACE_CREATE_INFO_KHR};
        ci.window = window;
        CHECK_VK(vkCreateAndroidSurfaceKHR(instance, &ci, nullptr, &surface));
        VkBool32 supported = 0;
        CHECK_VK(vkGetPhysicalDeviceSurfaceSupportKHR(gpu, family, surface, &supported));
        if (!supported) {
            LOG("No present support");
            return false;
        }
        VkSurfaceCapabilitiesKHR caps{};
        CHECK_VK(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu, surface, &caps));
        LOG("Surface caps extent=%ux%u min=%u max=%u usage=0x%x transform=%u", caps.currentExtent.width,
            caps.currentExtent.height, caps.minImageCount, caps.maxImageCount, caps.supportedUsageFlags,
            caps.currentTransform);
        uint32_t count = 0;
        CHECK_VK(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu, surface, &count, nullptr));
        std::vector<VkSurfaceFormatKHR> formats(count);
        CHECK_VK(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu, surface, &count, formats.data()));
        for (auto& entry : formats) {
            if (entry.format == VK_FORMAT_R8G8B8A8_UNORM &&
                entry.colorSpace == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR) {
                format = entry.format;
                break;
            }
        }
        VkFormatProperties props{};
        vkGetPhysicalDeviceFormatProperties(gpu, VK_FORMAT_R8G8B8A8_UNORM, &props);
        constexpr VkFormatFeatureFlags blit = VK_FORMAT_FEATURE_BLIT_SRC_BIT | VK_FORMAT_FEATURE_BLIT_DST_BIT;
        constexpr VkImageUsageFlags usage = VK_IMAGE_USAGE_TRANSFER_DST_BIT | VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT;
        if (format == VK_FORMAT_UNDEFINED || (caps.supportedUsageFlags & usage) != usage ||
            (props.optimalTilingFeatures & blit) != blit ||
            !(caps.supportedTransforms & VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR) ||
            width < caps.minImageExtent.width || width > caps.maxImageExtent.width ||
            height < caps.minImageExtent.height || height > caps.maxImageExtent.height ||
            (caps.currentExtent.width != UINT32_MAX &&
             (caps.currentExtent.width != width || caps.currentExtent.height != height))) {
            LOG("Unsupported UNORM transfer size, transform or image capabilities");
            return false;
        }
        extent = {width, height};
        VkSwapchainCreateInfoKHR create{VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR};
        create.surface = surface;
        create.minImageCount = requestedImages(caps);
        create.imageFormat = format;
        create.imageColorSpace = VK_COLOR_SPACE_SRGB_NONLINEAR_KHR;
        create.imageExtent = extent;
        create.imageArrayLayers = 1;
        create.imageUsage = usage;
        create.imageSharingMode = VK_SHARING_MODE_EXCLUSIVE;
        create.preTransform = VK_SURFACE_TRANSFORM_IDENTITY_BIT_KHR;
        create.compositeAlpha = (caps.supportedCompositeAlpha & VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR)
                                    ? VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR
                                    : VK_COMPOSITE_ALPHA_INHERIT_BIT_KHR;
        if (!(caps.supportedCompositeAlpha & create.compositeAlpha))
            return false;
        create.presentMode = VK_PRESENT_MODE_FIFO_KHR;
        create.clipped = VK_TRUE;
        CHECK_VK(vkCreateSwapchainKHR(device, &create, nullptr, &swap));
        CHECK_VK(vkGetSwapchainImagesKHR(device, swap, &count, nullptr));
        images.resize(count);
        signal.resize(count);
        CHECK_VK(vkGetSwapchainImagesKHR(device, swap, &count, images.data()));
        VkSemaphoreCreateInfo semi{VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        for (auto& s : signal) {
            CHECK_VK(vkCreateSemaphore(device, &semi, nullptr, &s));
        }
        VkFenceCreateInfo fence{VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
        CHECK_VK(vkCreateFence(device, &fence, nullptr, &ready));
        prefetch = allowPrefetch(count, caps.minImageCount);
        LOG("Swapchain RGBA8 %ux%u images=%u prefetch=%d", width, height, count, prefetch);
        return true;
    }
    VkResult acquire(const std::atomic<bool>& stopped) {
        using namespace std::chrono;
        const auto deadline = steady_clock::now() + milliseconds(500);
        auto backoff = milliseconds(1);
        while (!stopped.load() && steady_clock::now() < deadline) {
            VkResult result;
            if (!acquired) {
                // Present also needs swapAccess to return the current buffer.
                // Keep the speculative dequeue short and back off outside the lock.
                std::lock_guard<std::mutex> guard(swapAccess);
                result = vkAcquireNextImageKHR(device, swap, 1'000'000, VK_NULL_HANDLE, ready, &nextSlot);
                if (result == VK_SUCCESS || result == VK_SUBOPTIMAL_KHR) {
                    acquired = true;
                    continue;
                }
            } else {
                // A successful dequeue owns this image even if its fence is late.
                result = vkWaitForFences(device, 1, &ready, VK_TRUE, 10'000'000);
                if (result == VK_SUCCESS) {
                    acquired = false;
                    return vkResetFences(device, 1, &ready);
                }
            }
            if (result != VK_TIMEOUT && result != VK_NOT_READY)
                return result;
            if (acquired)
                ++fenceRetries;
            else
                ++imageRetries;
            // Some drivers report timeout immediately. Avoid hammering the
            // buffer queue on a sustained stall while keeping shutdown responsive.
            std::this_thread::sleep_until(std::min(deadline, steady_clock::now() + backoff));
            backoff = std::min(backoff * 2, milliseconds(8));
        }
        return VK_TIMEOUT;
    }
    void activate() { slot = nextSlot; }
    bool canPrefetch() const { return prefetch; }
    VkImage target() const { return images[slot]; }
    void transition(VkCommandBuffer buffer, bool begin) const {
        VkImageMemoryBarrier b{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER};
        b.srcQueueFamilyIndex = b.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
        b.image = target();
        b.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
        b.oldLayout = begin ? VK_IMAGE_LAYOUT_UNDEFINED : VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
        b.newLayout = begin ? VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL : VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
        b.srcAccessMask = begin ? 0 : VK_ACCESS_TRANSFER_WRITE_BIT;
        b.dstAccessMask = begin ? VK_ACCESS_TRANSFER_WRITE_BIT : 0;
        vkCmdPipelineBarrier(buffer, begin ? VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT : VK_PIPELINE_STAGE_TRANSFER_BIT,
                             begin ? VK_PIPELINE_STAGE_TRANSFER_BIT : VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, 0, 0,
                             nullptr, 0, nullptr, 1, &b);
    }
    // Unity has submitted the transfer on this queue via AccessQueue(flush=true).
    // Signal completion in submission order, without waiting for the GPU here.
    bool submit(VkQueue queue, CaptureFailure& failure) {
        VkSubmitInfo submit{VK_STRUCTURE_TYPE_SUBMIT_INFO};
        submit.signalSemaphoreCount = 1;
        submit.pSignalSemaphores = &signal[slot];
        auto queued = vkQueueSubmit(queue, 1, &submit, VK_NULL_HANDLE);
        if (queued != VK_SUCCESS)
            return failure.fail(SurfaceError::QueueSubmit, "vkQueueSubmit", queued);
        VkPresentInfoKHR present{VK_STRUCTURE_TYPE_PRESENT_INFO_KHR};
        present.waitSemaphoreCount = 1;
        present.pWaitSemaphores = &signal[slot];
        present.swapchainCount = 1;
        present.pSwapchains = &swap;
        present.pImageIndices = &slot;
        std::lock_guard<std::mutex> guard(swapAccess);
        auto result = vkQueuePresentKHR(queue, &present);
        if (result != VK_SUCCESS && result != VK_SUBOPTIMAL_KHR)
            return failure.fail(SurfaceError::Present, "vkQueuePresentKHR", result);
        return true;
    }
    ~VulkanTarget() {
        if (imageRetries || fenceRetries)
            LOG("Acquire retries image=%u fence=%u", imageRetries, fenceRetries);
        // A timed-out acquire may still own a pending WSI signal.
        if (ready && acquired)
            vkWaitForFences(device, 1, &ready, VK_TRUE, UINT64_MAX);
        if (ready)
            vkDestroyFence(device, ready, nullptr);
        for (auto s : signal)
            if (s)
                vkDestroySemaphore(device, s, nullptr);
        if (swap)
            vkDestroySwapchainKHR(device, swap, nullptr);
        if (surface)
            vkDestroySurfaceKHR(instance, surface, nullptr);
    }
};
} // namespace maj
