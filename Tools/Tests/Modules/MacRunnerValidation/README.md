# macOS runner validation

Run on macOS with Python 3, Bash and Git:

```bash
python3 -B Tools/Tests/Modules/MacRunnerValidation/test_mac_runner.py
python3 -B Tools/Tests/Modules/MacRunnerValidation/test_ios_export.py
python3 -B Tools/Tests/Modules/MacRunnerValidation/test_android_cache.py
```

The tests use temporary repositories and fake Unity activation results. They
check legacy GameCI serial decoding, persistent license reuse, private activation
logs, actionable administrator setup errors, activation failure handling, and
the actual workflow cleanup scripts. Cleanup must retain Git metadata,
`Library/Bee`, Gradle caches and Xcode DerivedData while removing stale artifacts,
signing files and injected build scripts. Repeating cleanup and an initial run
without a checkout are covered. A real submodule-to-package migration checks
that both self-hosted jobs remove obsolete submodule worktrees after checkout
while retaining their Git object caches. Android SDK/NDK replacement is exercised with
paths containing hyphens and dots to catch accidental Perl replacement escaping.
The iOS append option and persistent Xcode build settings are checked as well.
Cache migration preserves native object contents and timestamps, repeated patching
is idempotent, repeated build-phase IDs from append exports are removed per
target without reordering unique phases, and an unexpected generated Xcode phase
is rejected. The signing test exercises a runner temp path containing spaces, checks
the masked password and verifies that the certificate action owns keychain cleanup.
Android lanes are checked against the shared frozen Fastlane bundle. The build
jobs are checked for the shared FFmpeg Git LFS fetch script and its Git LFS
provisioning for the Mac runners.

The mobile export tests cover initial and subsequent iOS exports, including empty
Xcode directories and paths containing spaces. Android cache tests invalidate
graphs targeting a previous workspace even when that directory still exists,
retain current caches and symlink aliases, and reject relative output paths or
cache symlinks that could remove files outside the export.

This suite does not validate Unity entitlements, network activation, project
import, IL2CPP output, Xcode signing, or Android/iOS/macOS Player behavior. Run a
manual `Build Project` workflow twice to validate those build layers and compare
incremental build timings; manual dispatch does not publish releases or stores.

For TestFlight publishing, run `ruby Tools/Tests/Modules/MacRunnerValidation/test_testflight.rb`
and `python3 -B -m unittest discover -s Tools/Tests/Modules/MacRunnerValidation`.
These exercise the seven-day boundary, legacy compliance repair, commit notes, and signed
IPA metadata checks with local fixtures. They do not change App Store Connect.

## OpenHarmony

Run the same checks as the `build-openharmony` job from the repository root.

```bash
python3 -B Tools/Tests/Modules/CurlAbiValidation/test_openharmony.py
python3 -B Tools/Tests/Modules/OpenHarmonyImportValidation/test_entry_resources.py
python3 -B -m unittest discover -s Tools/Tests/Modules/MacRunnerValidation -p 'test_openharmony*.py'
python3 -B Tools/Tests/Modules/MacRunnerValidation/test_mac_runner.py OpenHarmonyWorkflowTests
```

The tests use a stand-in editor and synthetic HAPs to check the build flags,
isolation from custom signing and npm settings, exit codes, stale output,
ZIP naming, default compression, byte-for-byte HAP preservation, entry metadata
and mandatory ARM64 libraries. The tests simulate the shared artifact download
and check the release checksum, source links, version and revision. Workflow
checks cover PR isolation and validation before the shared Nightly tag moves.
They do not upload packages or change tags. The real
[Mac build](../../../CI/README.md#openharmony-ci) additionally needs the
activated editor and DevEco toolchain. Device installation and playback
require separate verification.
