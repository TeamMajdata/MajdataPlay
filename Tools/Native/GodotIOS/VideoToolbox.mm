// Builds the original MajFFmpeg VideoToolbox bridge without Unity's plugin host.
// Its Metal camera path needs Unity's render events and stays unavailable:
// Godot recordings submit CPU frames through ffu_vt_send_nv12.
#include "MajVideoToolbox.mm"

extern "C" void UnityRegisterPlugin(void (*)(IUnityInterfaces*), void (*)()) {}
