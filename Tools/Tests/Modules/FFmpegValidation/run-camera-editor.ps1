param(
    [string] $UnityEditor = 'C:\Program Files\Unity Editors\6000.3.17f1\Editor\Unity.exe',
    [string] $ProjectDirectory = ''
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../../..')).Path
$work = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.work'))
if (-not $ProjectDirectory) {
    $ProjectDirectory = Join-Path $work 'camera-builtin/Project-x64-native-video'
}
$project = (Resolve-Path -LiteralPath $ProjectDirectory).Path
if (-not $project.StartsWith($work + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Inspector validation must use an isolated project below FFmpegValidation/.work.'
}
$version = Join-Path $project 'ProjectSettings/ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $version) -or (Get-Content -LiteralPath $version -Raw) -notmatch '6000\.3\.17f1') {
    throw 'Prepare this isolated Unity 6000.3.17f1 project with run-unity.ps1 -TestCameraCapture first.'
}
# Replace rather than merge the plugin sources, so that files removed from the
# repository do not linger in the reused isolated project.
foreach ($pluginFolder in @('Runtime', 'Editor', 'Recording')) {
    $stalePlugin = Join-Path $project "Assets/Plugins/FFmpeg/$pluginFolder"
    if (Test-Path -LiteralPath $stalePlugin) { Remove-Item -LiteralPath $stalePlugin -Recurse -Force }
}
Copy-Item -LiteralPath (Join-Path $repo 'Assets/Plugins/MajdataPlay/FFmpeg/Runtime') -Destination (Join-Path $project 'Assets/Plugins/FFmpeg') -Recurse -Force
Copy-Item -LiteralPath (Join-Path $repo 'Assets/Plugins/MajdataPlay/FFmpeg/Editor') -Destination (Join-Path $project 'Assets/Plugins/FFmpeg') -Recurse -Force
# The capturer and its Inspector are in the optional recording assembly.
Copy-Item -LiteralPath (Join-Path $repo 'Assets/Plugins/MajdataPlay/FFmpeg/Recording') -Destination (Join-Path $project 'Assets/Plugins/FFmpeg') -Recurse -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'UnityCameraEditorSmoke.cs') -Destination (Join-Path $project 'Assets/Editor/UnityCameraEditorSmoke.cs') -Force
# The Inspector records to a path; the project's own services (installed after every domain reload, as a host
# application installs its own) create the file and keep the plugin's log. The game's sink and opener are not used;
# remove copies left by earlier versions of these scripts.
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SmokeHostServices.cs') -Destination (Join-Path $project 'Assets/Smoke/SmokeHostServices.cs') -Force
foreach ($obsolete in @('Assets/Smoke/MajDebugFFmpegLogSink.cs', 'Assets/Smoke/MajDebugFFmpegLogSink.cs.meta', 'Assets/Smoke/FileSystemFFmpegOutputFileOpener.cs', 'Assets/Smoke/FileSystemFFmpegOutputFileOpener.cs.meta')) {
    $obsoleteFile = Join-Path $project $obsolete
    if (Test-Path -LiteralPath $obsoleteFile) { Remove-Item -LiteralPath $obsoleteFile }
}
$utf8 = New-Object Text.UTF8Encoding($false)
foreach ($smokeDefinition in @('Assets/Smoke/FFmpeg.Player.Smoke.asmdef', 'Assets/Editor/FFmpeg.Player.Smoke.Editor.asmdef')) {
    # A project prepared by an older run-unity.ps1 may predate the recording assembly.
    $definition = Join-Path $project $smokeDefinition
    $assembly = Get-Content -LiteralPath $definition -Raw | ConvertFrom-Json
    $references = @($assembly.references)
    foreach ($required in @('MajdataPlay.FFmpeg', 'MajdataPlay.FFmpeg.Recording')) {
        if ($required -notin $references) { $references += $required }
    }
    $assembly.references = $references
    [IO.File]::WriteAllText($definition, ($assembly | ConvertTo-Json -Depth 8), $utf8)
}
$result = Join-Path (Split-Path -Parent $project) 'inspector'
New-Item -ItemType Directory -Path $result -Force | Out-Null
$report = Join-Path $result 'camera-inspector.txt'
$log = Join-Path $result 'camera-inspector.log'
if (Test-Path -LiteralPath $report) {
    Remove-Item -LiteralPath $report
}
# GUI validation deliberately uses the regular Editor event loop. The production
# Inspector is drawn from an EditorWindow's real Layout and Repaint callbacks.
$arguments = @('-force-d3d11', '-projectPath', ('"' + $project + '"'), '-logFile', ('"' + $log + '"'),
    '-executeMethod', 'FFmpegCameraEditorSmoke.Run', '-cameraEditorReport', ('"' + $report + '"'))
$process = Start-Process -FilePath $UnityEditor -ArgumentList $arguments -WindowStyle Hidden -PassThru
if (-not $process.WaitForExit(120000)) {
    $process.Kill()
    throw "Inspector validation timed out: $log"
}
if (-not (Test-Path -LiteralPath $report)) {
    Get-Content -LiteralPath $log -Tail 70
    throw "Inspector validation produced no report: $log"
}
$text = Get-Content -LiteralPath $report -Raw
Write-Output $text
if ($process.ExitCode -ne 0 -or -not $text.StartsWith('PASS:')) {
    throw "Inspector validation failed: $log"
}
