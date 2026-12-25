// Godot uses the standard Vulkan loader. Only the first presentation device
// enters the same pacing implementation as the Unity player.
#define VK_NO_PROTOTYPES
#include "PacingHost.h"
#include <vk_layer.h>
#include <algorithm>
#include <cstring>
#include <mutex>
#include <unordered_map>
#include <vector>

namespace {
struct Instance {
    VkInstance handle;
    PFN_vkGetInstanceProcAddr next;
    PFN_GetPhysicalDeviceProcAddr physical;
    PFN_vkDestroyInstance destroy;
};

struct Device {
    PFN_vkGetDeviceProcAddr next;
    PFN_vkDestroyDevice destroy;
    bool player;
};

// The loader gives all physical devices of one instance the same dispatch key.
// Do not assume that unrelated instances or additional compute devices share it.
template<class T> void* InstanceKey(T handle) {
    void* key = nullptr;
    if (handle) std::memcpy(&key, handle, sizeof(key));
    return key;
}

std::mutex mapping;
std::unordered_map<void*, Instance> instances;
std::unordered_map<VkDevice, Device> devices;
std::mutex deviceLifetime;
VkDevice player = VK_NULL_HANDLE;

template<class T> Instance FindInstance(T handle) {
    std::lock_guard<std::mutex> lock(mapping);
    const auto found = instances.find(InstanceKey(handle));
    return found == instances.end() ? Instance{} : found->second;
}

template<class T> T* LayerLink(const void* chain, VkStructureType type) {
    for (auto* node = static_cast<const VkBaseInStructure*>(chain); node; node = node->pNext) {
        if (node->sType != type) continue;
        const auto* info = reinterpret_cast<const T*>(node);
        if (info->function == VK_LAYER_LINK_INFO) return const_cast<T*>(info);
    }
    return nullptr;
}

VKAPI_ATTR VkResult VKAPI_CALL CreateInstance(const VkInstanceCreateInfo* info, const VkAllocationCallbacks* allocator,
                                              VkInstance* instance) {
    auto* link = LayerLink<VkLayerInstanceCreateInfo>(info->pNext, VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO);
    if (!link || !link->u.pLayerInfo) return VK_ERROR_INITIALIZATION_FAILED;
    auto* head = link->u.pLayerInfo;
    const auto next = head->pfnNextGetInstanceProcAddr;
    const auto physical = head->pfnNextGetPhysicalDeviceProcAddr;
    if (!next) return VK_ERROR_INITIALIZATION_FAILED;
    const auto create = reinterpret_cast<PFN_vkCreateInstance>(next(nullptr, "vkCreateInstance"));
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    link->u.pLayerInfo = head->pNext;
    const auto result = create(info, allocator, instance);
    if (result == VK_SUCCESS) {
        const auto destroy = reinterpret_cast<PFN_vkDestroyInstance>(next(*instance, "vkDestroyInstance"));
        std::lock_guard<std::mutex> lock(mapping);
        instances[InstanceKey(*instance)] = {*instance, next, physical, destroy};
    }
    return result;
}

VKAPI_ATTR void VKAPI_CALL DestroyInstance(VkInstance instance, const VkAllocationCallbacks* allocator) {
    const auto entry = FindInstance(instance);
    {
        std::lock_guard<std::mutex> lock(mapping);
        instances.erase(InstanceKey(instance));
    }
    if (entry.destroy) entry.destroy(instance, allocator);
}

bool Enabled(const VkDeviceCreateInfo& info, const char* name) {
    for (uint32_t i = 0; i < info.enabledExtensionCount; ++i) {
        if (std::strcmp(info.ppEnabledExtensionNames[i], name) == 0) return true;
    }
    return false;
}

// Unlike Unity the stock Godot device does not request present IDs or waits.
// Leave any explicit feature choice made by the engine or another layer intact.
struct PresentOptions {
    VkPhysicalDevicePresentIdFeaturesKHR ids{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_ID_FEATURES_KHR};
    VkPhysicalDevicePresentWaitFeaturesKHR waits{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PRESENT_WAIT_FEATURES_KHR};
    std::vector<const char*> extensions;
    VkDeviceCreateInfo augmented{};

    bool Prepare(const Instance& instance, VkPhysicalDevice physical, const VkDeviceCreateInfo& info) {
        for (auto* node = static_cast<const VkBaseInStructure*>(info.pNext); node; node = node->pNext) {
            if (node->sType == ids.sType || node->sType == waits.sType) return false;
        }
        auto list = reinterpret_cast<PFN_vkEnumerateDeviceExtensionProperties>(
            instance.next(instance.handle, "vkEnumerateDeviceExtensionProperties"));
        auto query = reinterpret_cast<PFN_vkGetPhysicalDeviceFeatures2>(
            instance.next(instance.handle, "vkGetPhysicalDeviceFeatures2"));
        if (!query) query = reinterpret_cast<PFN_vkGetPhysicalDeviceFeatures2>(
            instance.next(instance.handle, "vkGetPhysicalDeviceFeatures2KHR"));
        uint32_t count = 0;
        if (!list || !query || list(physical, nullptr, &count, nullptr) != VK_SUCCESS || !count) return false;
        std::vector<VkExtensionProperties> available(count);
        if (list(physical, nullptr, &count, available.data()) != VK_SUCCESS) return false;
        auto supports = [&](const char* name) {
            return std::any_of(available.begin(), available.end(), [&](const auto& value) {
                return std::strcmp(name, value.extensionName) == 0;
            });
        };
        if (!supports(VK_KHR_PRESENT_ID_EXTENSION_NAME)) return false;
        const bool hasWait = supports(VK_KHR_PRESENT_WAIT_EXTENSION_NAME);
        if (hasWait) ids.pNext = &waits;
        VkPhysicalDeviceFeatures2 features{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2, &ids, {}};
        query(physical, &features);
        if (!ids.presentId) return false;
        extensions.assign(info.ppEnabledExtensionNames, info.ppEnabledExtensionNames + info.enabledExtensionCount);
        if (!Enabled(info, VK_KHR_PRESENT_ID_EXTENSION_NAME)) extensions.push_back(VK_KHR_PRESENT_ID_EXTENSION_NAME);
        ids.pNext = const_cast<void*>(info.pNext);
        if (hasWait && waits.presentWait) {
            if (!Enabled(info, VK_KHR_PRESENT_WAIT_EXTENSION_NAME)) extensions.push_back(VK_KHR_PRESENT_WAIT_EXTENSION_NAME);
            waits.pNext = ids.pNext;
            ids.pNext = &waits;
        }
        augmented = info;
        augmented.pNext = &ids;
        augmented.enabledExtensionCount = static_cast<uint32_t>(extensions.size());
        augmented.ppEnabledExtensionNames = extensions.data();
        return true;
    }
};

// Every device creation attempt must start with the same remaining loader
// links, including the source pacer's retry without the vendor extensions.
struct DeviceCall {
    VkLayerDeviceCreateInfo* info;
    VkLayerDeviceLink* next;
    PFN_vkCreateDevice create;
};
thread_local const DeviceCall* currentCall = nullptr;

VKAPI_ATTR VkResult VKAPI_CALL ForwardDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo* info,
                                             const VkAllocationCallbacks* allocator, VkDevice* device) {
    currentCall->info->u.pLayerInfo = currentCall->next;
    return currentCall->create(physical, info, allocator, device);
}

VKAPI_ATTR VkResult VKAPI_CALL CreateDevice(VkPhysicalDevice physical, const VkDeviceCreateInfo* info,
                                            const VkAllocationCallbacks* allocator, VkDevice* device) {
    auto* link = LayerLink<VkLayerDeviceCreateInfo>(info->pNext, VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO);
    auto instance = FindInstance(physical);
    if (!instance.next || !link || !link->u.pLayerInfo) return VK_ERROR_INITIALIZATION_FAILED;
    const auto* head = link->u.pLayerInfo;
    const auto next = head->pfnNextGetDeviceProcAddr;
    const auto gipa = head->pfnNextGetInstanceProcAddr;
    if (!next || !gipa) return VK_ERROR_INITIALIZATION_FAILED;
    const auto create = reinterpret_cast<PFN_vkCreateDevice>(gipa(instance.handle, "vkCreateDevice"));
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    std::lock_guard<std::mutex> owner(deviceLifetime);
    const bool usePacer = !player && Enabled(*info, VK_KHR_SWAPCHAIN_EXTENSION_NAME);
    VkResult result;
    if (usePacer) {
        PresentOptions present;
        const bool requested = present.Prepare(instance, physical, *info);
        const DeviceCall call{link, head->pNext, create};
        const majvk::Dispatch chain{instance.handle, instance.next, next, ForwardDevice};
        currentCall = &call;
        result = majvk::CreatePlayerDevice(chain, physical, requested ? &present.augmented : info, allocator, device);
        if (requested && result != VK_SUCCESS && result != VK_ERROR_DEVICE_LOST) {
            result = majvk::CreatePlayerDevice(chain, physical, info, allocator, device);
        }
        currentCall = nullptr;
    } else {
        link->u.pLayerInfo = head->pNext;
        result = create(physical, info, allocator, device);
    }
    if (result == VK_SUCCESS) {
        if (usePacer) player = *device;
        const auto destroy = reinterpret_cast<PFN_vkDestroyDevice>(usePacer
            ? majvk::PlayerDeviceProc(*device, "vkDestroyDevice") : next(*device, "vkDestroyDevice"));
        std::lock_guard<std::mutex> lock(mapping);
        devices[*device] = {next, destroy, usePacer};
    }
    return result;
}

VKAPI_ATTR void VKAPI_CALL DestroyDevice(VkDevice device, const VkAllocationCallbacks* allocator) {
    std::lock_guard<std::mutex> owner(deviceLifetime);
    Device entry{};
    {
        std::lock_guard<std::mutex> lock(mapping);
        auto found = devices.find(device);
        if (found == devices.end()) return;
        entry = found->second;
        devices.erase(found);
    }
    if (entry.destroy) entry.destroy(device, allocator);
    if (player == device) player = VK_NULL_HANDLE;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL DeviceProc(VkDevice device, const char* name) {
    if (!std::strcmp(name, "vkGetDeviceProcAddr")) return reinterpret_cast<PFN_vkVoidFunction>(DeviceProc);
    if (!std::strcmp(name, "vkDestroyDevice")) return reinterpret_cast<PFN_vkVoidFunction>(DestroyDevice);
    Device entry{};
    {
        std::lock_guard<std::mutex> lock(mapping);
        const auto found = devices.find(device);
        if (found == devices.end()) return nullptr;
        entry = found->second;
    }
    return entry.player ? majvk::PlayerDeviceProc(device, name) : entry.next(device, name);
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL InstanceProc(VkInstance instance, const char* name) {
    if (!std::strcmp(name, "vkGetInstanceProcAddr")) return reinterpret_cast<PFN_vkVoidFunction>(InstanceProc);
    if (!std::strcmp(name, "vkCreateInstance")) return reinterpret_cast<PFN_vkVoidFunction>(CreateInstance);
    if (!instance) return nullptr;
    if (!std::strcmp(name, "vkDestroyInstance")) return reinterpret_cast<PFN_vkVoidFunction>(DestroyInstance);
    if (!std::strcmp(name, "vkGetDeviceProcAddr")) return reinterpret_cast<PFN_vkVoidFunction>(DeviceProc);
    if (!std::strcmp(name, "vkCreateDevice")) return reinterpret_cast<PFN_vkVoidFunction>(CreateDevice);
    const auto entry = FindInstance(instance);
    return entry.next ? entry.next(instance, name) : nullptr;
}

VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL PhysicalProc(VkInstance instance, const char* name) {
    const auto entry = FindInstance(instance);
    return entry.physical ? entry.physical(instance, name) : nullptr;
}
} // namespace

#if defined(_WIN32)
#define MAJVK_LAYER_EXPORT __declspec(dllexport)
#else
#define MAJVK_LAYER_EXPORT __attribute__((visibility("default")))
#endif
extern "C" MAJVK_LAYER_EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(
        VkNegotiateLayerInterface* api) {
    if (!api || api->sType != LAYER_NEGOTIATE_INTERFACE_STRUCT || api->loaderLayerInterfaceVersion < 2)
        return VK_ERROR_INITIALIZATION_FAILED;
    api->loaderLayerInterfaceVersion = 2;
    api->pfnGetInstanceProcAddr = InstanceProc;
    api->pfnGetDeviceProcAddr = DeviceProc;
    api->pfnGetPhysicalDeviceProcAddr = PhysicalProc;
    return VK_SUCCESS;
}
