# FFmpeg 原生库构建

这些脚本从 FFmpeg 源码构建当前项目的 Unity 原生插件，不下载现成 FFmpeg 二进制来冒充本机编译。

当前交付库的软件解码格式完整清单、各平台硬件解码矩阵和播放器限制见 [当前 FFmpeg 解码格式支持](CODEC-SUPPORT.md)。

## 固定版本和 ABI

`ffmpeg.lock.json` 固定官方 `n9.0.1` 的 commit
`bf1b838f2ab88b4f8fd83443325c782ea0e0f7fa`。它与项目
`ThirdParty/FFmpeg.AutoGen/FFmpeg/include` 中的公开头文件逐文件匹配。
每次构建都会核对 commit、比较绑定头文件（仅归一化 CRLF；排除构建生成的 `avconfig.h`、`ffversion.h`），再应用仓库中的 [AMF 码率控制检查补丁](patches/amf-rate-control.patch)、[x265 参数检查补丁](patches/x265-parameter-check.patch) 和 [QSV 码率控制检查补丁](patches/qsv-rate-control.patch)。仅按此顺序接受这些补丁（或其前缀）的完整源码差异，拒绝其他 tracked 修改；重复构建会校验已应用补丁而不再次修改。补丁不改变公开绑定头文件或 ABI。
**不要用 FFmpeg 8.x，也不要只改原生库文件名**。库主版本为 avcodec 63、avdevice 63、avfilter 12、avformat 63、avutil 61、swresample 7、swscale 10。

`dependencies.lock.json` 另外固定 Vulkan-Headers SDK 1.4.328.1（commit `19725e4d48082fe78e26622b15d3080ccd54112b`）及 LLVM-MinGW 20260922 的各主机官方压缩包 SHA256。
同时固定 VideoLAN dav1d 1.5.3 源码和 Meson 1.9.1 wheel 的官方下载地址与 SHA256。正常构建自动下载到忽略缓存，校验解包后的源码，并为每个目标使用 FFmpeg 相同的编译器、SDK、架构和 ABI 构建 PIC 静态 dav1d；不安装全局 Python 包。
Windows x86/x64 与 Linux 录制同时固定官方 `nv-codec-headers` 的 `n12.1.14.1`、commit `7c8e7fc751f803c672b42c37d9199c8a4f98b327`，核对源码 commit 和工作区后使用其 NVENC 头文件，不安装 CUDA Toolkit，也不打包 NVIDIA 驱动。该 SDK 的最低驱动要求为 Windows 531.61、Linux 530.41.03；对应 GPU 仍须支持请求的编码格式。
Windows x86/x64 还使用官方 AMF `v1.5.2`、commit `eadd00804d5f7e5cd8c85d540073198312870776` 的头文件；稀疏下载 header 源码并校验 commit 与内容，仅在忽略缓存中生成 `AMF/` include 目录。AMF 动态库由现有 AMD 显卡驱动提供，脚本不安装或打包驱动。固定 FFmpeg 要求此版本头文件；实际 AMF runtime、GPU 与目标格式须在初始化时验证。
Windows x86/x64 与 Linux x64 的 QSV 录制固定 Intel VPL dispatcher（libvpl）`v2.17.0`、commit `d77f9195cf495b937631607333288fd917ae8939`（MIT）。脚本按 commit 获取源码并拒绝 tracked 修改或额外文件，用 FFmpeg 相同的目标编译器与 CMake 构建 PIC 静态 `libvpl.a`，并改写其 `vpl.pc`：上游文件不含这个 C++ dispatcher 所需的运行库，构建与 x265 一样显式链接静态 C++ 运行库，因此不新增运行时 DLL/so。Linux 将 dispatcher 的模块搜索目录设为 `/usr/lib/x86_64-linux-gnu`，不把构建缓存路径编进库。dispatcher 在运行时加载 Intel 显卡驱动提供的 VPL/Media SDK runtime；脚本不安装或打包驱动。FFmpeg 以 `--enable-libvpl` 构建，并显式禁用全部九个 `*_qsv` 解码器：Intel GPU 的解码继续使用 D3D11VA/VAAPI 及其原生纹理路径。

Linux QSV 编码复用现有 GPU 选择：Intel GPU 先尝试 VAAPI 编码，再尝试 QSV；QSV 从所选 `/dev/dri/renderD*` 的 VAAPI 设备派生，上传 CPU 帧进行编码。目标系统须提供兼容的 Intel VAAPI 驱动、VPL GPU runtime（`libmfx-gen.so.1.2`，旧平台为兼容的 Media SDK runtime）及 render node 访问权限；静态 dispatcher 不包含这些驱动。缺少设备、驱动、格式或所请求码率配置时，现有托管选择逻辑保留失败原因并按配置尝试其他 GPU 或同格式软件编码。构建和产物检查同时要求 VAAPI/libdrm，避免丢失 QSV 的子设备后端。

Windows、Linux、Android 构建会自动获取并校验这些构建依赖，缓存到项目 `.build/toolchains` 或指定构建缓存，不安装系统软件。Vulkan 头文件须包含 Vulkan Video VP9 扩展；旧版 NDK / 系统 Vulkan 头文件不会覆盖此固定版本。
未设置 `LLVM_MINGW` 时，Windows 目标使用固定的 LLVM-MinGW，它包含 D3D12 Video 解码所需的新头文件；显式设置时使用开发者提供的工具链，仍检查全部请求的硬件解码后端是否编译启用。
`--probe` 不下载依赖：全新缓存会报告缺少固定头文件或 Meson，请先执行正常构建。Windows 原生仍需要可工作的 Bash/make；WSL 使用 Linux 主机工具链。
Windows 原生构建可使用解包到构建缓存的便携 MSYS2：`FFMPEG_BASH` 指向其 `usr/bin/bash.exe`，并通过 pacman 安装 `make diffutils perl pkgconf mingw-w64-x86_64-nasm`（libvpx configure 需要 Perl）；PATH 需能找到 `pkg-config.exe`、`nasm.exe` 和 Ninja，`FFMPEG_ENCODER_CMAKE` 可指向 Unity Android SDK 自带的 CMake 3.22。2026-10-31 的 Windows x86/x64 产物即按此方式构建，详见 [BUILD-RESULTS.md](BUILD-RESULTS.md)。

## 一键命令

先安装本节下方列出的主机工具链，然后在仓库根目录执行：

```powershell
# Windows PowerShell：自动构建本机具备工具链的所有目标
.\Tools\FFmpeg\build.ps1
# 严格要求全部目标都有工具链：不可构建的目标会返回非零
.\Tools\FFmpeg\build.ps1 -RequireAll
# 只检查环境，不下载或编译
.\Tools\FFmpeg\build.ps1 -Probe
# 指定目标
.\Tools\FFmpeg\build.ps1 -Targets win-x64,win-x86,win-arm64,android-arm64,android-armv7 -Jobs 12
# WSL 入口；Linux 目标另需下方列出的 pkg-config / VAAPI / DRM 开发依赖
.\Tools\FFmpeg\build.ps1 -UseWsl -WslDistribution Ubuntu-24.04 -BuildRoot /tmp/majdata-ffmpeg-build
```

```bash
# Linux / macOS
bash Tools/FFmpeg/build.sh
bash Tools/FFmpeg/build.sh --targets linux-x64,android-arm64,android-armv7 --jobs 12
bash Tools/FFmpeg/build.sh --targets macos-x64,macos-arm64,ios-arm64,ios-simulator-arm64,ios-simulator-x64
bash Tools/FFmpeg/build.sh --probe --require-all
```

Windows 的已有 WSL Linux 也可运行同一个 `build.sh`。使用 WSL 时使用 Linux 版工具链和 NDK，不能把 Windows NDK 目录交给 Linux 编译器。
`-UseWsl` 不会安装 Linux 依赖，也不会自动启用本次缓存中单独解包的 VAAPI 工具链。若 WSL 系统没有可运行的 `pkg-config` 和 `libva` / `libdrm` 开发模块，Linux 目标会明确 SKIP；Windows/Android 仍按各自工具链继续。隔离依赖的运行方式见下方示例。
脚本默认跳过明确缺少 SDK 的目标，在 `.build/build-summary.json` 列出原因；编译错误始终返回非零。
`--require-all` / `-RequireAll` 让缺少 SDK 也返回非零，可用于 CI 矩阵防止漏包。
任何主机都不可能在没有对应 SDK 的情况下原生构建所有平台；Apple 目标需要 macOS + Xcode。

## 工具链矩阵

所有主机都需要 Python 3.9+、Git、Bash、GNU make、Ninja、pkg-config、C/C++ 编译器。Linux 目标另需 `patchelf`、libva 与 libdrm 开发文件（Ubuntu/Debian 包名为 `libva-dev`、`libdrm-dev`）；脚本预检 `libva` / `libdrm` 模块并显式启用 VAAPI 和 DRM PRIME 导出。隔离工具链可通过 `PKG_CONFIG_PATH` / `PKG_CONFIG_SYSROOT_DIR` 提供依赖，运行时也需要对应的 libva/libdrm 与 GPU 驱动。dav1d 的 pkg-config 查询单独使用目标静态库前缀，不受外部 sysroot 影响；其他库仍使用调用者原有配置。stage 直接写入并读回 `$ORIGIN`，避免 configure/make 多重解析破坏相对库搜索路径。x86/x64 的汇编加速需要 NASM；缺少时脚本明确报告并禁用 FFmpeg 和 dav1d 的 x86 汇编，仍可编译。
固定 x265 4.1 的旧 CMake policy 要求编码依赖使用 CMake 3.x；CMake 4 会明确拒绝。系统采用 CMake 4 时，可将官方便携 CMake 3 放入专用缓存，并用 `FFMPEG_ENCODER_CMAKE` 指定其可执行文件；图形桥接仍使用原来的 CMake。
脚本不会安装系统软件，也不会覆盖既有 ThirdParty 绑定。缓存/源码/中间产物位于忽略的 `.build/`。

| 目标 | Windows | Linux | macOS | 必需工具链 |
| --- | --- | --- | --- | --- |
| win-x86、win-x64 | 支持 | 支持 | 支持 | MinGW-w64 或对应主机版 llvm-mingw |
| win-arm64 | 支持 | 支持 | 支持 | `aarch64-w64-mingw32` 编译器；固定 llvm-mingw 同时含 ARM64 C/C++、windres 与静态运行库 |
| linux-x64 | WSL 或交叉工具链 | 本机构建 | 交叉工具链 | glibc x64 sysroot + GCC/Clang |
| android-armv7、android-arm64 | 支持 | 支持 | 支持 | 对应主机版 Android NDK r27+ |
| macos-x64、macos-arm64 | 不支持 | 不支持 | 支持 | Xcode macOS SDK |
| ios-arm64、ios-simulator-arm64、ios-simulator-x64 | 不支持 | 不支持 | 支持 | Xcode iPhoneOS/Simulator SDK |

可设置以下环境变量：

- `FFMPEG_BASH`：Windows 上 MSYS2 `usr/bin/bash.exe` 的路径。也会检测项目 `.build/toolchains/msys64`、`C:/msys64`、Git Bash。某些 Windows 安全策略下 Git Bash/MSYS2 反复出现 `child_copy / fork` 错误，应使用已有 WSL；脚本不会修改系统安全策略。
- `FFMPEG_BUILD_ROOT`：默认 `Tools/FFmpeg/.build`；WSL 建议使用 Linux 文件系统内的专用临时目录以避免 `/mnt/c` 的编译性能损失。PowerShell 的 `-BuildRoot` 会传入对应 Windows/WSL 进程。
- `FFMPEG_MAKE`：GNU make 命令名，默认 `make`。不要使用 MSVC `nmake`。Windows ARM 汇编构建需要正确处理 POSIX vpath 的 GNU make；不要用原生 `mingw32-make` 的不完整输出替代。
- `FFMPEG_ENCODER_CMAKE`：编码依赖使用的 CMake 3.x 可执行文件，默认从 PATH 查找 `cmake`；实际路径和版本纳入缓存身份及构建证据。
- `FFMPEG_COMPILER_RUNTIME_LICENSE_DIR`：可选的编译器运行库声明目录；非 Debian 的 GNU 工具链主机可提供 `GNU-runtime.copyright`（包含 GCC Runtime Library Exception），Windows 目标另提供 `mingw-runtime.copyright`。默认从实际主机包或 LLVM/NDK 工具链读取声明，缺少时明确拒绝交付。
- `LLVM_MINGW`：便携 llvm-mingw 根目录。也自动发现 `.build/toolchains/llvm-mingw-*`。
- `FFMPEG_D3D12_HEADERS`：可选的最小 D3D12 头文件覆盖目录，包含固定 LLVM-MinGW 20260922 压缩包中的 `include/d3d12.h` 和 `include/d3d12video.h`。脚本逐文件核对 lock 中的 SHA256，再交给已有 MinGW GCC 和桥接使用；设置此项会跳过完整 LLVM 工具链下载。不要放入 C 运行库头文件，GCC 仍使用其原配 CRT 与链接库。
- `ANDROID_NDK_HOME` / `ANDROID_NDK_ROOT`：NDK 根目录；Windows 额外自动查找 Unity Hub 编辑器内置 NDK。
- `ANDROID_API`：默认 23；ARMv7 使用 softfp/NEON，ARM64 使用 AArch64。链接时指定 16 KiB 最大页大小。
- `LINUX_X64_CROSS_PREFIX` 与 `LINUX_X64_SYSROOT`：跨主机构建 Linux glibc x64 时一起设置。
- `MACOS_MIN`：默认 11.0。`IOS_MIN`：默认 15.0（与当前 Xcode libc++ 最低支持版本一致）。

发行版依赖示例（由开发者自行安装）：Ubuntu 的 `build-essential git python3 nasm patchelf mingw-w64 cmake pkg-config libva-dev libdrm-dev`；macOS 的 Xcode command line tools 和 GNU make/NASM；Windows 的 MSYS2 make/NASM 与 MinGW-w64 或 llvm-mingw。
NDK 使用 [Google 官方下载](https://developer.android.com/ndk/downloads)。交叉编译器可用 [llvm-mingw 官方发布](https://github.com/mstorsjo/llvm-mingw/releases)。FFmpeg 的主机约束参考 [官方平台文档](https://ffmpeg.org/platform.html)。

本次 Linux 最终产物使用独立缓存 `/tmp/majdata-ffmpeg-vulkan`。libva/libdrm 开发包、运行时与 pkgconf 从 Ubuntu 仓库下载后只解包到项目缓存，未系统安装。若保留了本次 `.build/toolchains/vaapi-packages/root` 和 `linux-packages`，可在 **WSL 的仓库根目录** 使用以下环境；此配置已实际预检为 `READY linux-x64`：

```bash
(
  ffmpeg_cache="$PWD/Tools/FFmpeg/.build"
  ffmpeg_deps="$ffmpeg_cache/toolchains/vaapi-packages/root"
  export FFMPEG_BUILD_ROOT=/tmp/majdata-ffmpeg-vulkan
  export PATH="$ffmpeg_deps/usr/bin:$ffmpeg_cache/toolchains/linux-packages/usr/bin:$PATH"
  export LD_LIBRARY_PATH="$ffmpeg_deps/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
  export PKG_CONFIG="$ffmpeg_deps/usr/bin/pkg-config"
  export PKG_CONFIG_PATH="$ffmpeg_deps/usr/lib/x86_64-linux-gnu/pkgconfig"
  export PKG_CONFIG_SYSROOT_DIR="$ffmpeg_deps"
  bash Tools/FFmpeg/build.sh --targets linux-x64 --probe --require-all
  # 实际重建：将上行的 --probe 替换为 --jobs 12。
)
```

该示例只适用于已经解包好的本次缓存；全新环境应安装上面的开发依赖，或自行准备等价 sysroot/pkg-config 包装器。这里的 `LD_LIBRARY_PATH` 只供隔离构建工具与依赖运行，交付库使用 `$ORIGIN`，播放器不需要此环境变量。

## 配置与输出

构建所有内置解码器、解复用器、解析器、网络协议、swscale、swresample，以及七个绑定库。
关闭默认编码器和封装器，再显式启用下表的窄录制配置；采集设备、滤镜实现、命令行程序、文档、调试符号和依赖自动探测仍关闭。
所有目标从固定官方源码构建 PIC 静态 x264、x265、libvpx 和 libaom，显式启用 H.264、HEVC、VP9、AV1 软件编码。构建启用 `--enable-gpl --enable-version3`，保持 `--disable-nonfree`，产物按 GPLv3 或后续版本分发；许可证、专利许可和源码 commit 随清单交付。Windows 静态链接编译器运行库，Android 使用静态 libc++，Apple 使用系统 libc++；iOS 将这些编码库并入 `libavcodec.a`。

软件解码仍使用 BSD-2-Clause 许可的 dav1d，所有目标显式启用 `--enable-libdav1d` 并检查 `CONFIG_LIBDAV1D_DECODER`。dav1d 使用 `-Dbitdepths=8,16`，构建后要求 `CONFIG_8BPC`、`CONFIG_16BPC` 同时启用，以支持 8-bit 和 10-bit AV1（10-bit 使用高位深实现）。FFmpeg 内置名为 `av1` 的解码器依赖硬件加速，无法在不支持 AV1 的 GPU 上充当软件回退；`libdav1d` 提供真正的 AV1 软件解码。新增编码依赖不启用其 FFmpeg 外部解码器，保留原有解码矩阵。
桌面和 Android 的 dav1d 静态链接进 avcodec，不增加运行时动态库；iOS stage 使用 Apple libtool 将 dav1d 对象合并进 `libavcodec.a`，保持现有七个 FFmpeg 插件与 Unity 链接配置。各目标同时携带 `dav1d.LICENSE.txt` 和其哈希、源码版本/校验信息；这些上游许可证固定 LF，避免 Windows Git 换行转换破坏清单的字节哈希。
Windows 显式启用 D3D11VA/D3D12VA/DXVA2、Vulkan Video 和 Schannel；Apple 启用 VideoToolbox/AudioToolbox/SecureTransport；Android 启用 JNI/MediaCodec 和 Vulkan Video；Linux 启用 VAAPI/libdrm 和 Vulkan Video。
每个 Windows/Linux/Android 目标在编译前检查 H.264、HEVC、AV1、VP9 Vulkan 硬件后端；Windows 同时检查四种格式的 D3D12VA 后端，任何后端被配置阶段禁用都会失败，不能输出成功状态。实际能力仍取决于 GPU 和驱动，编译启用不代表设备一定支持解码。
这些 Vulkan Video 后端不需要外部 shader compiler，也不链接额外的 Vulkan loader 二进制；运行时动态加载系统 Vulkan loader。APV、DPX、FFV1、ProRes 的 shader 型 Vulkan 加速路径显式禁用，软件解码器保持可用。
Linux/Android 默认没有外部 TLS 后端，支持本地文件和 HTTP；HTTPS 如有需求须将可审计的 TLS 库纳入构建配置和部署依赖。
图形 API 互操作由 `Native/` 的 Unity 原生桥接实现，启用硬件解码选项本身不代表纹理零拷贝已实现或经过设备验证。

| 录制目标 | 显式启用的 encoder | 显式启用的 muxer |
| --- | --- | --- |
| 全部平台 | `libx264`（H.264）、`libx265`（HEVC/H.265）、`libvpx-vp9`（VP9）、`libaom-av1`（AV1）、`mpeg4` 软件编码（CBR/VBR）；MPEG4 构建依赖会额外启用 `h263`；音频提供 `aac`、`libopus`、`libmp3lame` 和 31 种通用 `pcm_*` encoder | `mov`、`mp4`、`matroska`、`webm`、`avi`、`adts`、`latm`、`ogg`、`opus`、`mp3`、`wav` |
| Windows x86/x64 | `h264_nvenc`、`hevc_nvenc`、`av1_nvenc`；`h264_amf`、`hevc_amf`、`av1_amf`；`h264_qsv`、`hevc_qsv`、`av1_qsv`、`vp9_qsv` | 同上 |
| Windows ARM64 | 上述软件视频和音频 encoder；显式禁用 AMF、ffnvcodec/NVENC、NVDEC/CUVID，不启用 libvpl/QSV | 同上 |
| Linux x64 | 上述 NVENC 与 QSV，以及 `h264_vaapi`、`hevc_vaapi`、`vp9_vaapi`、`av1_vaapi` | 同上 |
| macOS / iOS | `h264_videotoolbox` | 同上 |
| Android ARM64 / ARMv7 | `h264_mediacodec`、`hevc_mediacodec`、`vp8_mediacodec`、`vp9_mediacodec`、`mpeg4_mediacodec`、`av1_mediacodec` | 同上 |

Android 同时提供六种 MediaCodec 原生编码入口和上述四种软件编码器。MediaCodec 支持哪些格式取决于设备；入口注册成功不代表设备存在对应硬件编码器。原生调用方应通过 Android `MediaCodecList` 查询硬件组件并显式设置 `codec_name`，避免按 MIME 自动选到系统软件实现。`ndk_codec=1` 使用 NDK，`ndk_codec=0` 使用 JNI（须先用 `av_jni_set_java_vm` 初始化）；CPU 输入支持 YUV420P/NV12，Surface 输入需额外的硬件上下文。

MediaCodec 的 `bitrate_mode=cbr/vbr` 与 `AVCodecContext.bit_rate` 是请求值；固定上游包装器没有检查驱动对模式的最终接受结果，也没有实现 `rc_max_rate` / VBV 上限保证。托管 `FFmpegVideoEncoder` / Camera 录制器在硬件偏好且请求 VBR 时选用 H.264、HEVC、VP9、AV1 的 MediaCodec：要求 Android API 29+，经宿主安装的 `FFmpegMediaCodec.EncoderQuery`（游戏中为读取 `MediaCodecList` 的 `AndroidMediaCodecEncoderQuery`）列出组件，按 `isHardwareAccelerated()`、`isSoftwareOnly()`、非 alias、NV12/YUV420P 输入（优先 NV12）、FFmpeg 实际配置的 16 对齐尺寸与帧率、目标码率范围及请求的 CBR/VBR 模式筛选组件，再以 `codec_name` + `ndk_codec=1` + `bitrate_mode=cbr/vbr` 打开。MediaCodec 只接收目标码率，最大码率不下发也不受保证，`FFmpegVideoEncoder.IsMaximumBitRateEnforced` 为 false，打开日志标注 “not enforced by MediaCodec”。不支持请求码率模式、MPEG4、API 29 以下、未安装查询、无合格组件或打开失败时仍回退至同格式软件编码并公开原因。原生硬件编码的设备回归、复现脚本与限制见 [Android 编码验证](../Tests/Modules/FFmpegValidation/README.md#android-mediacodec-原生硬件编码)。

编码器选择失败可以在同一格式内回退，不能悄悄把请求的 H.264 改为 MPEG-4。容器也必须支持选择的编码，比如 WebM 不接受 MPEG-4/H.264。

### 音频编解码

全部 11 个构建目标使用相同的音频配置：

| 格式 | encoder | 必需 decoder | 常用输出容器 |
| --- | --- | --- | --- |
| AAC | FFmpeg 内置 `aac`（不要求 experimental 模式） | `aac`、`aac_fixed`、`aac_latm` | ADTS / LATM / MP4 / Matroska |
| Opus | `libopus` | 内置 `opus` 与 `libopus` | Ogg / Opus / WebM / Matroska |
| MP3 | `libmp3lame` | `mp3`、`mp3float` | MP3 / Matroska |
| PCM | 31 种 `pcm_*`，完整名称见 `build.py:pcm_encoders()` | 对应内置 `pcm_*` | WAV / MOV / Matroska，按具体采样格式选择 |

PCM 包含 8/16/24/32/64-bit 整数、32/64-bit 浮点、大小端、平面格式，以及 A-law、mu-law、DVD、Blu-ray、D-Cinema 等实现；容器不一定支持每种变体。旧式 Archimedes `pcm_vidc` 入口也存在，但固定 FFmpeg 的编码压扩表在实际往返测试中产生波形失真，只验证注册，不作为通过音质验证的 PCM 实现。

`dependencies.lock.json` 的 `audioCodecs` 固定官方 Opus 1.6.1 与 LAME 3.100 源码压缩包和 SHA256。源码逐文件核对并拒绝额外文件，构建在独立目录进行；两库均使用目标编译器/SDK 构建 PIC 静态库并链接进 avcodec，不增加运行时 DLL/so/dylib。iOS 将两个静态归档一起合入 `libavcodec.a`。Opus 的 DRED/OSCE 扩展关闭；Windows ARM64 因上游 MinGW ARM CPU 检测及 NEON CMake 兼容问题使用 Opus 的通用 C 实现。

交付的 `opus.LICENSE.txt`、`lame.LICENSE.txt` 保留完整声明和来源哈希；清单的 `audioCodecBuilds` 记录来源、目标构建参数及静态归档哈希，`recordingProfile.audioDecoders` 记录必需 decoder。配置检查和产物审计缺少任一音频 encoder、decoder、muxer 或依赖声明都会失败。原生往返测试与本次平台验证结果见 [音频验证记录](AUDIO-RESULTS.md)。这些是原生库能力，当前 `FFmpegVideoPlayer` 不输出音频，Camera 录制组件也不会因此自动采集音轨。

固定依赖为 x264 API 165（stable commit `b35605ace3ddf7c1a5d67a2eb553f034aef41d55`）、x265 4.1、libvpx 1.17.0、libaom 3.13.3；精确 commit、官方仓库与许可证文件见 `dependencies.lock.json`。构建不生成依赖的命令行工具或测试程序，不安装系统软件。源码版本或本地 tracked 内容不匹配时拒绝复用缓存。
当前 ARM 配置中，libvpx/libaom 使用通用 C 后端，x265 关闭 ARM 汇编扩展，x264 保留 ARM 汇编；这保证兼容性，录制分辨率下的实时吞吐仍需在目标设备测量。

H.264 CBR 使用等目标/最大 VBV、filler 和 MP4 兼容的 VBR HRD 信令；x265 使用严格 CBR 参数，并通过上述补丁使未知参数或非法值在打开时返回错误。VP9/AV1 使用原生 CBR 或单遍 VBR；两种模式的最大码率均为原生码率预算，复杂场景可能超出预算，不能视为每帧或瞬时负载硬上限；这两种编码器也不保证平坦画面使用 filler 填满目标码率。

上述硬件条目是构建入口。硬件不存在、驱动过旧、不支持请求格式或码率模式时仍会失败/回退；新 `FFmpegCameraCapturer` 的实际 encoder/type/rate-control 信息以成功打开的会话为准。它不选择 MediaFoundation 和 HEVC VideoToolbox：固定 FFmpeg 源码中的这些包装器未对请求的最大码率/码率模式提供充分的可检查配置结果，不能将请求值冒充已生效值。Android MediaCodec 按设备能力支持 CBR/VBR，且明确报告最大码率不受保证（见上文 Android 段落）。用户自建的同 ABI 库可提供 NVENC/AMF、x264/x265/libvpx/libaom 等组件实际支持的入口，仍须按该构建的许可证与运行时依赖分发。

上游 AMF 包装器会忽略若干驱动属性设置错误。录制补丁检查码率模式、VBV 缓冲、目标/峰值码率、HRD 与 CBR filler 的设置和回读，并在驱动拒绝请求时让编码器打开失败。构建用 `--extra-version=MajdataPlay-AMF-RC-v1-<补丁 SHA256 前12位>` 标记此能力；C# 录制器只接受与当前补丁匹配的 AMF 原生库，旧 AMF 库会被拒绝并按同格式回退。修改补丁时须同步 C# 中的能力标记。

上游 QSV 包装器在 `MFXVideoENCODE_Query` / `Init` 返回正值警告时直接接受 runtime 修正后的参数，`GetVideoParam` 读回的码率控制也只用于日志。QSV 补丁在 Query 前记录请求的码率模式及经 `BRCParamMultiplier` 换算后的目标码率、VBR 峰值码率和 VBV 缓冲，在 Init 与读回参数之后逐项比较；任何一项被 runtime 改动都会让编码器打开失败。构建用 `MajdataPlay-QSV-RC-v1-<补丁 SHA256 前12位>` 标记此能力，C# 录制器只在原生库带有当前标记时选用 QSV。QSV 没有独立的码率模式选项：目标码率等于最大码率时包装器选择 CBR，因此托管层拒绝峰值等于目标的 VBR 请求，而不是悄悄改为 CBR。

`sourcePatches` 在两份构建清单中记录完整 SHA256，交付目录附带原始补丁，方便按固定源码重建。

构建时逐个检查录制 encoder/muxer 的配置符号，缺少任一项就失败。`build-provenance.json` 和交付 `build-manifest.json` 的 `recordingProfile` 保存显式列表；Windows/Linux 产物附带 `nv-codec-headers.LICENSE.txt`，Windows 另外携带 `AMF.LICENSE.txt`；启用 QSV 的 Windows x86/x64 与 Linux x64 产物另附带 `libvpl.LICENSE.txt`，清单的 `qsvDispatcherBuild` 记录静态 dispatcher 的源码与归档 SHA256。2026-10-05 已按此配置重建并更新全部八个正式 Unity 平台/架构插件，以及两个独立 iOS 模拟器包；具体构建与实测边界见 [BUILD-RESULTS.md](BUILD-RESULTS.md) 和 [APPLE-RESULTS.md](APPLE-RESULTS.md)。历史播放专用库使用 `--disable-encoders --disable-muxers`，仍需重建才能录制；更新原生库后须重启已加载旧库的 Editor/Player。

输出位置：

| 目标 | Unity 插件目录 |
| --- | --- |
| Windows x86/x64 | `Assets/Plugins/MajdataPlay/FFmpeg/Native/Windows/x86`、`x86_64` |
| Linux x64 | `Assets/Plugins/MajdataPlay/FFmpeg/Native/Linux/x86_64` |
| Android ARMv7/ARM64 | `Assets/Plugins/MajdataPlay/FFmpeg/Native/Android/armeabi-v7a`、`arm64-v8a` |
| macOS x64/ARM64 | `Assets/Plugins/MajdataPlay/FFmpeg/Native/macOS/x86_64`、`arm64` |
| iOS device | `Assets/Plugins/MajdataPlay/FFmpeg/Native/iOS` |
| iOS simulator | `.build/artifacts/ios-simulator-*`（不与 device 同时导入） |

每个库有确定性 `.meta`，已有 `.meta` 的 GUID 会保留，关闭 Any Platform，选择具体平台/CPU；只有对应桌面架构可在 Editor 使用。
macOS x64 库只供 Intel Editor 使用，不进入 macOS Player，macOS Player 只构建 Apple silicon（ARM64）。`.meta` 必须是 `serializedVersion: 3`：Unity 会忽略 version 2 里的 `OSXUniversal` 条目（enabled 和 CPU 都不读），两种架构的同名 dylib 会被复制到同一 `Contents/PlugIns` 路径而判定冲突。
每个目标同时输出 `build-manifest.json`（commit、命令、主机、UTC 时间、文件 SHA256）、`configure.txt`、FFmpeg GPL 许可及各依赖许可证。
完整日志和供原生桥接使用的头文件/import libs 在 `.build/<target>/` 与 `.build/install/<target>/`。
不要对构建目录执行不经确认的通配符清理；增量重建会保留现有缓存。

## Windows ARM64 与并行构建

`win-arm64` 输出到 `Assets/Plugins/MajdataPlay/FFmpeg/Native/Windows/arm64`，包含七个 FFmpeg DLL 和 `FFmpegUnityBridge.dll`。FFmpeg、dav1d、x264、x265、libvpx、libaom 与桥接使用相同 AArch64 Windows 编译器/ABI；私有 codec 与 C++/线程运行库静态链接，不另部署 codec 或 LLVM runtime DLL。dav1d 使用 Windows AArch64 汇编/线程实现；x264 保留 ARM 汇编，x265/libvpx/libaom 使用本节所述的兼容 ARM 配方。

Windows LLVM 配方显式设置目标 `cross-prefix`，让 FFmpeg 使用同架构的 `dlltool` 生成安装所需的导入库；编码依赖继承目标 `STRIP`。Windows 使用 PE 链接器支持的 `--exclude-all-symbols` 并保留 FFmpeg 的 `.def` 公共导出，Linux/Android 继续使用 `--exclude-libs,ALL` 隐藏私有静态库符号。

ARM64 保留 Direct3D 11/12、DXVA2 与 Vulkan Video 解码，以及 Schannel。固定 NVENC/AMF SDK 不提供此目标的受支持驱动 runtime，ARM64-only 构建不下载其头文件；因此显式禁用这两种编码后端及 CUDA 解码路径，不将 x86/x64 后端表当作 ARM64 硬件能力。编译启用 Direct3D/Vulkan 仍不等于目标 GPU/驱动支持，更不等于经过 Windows ARM64 实机验证。

Unity Windows ARM64 Player importer 使用 `Standalone: Win64` 与 `CPU: ARM64`；Editor 禁用并设置 `DefaultValueInitialized: true`，防止 Unity 首次导入时覆盖兼容选项，桥接保留 Preload。新资产/目录的 `.meta` 成对提供；替换已有 x86/x64 资产保留 GUID。桥接清单同时记录原始 `sourceSha256` 与只归一 CRLF 的 `sourceSha256Lf`，包含 x86 `.def` 链接输入，便于跨主机复核。

多 agent 共享 checkout 时为每个目标设置独占 `FFMPEG_BUILD_ROOT`；FFmpeg 源码和 `toolchains`、`downloads` 也位于该私有根目录，不并发修改同一源码 Git 仓库或解包同一工具链缓存。已验证的工具链可以通过 `LLVM_MINGW` 只读复用，但构建前仍应核对它来自锁定压缩包。

```powershell
# Windows 原生：为该目标选择独占缓存
.\Tools\FFmpeg\build.ps1 -Targets win-arm64 -BuildRoot Tools/FFmpeg/.build/windows-arm64 -RequireAll
# MSYS fork/DLL 初始化受本机环境影响时：使用已有 WSL 与 Linux 主机版工具链
.\Tools\FFmpeg\build.ps1 -UseWsl -WslDistribution Ubuntu-24.04 -Targets win-arm64 -BuildRoot /tmp/majdata-ffmpeg-windows-arm64 -RequireAll -Jobs 8
# 离线配方回归；不代表 ARM64 DLL 已实际运行
python -B Tools/Tests/Modules/FFmpegBuildValidation/test_windows_arm64.py
# 产物源码/架构/导出/导入器验证；无 ARM64 主机时不尝试加载其 DLL
python Tools/FFmpeg/verify-artifacts.py --targets win-x86,win-x64,win-arm64 --skip-host-load
```

## GPU 桥接

默认同时构建各目标的原生桥接；`Native/Unity` 已附带对应版本的官方 PluginAPI 头文件。
Windows、Linux、Android 桥接 ABI 4 加入原生 Vulkan Video 解码设备封装，Windows 另外加入原生 D3D12VA 解码帧呈现，并保留 D3D11/VAAPI/MediaCodec 等既有 GPU 互操作路径。Apple ABI 2 保留 VideoToolbox/CoreVideo→Metal。构建脚本获取并校验固定的 Vulkan-Headers，向 CMake 传入 `FFU_VULKAN_HEADERS`，不依赖另装 Vulkan SDK；新的 FFmpeg 产物目录包含 Khronos 署名与 Apache-2.0 许可及其 SHA256。Windows、Linux、Android 桥接的 `.meta` 默认开启 Preload，以便在 Vulkan 设备创建前追加已探测支持的扩展；替换已加载的桥接后需重启 Unity。硬件路径仍要求驱动、设备和解码格式共同支持，实际验证范围见构建记录与播放器测试记录。
可用 `--unity-plugin-api <Editor/Data/PluginAPI>` / `-UnityPluginApi <path>` 显式选择 SDK。
桥接在 Windows、Apple、Linux 和 Android 目标上由同一脚本构建并按目标 stage。CMake 与目标编译器/SDK也必须就绪。Android 使用同一 NDK 的 `android.toolchain.cmake`，同步 ABI/API 设置并静态链接 C++ 运行库；Linux 复用选中的宿主或交叉 C/C++ 编译器与 sysroot。各平台可用的 GPU 路径以运行时能力检测和该平台测试结果为准。
Windows 桥接复用 FFmpeg 选中的目标 C/C++ 编译器、archiver、windres 及 PATH：选择 llvm-mingw 时桥接使用相同的 `<triple>-clang/clang++`，选择 MinGW GCC 时使用相同的 `<triple>-gcc/g++`。这在 Windows、Linux 和 macOS 主机上一致；一键脚本不假设已安装 MSVC。
CMake 默认优先 Ninja；没有 Ninja 时 Windows 使用 `mingw32-make` / `MinGW Makefiles`，Linux/macOS 使用 GNU make / `Unix Makefiles`。可以用 `FFMPEG_BRIDGE_GENERATOR` 显式选择这三种之一。缺少对应生成器工具或 C++ 编译器会在 `--probe` / `-Probe` 阶段给出明确原因。编译器/生成器配置不同会使用独立缓存，避免与旧 MSVC 缓存混用。LLVM-MinGW 的 target-driver 与 ranlib 别名必须保留：不能把 POSIX symlink 解析成宿主 `clang`，也不能用 NTFS 8.3 名替换其可执行文件名。
如果需要手动使用 MSVC，请按 `Native/` 的独立 CMake 流程构建；一键流程始终跟随 FFmpeg 的 MinGW/LLVM 工具链。
`--without-bridge` / `-WithoutBridge` 可仅构建桌面 FFmpeg 库；iOS 的 `__Internal` 符号要求桥接静态库，因此 iOS 不允许省略桥接。
也可使用 `Native/` 的独立 CMake 指令；硬件零拷贝限制和退回软件上传的行为见该目录文档。

## 验证与分发

本机实际构建结果见 `BUILD-RESULTS.md`，不要把脚本覆盖的平台矩阵当作全部平台已经真机验证。
使用项目的 native smoke/decode 测试以及 Unity 的 Mono/IL2CPP Player 验证版本、打开、解码、seek 和退出。
`python Tools/FFmpeg/verify-artifacts.py` 可复查所有已 stage 库的 SHA256、PE/ELF/Mach-O 目标架构、Apple device/simulator 平台标记、Android 16 KiB LOAD 对齐、Linux 运行时依赖及许可哈希，以及当前主机的 FFmpeg ABI 加载。新构建的 manifest 记录 `softwareDecoders`；主机可加载的产物另检查 `avcodec_find_decoder_by_name("libdav1d")`，避免缺失 AV1 软件回退的构建误报成功。导出符号检查不等同于实际视频解码验证。
包含 `recordingProfile` 的主机产物还检查 `avcodec_find_encoder_by_name()` 和 `av_guess_format()`，防止缺少编码器或封装器；该检查不打开实际设备，也不证明某 GPU 的 CBR/VBR、最大码率或录制集成通过。
2026-10-05 的隔离 Windows x64 录制构建已通过。独立验证以真实编码文件重新解码，验证 MPEG-4 软件 CBR/VBR、帧顺序/方向，以及 Radeon RX 580 2048SP 的 H.264 AMF CBR/VBR；200,000 bit/s CBR 目标分别测得软件 MPEG-4 199,976 bit/s、AMF H.264 200,000 bit/s。该记录属于原生编码/解码与托管会话验证；Unity Camera、其他平台和其他硬件后端的结果应分别参考 [录制验证记录](../Tests/Modules/FFmpegValidation/RESULTS.md)，不能由此推断通过。
Linux stage 会附带 `libva.so.2`、`libva-drm.so.2`、`libdrm.so.2` 和对应许可，避免软件播放也因缺少这些直接依赖而无法加载 FFmpeg。厂商 GPU 驱动仍由目标系统提供。使用自定义 sysroot 时，开发文件和运行时库应属于同一套版本；许可默认从 sysroot 的发行版文档查找，也可通过 `FFMPEG_LINUX_RUNTIME_LICENSE_DIR` 提供 `libva.copyright`、`libva-drm.copyright`、`libdrm.copyright`。
Apple 五个目标的实际构建、原生 Metal/VideoToolbox 测试及当前限制见 [APPLE-RESULTS.md](APPLE-RESULTS.md)。
macOS 发布需要应用签名/公证；包含上述 GPL 编码器的库以及静态链接程序应按其 GPL 许可要求分发。
FFmpeg 源码固定在上述官方 commit，许可和构建配置随产物提供；正式分发须同时履行 [FFmpeg 官方许可要求](https://ffmpeg.org/legal.html)。
