param(
    [string]$Tag="build",
    [string]$Method="TideBuild.Windows",
    [ValidateRange(1,2147483)][int]$TimeoutSeconds=1200,
    [string]$EditorPath
)
$ErrorActionPreference="Stop"
$root=Split-Path -Parent $PSScriptRoot
$log=Join-Path $root ".ops/$Tag.log"
$target = if ($Method -eq "TideBuild.Android") { "Android" } else { "Win64" }
$mobile = $Method -in "TideBuild.Android","TideBuild.MobilePreview"
$tools = Join-Path $PSScriptRoot "android-tools"
$localEditor = Join-Path $tools "Editor/Unity.exe"
if (!$EditorPath) {
    $EditorPath = if ($mobile -and (Test-Path -LiteralPath $localEditor)) {
        $localEditor
    } else { "C:/Program Files/Unity/Hub/Editor/6000.5.7f1/Editor/Unity.exe" }
}
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = $EditorPath
$start.Arguments = "-batchmode -quit -buildTarget $target -job-worker-count 3 -projectPath `"$root`" -executeMethod $Method -logFile `"$log`""
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WindowStyle = "Hidden"
if ($mobile -or $EditorPath -eq $localEditor) {
    # Keep large downloads project-local. Nothing here starts a device or
    # changes the machine's SDK, Java settings or global Gradle preferences.
    $paths = @{
        UPM_CACHE_ROOT="upm"; GRADLE_USER_HOME="gradle"; BEE_CACHE_DIRECTORY="bee"
        TMP="tmp"; TEMP="tmp"; ANDROID_USER_HOME="android-home"
    }
    foreach ($key in $paths.Keys) {
        $folder = Join-Path $tools $paths[$key]
        [IO.Directory]::CreateDirectory($folder) | Out-Null
        $start.EnvironmentVariables[$key] = $folder
    }
    $start.EnvironmentVariables["BEE_BUILD_THREADS"] = "2"
    $start.EnvironmentVariables["DOTNET_PROCESSOR_COUNT"] = "2"
    if ($target -eq "Android") {
        # Serialize IL2CPP metadata collection. The Windows converter can
        # fault in its parallel sorting step on this project.
        if ($env:IL2CPP_ADDITIONAL_ARGS -notmatch '(?:^|\s)--jobs(?:=|\s)') {
            $start.EnvironmentVariables["IL2CPP_ADDITIONAL_ARGS"] = ("$env:IL2CPP_ADDITIONAL_ARGS --jobs=1").Trim()
        }
    }
    $start.EnvironmentVariables["GRADLE_OPTS"] = "$env:GRADLE_OPTS -Dorg.gradle.workers.max=2"
}
$proc=[System.Diagnostics.Process]::Start($start)
if (!$proc.WaitForExit($TimeoutSeconds * 1000)) {throw "Unity is still running after $TimeoutSeconds s (PID $($proc.Id)). See $log"}
Select-String -Path $log -Pattern 'error CS|warning CS|error [0-9]|shader (error|warning)|TideChecks:|Windows x64 Mono build|Android IL2CPP build|Build completed|Aborting batchmode|Build failed|Exiting batchmode|error building' | Select-Object -Last 22 -ExpandProperty Line
if ($proc.ExitCode) {throw "Editor exit $($proc.ExitCode)"}
# Unity can report a successful player build with a broken Resources shader.
if (Select-String -LiteralPath $log -Pattern 'shader error' -Quiet) {throw "Shader compilation failed. See $log"}
