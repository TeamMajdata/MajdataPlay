# Tests

Test and validation suites for MajdataPlay, kept outside the main Unity project, and the runner for the
Unity Test Framework suite that lives inside it under `Assets/Tests`.

| Path | Contents |
| --- | --- |
| [`Modules/`](Modules/README.md) | Per-module standalone validation programs (.NET 9 harnesses that link production sources), isolated Unity validation scripts, and their documentation. |
| [`Modules/SensorDebugValidation/`](Modules/SensorDebugValidation/README.md) | Sensor style/position settings, real mesh and culling-bounds checks, and optional D3D11 pixel validation. |
| [`Run-UnityTests.ps1`](Run-UnityTests.ps1) | Runs the Unity Test Framework suite, which lives in the main project under [`Assets/Tests`](../../Assets/Tests/README.md), in an isolated copy of the project. |

## Pull request preflight

[PR preflight](../../.github/workflows/pr-preflight.yml) runs on GitHub-hosted
Ubuntu for pull requests to any branch. New commits cancel the previous run
for that PR. To reproduce the checks from the repository root, use Git,
Python 3.9+ and the .NET 9 SDK.

```sh
python3 -B Tools/Tests/Modules/UnityProjectValidation/test_project.py
dotnet run --project Tools/Tests/Modules/PlatformSyntaxValidation/PlatformSyntaxValidation.csproj
python3 -B Tools/Tests/Modules/PlatformSyntaxValidation/test_platforms.py
dotnet run --project Tools/Tests/Modules/SettingValidation/SettingValidation.csproj
dotnet run --project Tools/Tests/Modules/IOValidation/IOValidation.csproj
dotnet run --project Tools/Tests/Modules/ImportValidation/ImportValidation.csproj
dotnet run --project Tools/Tests/Modules/ChartStorageValidation/ChartStorageValidation.csproj
```

The Unity project check reads the Git index for missing or orphaned `.meta` files
on scripts, assembly files, scenes, prefabs, `.asset` files, materials and
shaders. Stage new files before running this check locally. It also parses
assembly definitions, assembly references and the Unity package manifests.

The [platform syntax check](Modules/PlatformSyntaxValidation/README.md)
parses tracked C# files under `Assets/` for Windows, Linux, macOS, Android,
iOS and OpenHarmony. The standalone tests cover settings, I/O, chart imports,
[storage and scanning](Modules/ChartStorageValidation/README.md). The workflow
uses a sparse checkout without submodules or LFS downloads. Unity compilation,
native plugins, Player builds and hardware tests remain separate.
