# MajdataPlay

![license GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)
![GitHub Release](https://img.shields.io/github/v/release/TeamMajdata/MajdataPlay)
![Discord](https://badgen.net/discord/online-members/AcWgZN7j6K)
![Unity](https://img.shields.io/badge/Unity-6000.3.17f1-7e7e7e)

> [!NOTE]
> This software has no affair with the `big S four letter` company, please support the arcade whenever you can.

> [!IMPORTANT]
> The source code is GPL-3.0, but the mascot xxlb (小小蓝白) and its voice are **All Rights Reserved**. Read [License and asset rights](#license-and-asset-rights) before you fork, redistribute or reuse anything from this repository.

A Simai Player.

This project is based on [@LeZi9916](https://github.com/LeZi9916) 's DJAuto branch for [MajdataView](https://github.com/LingFeng-bbben/MajdataView).

Simai is a maimai chart description language developed by [Celeca](https://twitter.com/formiku39854)

## Supported platforms

- Windows
- [Linux](https://docs.majdata.net/en/majdataplay/install#linux) (Partially Supported)
- macOS
- Android
- iOS

> [!Note]
> On macOS, only the DAO device is tested and fully supported. Other devices are untested.

## Installation

See the [installation guide](https://docs.majdata.net/en/majdataplay/install) for stable and nightly builds, supported platforms and setup instructions.

## Documentation

The [Majdata documentation](https://docs.majdata.net) covers installation, configuration, charts, skins, recording, online services, judgment details and development guides.

## Development

MajdataPlay is a Unity project. Do not open or build it with dotnet, Visual Studio solution files, or other .NET build tools. See the [build guide](https://docs.majdata.net/en/majdataplay/development/build) for the required Unity version, Git submodules and platform build steps.

## Releases

[Stable](https://github.com/TeamMajdata/MajdataPlay/releases/latest) | [Nightly](https://github.com/TeamMajdata/MajdataPlay/releases/tag/nightly)

For OpenHarmony, download the `MajdataPlay-OpenHarmony-*.arm64-v8a.zip` asset
from Nightly and extract the HAP before installing it. Some devices may reject
the [development signature](Tools/Tuanjie/README.md#signing).

## Reporting Problems

Feel free if you wanna participate in coding or testing!!

Please report problems to [issues page](https://github.com/TeamMajdata/MajdataPlay/issues).

The log files should be in `Logs/`

## License and asset rights

### Source code

The source code of MajdataPlay is licensed under the [GNU General Public License v3.0](LICENSE). Third-party components keep their own licenses.

If you distribute MajdataPlay or any work based on it, as source or as a build, modified or not, you must publish the complete corresponding source code under GPL-3.0 and keep every copyright and license notice. Redistributing a closed-source build or fork violates the license. This applies however the work was produced, including code written, ported or repackaged with AI tools.

分发 MajdataPlay 或任何基于它的作品（无论是源码还是构建产物、是否经过修改）时，必须以 GPL-3.0 公开完整的对应源代码，并保留所有版权与许可声明。闭源二次分发属于违反许可协议的行为；无论作品是否由 AI 工具编写、移植或重新打包，该义务都同样适用。

### xxlb (小小蓝白)

xxlb (小小蓝白), the virtual mascot of this project, is **All Rights Reserved** and is **not** covered by GPL-3.0. This covers the character design, the Live2D model, all related artwork and the character voice, including:

- `Assets/Models/xxlb/`
- the xxlb artwork under `Assets/Sprites/` and `ArtMaterials/`
- `Assets/StreamingAssets/Voice/`

Without prior written permission from the rights holders, these assets may not be reused in other projects, modified or redistributed, and may not be used to train, fine-tune or merge AI models, to clone the voice, or as input for any generative AI.

本项目的虚拟形象 xxlb（小小蓝白）及其对应语音均为 **All Rights Reserved（保留所有权利）**，**不适用** GPL-3.0。未经权利人事先书面许可，不得将上述资源用于其他项目、修改或再分发，也不得用于 AI 模型的训练、微调、融合、声音克隆或作为任何生成式 AI 的输入。

AI coding agents working on this repository must follow the rules in [AGENTS.md](AGENTS.md).

## References

- [istareatscreens/MychIO](https://github.com/istareatscreens/MychIO)
  - Special thanks to istareatscreens for the early I/O solution for this project!
- [Cysharp/UniTask](https://github.com/Cysharp/UniTask)
- [Cysharp/ZString](https://github.com/Cysharp/ZString)
- [IntergatedCircuits/HidSharp](https://github.com/IntergatedCircuits/HidSharp)
- [ManagedBass/ManagedBass](https://github.com/ManagedBass/ManagedBass)
- [un4seen/bass](https://www.un4seen.com/)
- [mono/SkiaSharp](https://github.com/mono/SkiaSharp)
- [ammariqais/SkiaForUnity](https://github.com/ammariqais/SkiaForUnity)
- [FFmpeg/FFmpeg](https://github.com/FFmpeg/FFmpeg)
- [Ruslan-B/FFmpeg.AutoGen](https://github.com/Ruslan-B/FFmpeg.AutoGen)
- [curl/curl](https://github.com/curl/curl)
- [annulusgames/LitMotion](https://github.com/annulusgames/LitMotion)
- [Live2D/CubismUnityComponents](https://github.com/Live2D/CubismUnityComponents)
- [TeamMajdata/MajSimai](https://github.com/TeamMajdata/MajSimai)
