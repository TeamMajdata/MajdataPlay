# Setting text animation regression

Run from the repository root after opening the project in Unity at least once.
Pass the path to the Unity executable for your host.

```powershell
./Tools/Tests/Modules/ValidateSettingText.ps1 -UnityPath 'C:/Program Files/Unity Editors/6000.3.17f1/Editor/Unity.exe'

# macOS with a separate work directory
./Tools/Tests/Modules/ValidateSettingText.ps1 -UnityPath '/Applications/Unity/Hub/Editor/6000.3.17f1/Unity.app/Contents/MacOS/Unity' -WorkRoot $env:TMPDIR
```

The script stages an isolated project in `<WorkRoot>/SettingTextValidation`.
The default work root is the repository's `Temp` directory. The project uses the
locally cached uGUI package, TMP Essential Resources and a copy of the test font.
Unity runs in batch mode without graphics and writes `validation.log` in the
isolated project. The main project's scenes and fonts remain unchanged.

The test uses the production `SettingTextTint`, `MenuTitleDisplayer`,
`TMPTextExtensions` and `SettingFontWarmup` with real TMP components and font
atlases. Only localization is stubbed. The harness calls the title lifecycle
methods explicitly because it runs in Edit Mode.

Each case uses 120 animation samples in Unity 6000.3.17f1.

| Case | TMP vertices dirty callbacks | TMP layout dirty callbacks | TMP mesh generation callbacks |
| --- | ---: | ---: | ---: |
| Baseline `TMP_Text.color` animation | 120 | 0 | 120 |
| Renderer tint with position/scale animation | 0 | 0 | 0 |
| Translation of an unselected category title | 0 | 0 | 0 |

Selection changes the title width and font size. A separate 120-sample transition
checks the masked viewport, text width, font size and tint of both main and fallback
glyphs. The harness also checks that the title stays on one line and that changing
the text still regenerates its mesh. Bulk font warmup handles fallback
cycles, static fonts, surrogate pairs, invalid UTF-16 and control characters
without changing font feature preferences. Rendering the warmed Chinese/numeric
corpus, and a second locale corpus, adds no glyphs during PreRender.

A successful run exits with code zero and logs `SETTING_TEXT_VALIDATION_PASSED`.
The checks cover mesh regeneration and glyph growth. They do not compare rendered
images or measure frame time for the full Setting scene.
