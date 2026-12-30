# Platform syntax validation

Run from the repository root with Git and the .NET 9 SDK. The second command
uses the validator built by the first and requires Python 3.9 or newer.

```sh
dotnet run --project Tools/Tests/Modules/PlatformSyntaxValidation/PlatformSyntaxValidation.csproj
python3 -B Tools/Tests/Modules/PlatformSyntaxValidation/test_platforms.py
```

The validator reads every Git-tracked C# file under `Assets/`, including
Unity tests. Stage new files before checking them locally. It uses Roslyn
from the SDK in the project's preview language mode. Syntax errors fail
the run and include the file, line, column and affected configurations.
Files with the same relevant symbols are parsed once per distinct combination.

| Target | Player variants |
| --- | --- |
| Windows | 32-bit and 64-bit, Mono and IL2CPP |
| Linux, macOS | 64-bit, Mono and IL2CPP |
| Android | 32-bit and 64-bit, Mono and IL2CPP |
| iOS | 64-bit IL2CPP with the iPhone project defines |
| OpenHarmony | 64-bit IL2CPP with Tuanjie 2022.3 symbols |

Each target is also parsed for Windows, Linux and macOS editor hosts.
Players include release and development variants. Architectures sharing
the same symbols, such as Windows x64 and ARM64, share a parse. The fixtures
exercise conditional errors in a temporary repository, inactive code and
unresolved Unity references.

Keep [PlatformProfiles.cs](PlatformProfiles.cs) in sync with new target
symbols and engine upgrades. These profiles exercise conditional source
branches independently of assembly membership. They do not resolve types,
apply assembly-specific version defines, import assets, compile native code
or run the Unity or Tuanjie compiler. Submodule sources are outside the
parent repository's index.
