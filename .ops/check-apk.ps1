param(
    [string]$Apk = "$PSScriptRoot/../Builds/Android/StarTide.apk",
    [string]$Sdk = "$PSScriptRoot/android-tools/Editor/Data/PlaybackEngines/AndroidPlayer/SDK"
)
$ErrorActionPreference = "Stop"
$Apk = (Resolve-Path -LiteralPath $Apk).Path
if (!(Test-Path -LiteralPath $Sdk) -and $env:ANDROID_HOME) { $Sdk = $env:ANDROID_HOME }
$tools = Get-ChildItem -LiteralPath "$Sdk/build-tools" -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$tools) { throw "Android build-tools not found. Specify -Sdk." }

# Verify the exact file being handed off, without installing it on a device.
$dir = $tools.FullName
$manifest = & "$dir/aapt.exe" dump badging $Apk
if ($LASTEXITCODE) { throw "Could not read APK manifest" }
$manifest | Select-String "^\s*(package:|application:|sdkVersion:|targetSdkVersion:|native-code:|uses-gl-es:|uses-permission:)"
if (!($manifest -match "^package: name='com\.starcurrent\.startide'")) { throw "Unexpected application ID" }
if ($manifest -match "^application-debuggable") { throw "Development build detected" }
if (!($manifest -match "^sdkVersion:'26'")) { throw "Unexpected minimum Android API" }
if (!($manifest -match "^targetSdkVersion:'36'")) { throw "Unexpected target Android API" }
if (!($manifest -match "^launchable-activity:")) { throw "No launch activity" }
if (!($manifest -match "^\s*uses-gl-es:\s*'0x0*30000'")) { throw "Expected OpenGL ES 3.0" }
if ($manifest -match "^uses-permission:.*android\.permission\.INTERNET") { throw "Unexpected network access" }
$tree = & "$dir/aapt.exe" dump xmltree $Apk AndroidManifest.xml
if ($LASTEXITCODE -or !($tree -match 'android:screenOrientation\(.*\)=\(type 0x10\)0x(6|b)$')) {
    throw "Expected both landscape orientations"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($Apk)
try {
    foreach ($abi in 'arm64-v8a','armeabi-v7a') {
        foreach ($library in 'libunity.so','libil2cpp.so','libmain.so') {
            if (!$zip.GetEntry("lib/$abi/$library")) { throw "Missing $abi/$library" }
        }
    }
    $metadata = $zip.GetEntry("assets/bin/Data/Managed/Metadata/global-metadata.dat")
    if (!$metadata) { throw "Missing IL2CPP metadata" }
    # Check the names that survived IL2CPP stripping in the delivered APK.
    $reader = [IO.StreamReader]::new($metadata.Open(), [Text.Encoding]::ASCII)
    try { $names = $reader.ReadToEnd() } finally { $reader.Dispose() }
    foreach ($method in 'ReadPointer','DrawMobileControls','Rasterize','OnApplicationPause','OnApplicationFocus',
                          'SuspendMobileInput','SetAndroidBack','onBackInvoked','RequestExit','IsSoftwareRaster','GuiSprites') {
        if (!$names.Contains($method)) { throw "Missing mobile method: $method" }
    }
    foreach ($probe in 'MobileProbe','CycleProbe','DuelProbe','BossProbe','PlayCheck',
                         'TideProbe','starTideProbeMode','_diagnosticFrames') {
        if ($names.Contains($probe)) { throw "QA instrumentation found in APK: $probe" }
    }
    "IL2CPP  mobile, lifecycle and back handlers present, diagnostic probes excluded"
    $resources = Join-Path $PSScriptRoot "../Assets/Resources"
    $required = @("StarTideSC.ttf", "StarTideSC-OFL.txt", "StarFluidMobile.shader", "GuiSprites.shader",
                  "ParticleTrails.shader", "EclipseCover.png", "EclipseLogo.png", "EclipseSky.png")
    foreach ($name in $required) {
        $guid = (Select-String -LiteralPath "$resources/$name.meta" -Pattern '^guid: (\w+)$').Matches[0].Groups[1].Value
        if (!$zip.GetEntry("assets/bin/Data/$guid")) { throw "Missing $name" }
    }
    foreach ($folder in 'Music','Effects') {
        $clips = Get-ChildItem -LiteralPath "$resources/$folder" -File -Filter "*.meta"
        foreach ($clip in $clips) {
            $guid = (Select-String -LiteralPath $clip.FullName -Pattern '^guid: (\w+)$').Matches[0].Groups[1].Value
            if (!$zip.GetEntry("assets/bin/Data/$guid.resource")) { throw "Missing $($clip.BaseName)" }
        }
        "$folder  $($clips.Count) clips"
    }
} finally { $zip.Dispose() }
& "$dir/zipalign.exe" -c -P 16 4 $Apk
if ($LASTEXITCODE) { throw "APK alignment check failed" }
$jdk = Join-Path $Sdk "../OpenJDK/bin/java.exe"
if (Test-Path -LiteralPath $jdk) {
    & $jdk -jar "$dir/lib/apksigner.jar" verify --verbose $Apk
} else {
    & "$dir/apksigner.bat" verify --verbose $Apk
}
if ($LASTEXITCODE) { throw "APK signature check failed" }
$hash = (Get-FileHash -LiteralPath $Apk -Algorithm SHA256).Hash.ToLowerInvariant()
"SHA256  $hash"
"PASS  $Apk"
