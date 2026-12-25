# Shared Godot player tests

Run these commands at the repository root with the Godot 4.8 .NET executable in `GODOT` and the .NET 10 SDK on `PATH`.

```sh
dotnet build Godot/MajdataPlay.csproj
dotnet build Tools/Tests/Modules/GodotSharedValidation/GodotSharedValidation.csproj
"$GODOT" --headless --path Tools/Tests/Modules/GodotSharedValidation --script res://run.gd
```

The test project references the compiled Debug player and links the original NUnit sources under [Assets/Tests](../../../../Assets/Tests). Rebuild both projects after changing the game. The headless engine supplies real Godot project settings, input events and native bindings. The runner uses the checkout's version and resource directory and registers the original FFmpeg and Simai services. Do not launch this assembly with a standalone .NET test host. The Godot runtime must be initialized first.

A successful run exits with code zero and prints `GODOT_SHARED_VALIDATION_PASSED`. The NUnit report is under `.godot/validation/results.xml` in the test project. The harness uses `.godot/fixtures` for temporary storage and never selects a player's existing profile.

The tests cover the source buffers, collections, file storage, shared slide parsing, note grouping, pooled note creation, scoring, gameplay shortcuts, playback clocks, input snapshots, settings, manifests, localization and library operations. The two song fixtures expose empty paths for media they do not contain. The input fixtures use the Godot window's real text focus, the original touch tests and the physical binding tables. They also exercise the cabinet and device protocols using scripted inputs, closed serial ports and loopback transports. Audio fixtures use the original BASS test support on the no-sound output. These checks do not require or certify hardware.

To select just the original frame and judgment fixtures, run the following command after the build. Filtered runs write `.godot/validation/selected.xml` and retain the full report.

```sh
"$GODOT" --headless --path Tools/Tests/Modules/GodotSharedValidation --script res://run.gd -- --namespace MajdataPlay.Tests.Game.Notes.PlayMode
```

The fixtures use the repository's `GameplayRig`, `FakeNoteController`, predefined press times and real Godot note services. They exercise ordered clicks, hold release and shortcut blocking, mine behavior, offset conversion and input timestamps. The feedback nodes read their metadata from the converted View scene. Tests that depend on Unity's renderer and GameObject layers run under Unity. Use the graphical player tests for the Godot materials, hit animations and particle samples.

The keyboard initialization test exercises the Godot event sampler and checks both edges of a short tap. Its Unity branch retains the daemon-thread check.

The runner executes the original storage, cache and online service fixtures on the main thread. The coroutine adapter awaits tasks from the original UniTask test bodies and fails on unsupported Unity yield instructions. Transport fixtures load the same native curl library as the source player and use local loopback servers. Windows ARM64 lacks the upstream plugin and omits the curl-dependent fixtures. These checks require no live account.

Run [player validation](../GodotPlayerValidation/README.md) for scenes, real charts, recording and local services. Run the original EditMode and PlayMode suites with Unity 6000.3.17f1 for Unity object lifecycles and editor tools.

## Compare a Unity baseline

Use the raw XML reports from an unmodified checkout at the same revision and on the same host. For example, after the two Unity test runs and the headless run above, use the actual report paths in this command.

```sh
python3 -B Tools/Tests/Modules/GodotSharedValidation/compare_results.py /path/to/EditMode.xml /path/to/PlayMode.xml
```

A nonzero NUnit exit remains a failed suite. This separate comparison identifies additional failures and lists the cases that failed in both engines. Inspect both messages before attributing them to the same cause. For example, the original file-system fixtures expect several Windows naming, path and file attribute rules on all hosts. The runner keeps those assertions when executed on macOS or Linux.

Unity's test runner records the type of some array arguments while the Godot runner lists their values. The comparison counts these parameter groups and flags ambiguous failures for inspection. It only compares cases included in the Godot report. Use the original Unity suites to verify the remaining cases.
