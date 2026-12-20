# FFmpeg 游戏适配验收

FFmpeg 插件（`Assets/Plugins/MajdataPlay/FFmpeg`，Git 子模块 [MajFFmpeg](https://github.com/TeamMajdata/MajFFmpeg)）不引用任何 MajdataPlay 程序集，由宿主安装日志 sink、输出文件 opener、捕获桥和 MediaCodec 查询（见[插件 README](../../../../Assets/Plugins/MajdataPlay/FFmpeg/README.md)「宿主服务」）。本模块验证游戏的实现，即插件验收 [FFmpegValidation](../../../../Assets/Plugins/MajdataPlay/FFmpeg/Tools~/Tests/FFmpegValidation/README.md)（在子模块的 `Tools~/Tests/FFmpegValidation`）不再包含的游戏部分；插件本身的解码、编码与 Unity smoke 仍在 FFmpegValidation。

```powershell
dotnet run --project Tools/Tests/Modules/FFmpegGameValidation/FFmpegGameValidation.csproj
```

需要 .NET 9 SDK，默认 Unity Editor 路径为 `C:/Program Files/Unity Editors/6000.3.17f1/Editor`，其他安装路径用 `-p:UnityEditor=...`；还需要主工程已由 Unity 编译过的 `Library/ScriptAssemblies`（Burst、Collections、Mathematics、RP Core）。工程编译插件的播放与录制源码、FFmpeg.AutoGen、MRP 运行时、`MajdataPlay.IO` 的 Storage、`MajdataPlay.Diagnostics`、ZString、项目 PolySharp 分析器、生成的 Android 包装器 DLL，以及 `Assets/Scripts/Misc` 中的适配器和 Android 录制策略：

| 适配器 | 检查 |
| --- | --- |
| `Diagnostics/MajDebugFFmpegLogSink` | `Install()` 把它设为 `FFmpegLog.Sink`；四个 `FFmpegLogLevel` 保持同名 MajDebug 级别；经该 sink 写出的插件消息在 `MajDebug.FlushLog()` 后以 `[FFmpeg]` tag 出现在 `MajDebug.SetLogWriter` 的日志中，并在 Editor 定义下按 warning 级别转发一次给 Unity logger（以反射设置的记录用 `UnityEngine.Logger` 代替 MajDebug 在 Unity 中初始化的 logger） |
| `Recording/FileSystemFFmpegOutputFileOpener` | `Install()` 把它设为 `FFmpegOutputFiles.Opener`；经 `FileSystem` 在临时目录创建空的可写、可 seek 文件，已有文件抛出 `IOException` 且内容不变 |
| `Recording/MajRenderPipelineFFmpegCaptureBridge` | 安装两次只注册一次；`FFmpegCaptureBridges` 对 MRP 资产（未初始化的托管壳）选择该桥，`Supports` 接受 MRP |
| `Recording/Android/AndroidCapturePolicy` | 验证实际输出包数和探测时限、Auto 的单次重试条件、强制模式、取消与写入失败、硬件组件筛选、尺寸对齐、打开后的硬编校验与格式一致性。 |
| `Recording/Android/SurfaceClock` | 对照原插件逐帧选择，验证 59.85、59.94、60、120 Hz 等输入的时间戳、抖动、真实停顿和时钟漂移。 |
| `Recording/AndroidMediaCodecEncoderQuery` | 只编译：默认 Editor 定义下编译非 Android 分支；以 `-p:DefineConstants="UNITY_ANDROID;ENABLE_PROFILER"` 构建时编译使用生成包装器的 Android Player 分支 |

成功时输出 `PASS: <n> assertions; ...`。这些检查不启动 Unity、不加载 FFmpeg native、不渲染 MRP，也不在 Android 设备上列出 MediaCodec 组件；它们通过不代表游戏场景中的录制、MRP 主屏捕获或设备上的硬件编码已经通过。对应的 Unity 测试是 `Assets/Tests/EditMode/Game/Misc/Diagnostics/MajDebugFFmpegLogSinkTests`、`Assets/Tests/EditMode/Game/Misc/Recording/*FFmpeg*Tests`、`AndroidMediaCodecEncoderQueryTests`，以及 Play Mode 下用 MRP 实际录制主屏相机的 `Assets/Tests/PlayMode/Game/Misc/Recording/MajRenderPipelineFFmpegCapturePlayModeTests`；Android 设备上的查询由 FFmpegValidation 的 Android 托管编码器回归（子模块中的 `Tools~/Tests/FFmpegValidation/run-unity.ps1 -TestAndroidEncoder`，游戏部分从本仓库取得）覆盖。
