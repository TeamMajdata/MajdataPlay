#pragma once
#include <vulkan/vulkan.h>

namespace majvk {
// Functions from the Vulkan loader immediately below the game's explicit layer.
struct Dispatch {
    VkInstance instance;
    PFN_vkGetInstanceProcAddr instanceProc;
    PFN_vkGetDeviceProcAddr deviceProc;
    PFN_vkCreateDevice createDevice;
};

VkResult CreatePlayerDevice(const Dispatch& chain, VkPhysicalDevice physical, const VkDeviceCreateInfo* info,
                            const VkAllocationCallbacks* allocator, VkDevice* device);
PFN_vkVoidFunction PlayerDeviceProc(VkDevice device, const char* name);
} // namespace majvk
