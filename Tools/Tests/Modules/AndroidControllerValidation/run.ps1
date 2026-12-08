# Compiles the Android-independent controller sources with JVM fakes and runs every Java logic test.
param([string]$JavaHome = $env:JAVA_HOME)
# Native tools report failures through exit codes, which are checked explicitly; Windows PowerShell 5.1 would
# otherwise abort on diagnostic lines a test writes to stderr.
$ErrorActionPreference = 'Continue'
if (-not $JavaHome) { throw 'Set JAVA_HOME or pass -JavaHome (JDK 17 or newer).' }
$project = (Resolve-Path "$PSScriptRoot/../../../..").Path
$app = "$project/Assets/Plugins/Android/src/java/net/majdata/majdataplay"
$src = "$app/androidcontroller"
$out = "$PSScriptRoot/.work/classes"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null

# Production sources without Android framework dependencies beyond the JVM fakes in fakes/.
$sources = @(
    # Generic USB transport: discovery, plans, batches, output policies and dashboard diagnostics.
    'ControllerStatus', 'KeyboardState', 'UsbRecovery', 'HidReportQueue', 'HidReportInfo', 'UsbDeviceDescriptor',
    'InterfaceDescriptor', 'EndpointDescriptor', 'UsbJson', 'UsbCandidateRules', 'UsbCatalogue', 'UsbOpenPlan',
    'UsbBatch', 'UsbRecord', 'CdcStreamQueue', 'UsbBatchQueue', 'UsbChannelIo', 'UsbOutputWorker',
    'UsbChannelState', 'UsbChannelLifecycle', 'UsbDeviceOwnership', 'UsbBindingOpen', 'UsbDescriptorProbes',
    'UsbKeyboardOwnership', 'UsbBindingSlot',
    'SwitchTransitions',

    'DashboardInputSource', 'DashboardDiagnostics',
    # External display and dashboard logic.
    'DisplayGeometry', 'OutputMode', 'SurfaceRetirement', 'PlayerFence', 'RouteLifecycle', 'RetiringSessions',
    'ControllerSessions', 'DisplayHandshake', 'RenderSession', 'PhoneSurfaceReturn', 'PhoneReturnRetry', 'PhoneContentReveal',
    'PlayerDisplayAccess', 'ExternalHandoff', 'FirstFrameProbe',
    'TransitionFade', 'InsetsPlacement', 'PhoneRequest', 'DashboardArtwork', 'TextAutoSize', 'UsbAttachAlias', 'DashboardBackKey', 'DashboardLayout',
    'WidgetFields', 'DashboardTextCatalog', 'FlatJson', 'DashboardLayoutStore'
) | ForEach-Object { "$src/$_.java" }
$sources += "$app/SurfaceHolderTracker.java"
$files = @($sources) + @(Get-ChildItem $PSScriptRoot -Filter '*.java' -Recurse |
    Where-Object { $_.FullName -notlike '*\.work\*' } | ForEach-Object FullName)
& "$JavaHome/bin/javac.exe" -encoding UTF-8 --release 17 -d $out $files
if ($LASTEXITCODE -ne 0) { throw 'javac failed' }

$tests = @(
    'KeyboardStateTest', 'UsbKeyboardOwnershipTest', 'UsbBindingSlotTest', 'UsbRecoveryTest', 'HidReportQueueTest', 'HidReportInfoTest', 'CdcStreamQueueTest',
    'UsbOutputWorkerTest', 'UsbHandoffTest', 'UsbDiscoveryPlanTest', 'UsbBatchGoldenTest', 'UsbBatchUnbindTest',
    'DashboardDiagnosticsTest',
    'DisplayGeometryTest', 'OutputModeTest', 'SurfaceRetirementTest', 'RouteLifecycleTest', 'ControllerSessionsTest',
    'DisplayHandshakeTest', 'UsbForcedProbeTest', 'PhoneContentRevealTest', 'PlayerDisplayAccessTest', 'ExternalHandoffTest', 'TransitionFadeTest', 'InsetsPlacementTest', 'PhoneRequestTest',
    'RenderSessionTest', 'PhoneSurfaceReturnTest', 'PhoneReturnRetryTest', 'DashboardArtworkTest', 'TextAutoSizeTest', 'UsbAttachAliasTest', 'DashboardBackKeyTest',
    'DashboardLayoutTest', 'WidgetFieldsTest', 'DashboardTextCatalogTest', 'DashboardLayoutStoreTest', 'DashboardThemeResourceTest'
) | ForEach-Object { "net.majdata.majdataplay.androidcontroller.$_" }
# Activity-level helpers outside the controller package.
$tests += 'net.majdata.majdataplay.SurfaceHolderTrackerTest'
foreach ($test in $tests) {
    # The resource test reads the androidlib resources relative to the repository root.
    & "$JavaHome/bin/java.exe" -cp $out $test $project
    if ($LASTEXITCODE -ne 0) { throw "$test failed" }
}
Write-Output "PASS: $($tests.Count) Android controller Java test classes"
