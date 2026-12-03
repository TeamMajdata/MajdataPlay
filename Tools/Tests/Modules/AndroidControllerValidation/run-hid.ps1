# Compiles the production UsbIo transport against Android USB fixtures and runs the HID/CDC transport test,
# once for the API 26+ request path and once for the API 25 request path. The output worker is compiled with it, so
# an output-only HID banner is checked through the same worker the host uses.
param([string]$JavaHome = $env:JAVA_HOME)
# Native tools report failures through exit codes, which are checked explicitly; Windows PowerShell 5.1 would
# otherwise abort on diagnostic lines a test writes to stderr.
$ErrorActionPreference = 'Continue'
if (-not $JavaHome) { throw 'Set JAVA_HOME or pass -JavaHome (JDK 17 or newer).' }
$project = (Resolve-Path "$PSScriptRoot/../../../..").Path
$src = "$project/Assets/Plugins/Android/src/java/net/majdata/majdataplay/androidcontroller"
$work = "$PSScriptRoot/.work/hid"
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force "$work/src", "$work/classes" | Out-Null
$files = @('UsbIo', 'InterfaceDescriptor', 'EndpointDescriptor', 'UsbDeviceDescriptor', 'HidReportInfo',
    'UsbOutputWorker', 'UsbOpenPlan', 'UsbBatch', 'UsbRecord', 'UsbJson') | ForEach-Object { "$src/$_.java" }
foreach ($fixture in Get-ChildItem "$PSScriptRoot/hid-transport" -Filter '*.fixture') {
    $target = "$work/src/$($fixture.Name.Replace('.fixture', ''))"
    Copy-Item -LiteralPath $fixture.FullName -Destination $target
    $files += $target
}
& "$JavaHome/bin/javac.exe" -encoding UTF-8 --release 17 -d "$work/classes" $files
if ($LASTEXITCODE -ne 0) { throw 'HID javac failed' }
foreach ($api in @(26, 25)) {
    & "$JavaHome/bin/java.exe" -cp "$work/classes" net.majdata.majdataplay.androidcontroller.UsbTransportTest $api
    if ($LASTEXITCODE -ne 0) { throw "HID transport test failed at API $api" }
}
