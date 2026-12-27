param(
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Tag = "mobile",
    [switch]$SkipBuild,
    [string]$EditorPath,
    [ValidateRange(10,600)][int]$TimeoutSeconds = 90
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$game = Join-Path $root "Builds/AndroidQA/StarTide.exe"
if (!$SkipBuild) {
    & "$PSScriptRoot/build.ps1" -Method TideBuild.MobilePreview -Tag "$Tag-build" -EditorPath $EditorPath
}
if (!(Test-Path -LiteralPath $game)) { throw "Missing mobile preview. Run without -SkipBuild." }

# The Windows player needs a real surface for OnGUI and GPU readback. Host it
# off-screen, without activation, and mute only this player's AudioListener.
Add-Type -AssemblyName System.Windows.Forms
if (!("StarTide.PreviewWindow" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
namespace StarTide {
    public static class PreviewWindow {
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    }
}
"@
}

function Invoke-StarTidePreview([string]$Name, [int]$Width, [int]$Height, [switch]$Cutout) {
    $prefix = "$Tag-$Name"
    $log = Join-Path $PSScriptRoot "$prefix.log"
    $form = [System.Windows.Forms.Form]::new()
    $player = $null
    try {
        $form.ShowInTaskbar = $false
        $form.FormBorderStyle = "None"
        $form.StartPosition = "Manual"
        $form.Opacity = 0
        $left = [System.Windows.Forms.SystemInformation]::VirtualScreen.Left - $Width - 100
        $form.Location = [Drawing.Point]::new($left, 0)
        $form.ClientSize = [Drawing.Size]::new($Width, $Height)
        $handle = $form.Handle
        [void][StarTide.PreviewWindow]::ShowWindowAsync($handle, 4)
        [System.Windows.Forms.Application]::DoEvents()
        $options = "-parentHWND $handle -force-d3d11 -screen-fullscreen 0 -screen-width $Width -screen-height $Height " +
            "-silentQA -tideQA -qaTag $prefix -qaFps 30 -mobileUI -mobileProbe -logFile `"$log`""
        if ($Cutout) { $options += " -qaCutout" }
        $started = [DateTime]::UtcNow
        $player = Start-Process -FilePath $game -WorkingDirectory $root -WindowStyle Hidden -ArgumentList $options -PassThru
        $player.PriorityClass = "BelowNormal"
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $child = [IntPtr]::Zero
        while (!$player.WaitForExit(20)) {
            [System.Windows.Forms.Application]::DoEvents()
            if ($child -eq [IntPtr]::Zero) {
                $child = [StarTide.PreviewWindow]::GetWindow($handle, 5)
                if ($child -ne [IntPtr]::Zero) { [void][StarTide.PreviewWindow]::ShowWindowAsync($child, 4) }
            }
            if ($timer.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "Timeout. See $log" }
        }
        if ($player.ExitCode) { throw "Preview exit $($player.ExitCode). See $log" }
    } finally {
        if ($player) {
            if (!$player.HasExited) { $player.Kill(); $player.WaitForExit() }
            $player.Dispose()
        }
        $form.Dispose()
    }
    $lines = Get-Content -LiteralPath $log
    if ($lines -match 'QA failed|Exception:|Shader error|Shader Unsupported|Invalid pass|Assertion failed') {
        throw "Preview failed. See $log"
    }
    $done = $lines -match '^QA mobile complete: [1-9]\d* assertions'
    if (!$done) { throw "Incomplete run. See $log" }
    $frames = 'title','settings','guide','teams','command','hidden','pause','presets','values','keypad','skills','archive','rank','radar','firepower'
    foreach ($frame in $frames) {
        $image = Get-Item -LiteralPath "$root/Captures/$prefix-$frame.png"
        if ($image.LastWriteTimeUtc -lt $started -or !($lines -match "^QA mobile $frame \w+ ${Width}x${Height}$")) {
            throw "Missing or incorrectly sized capture. See $log"
        }
    }
    $insets = if ($Cutout) { @{ Left = 80; Top = 14; Right = 16; Bottom = 28 } } else { @{} }
    & "$PSScriptRoot/radar.ps1" -File "$root/Captures/$prefix-radar.png" @insets
    "PASS $prefix ${Width}x${Height} / $done / $($frames.Count) frames"
}

$previous = [StarTide.PreviewWindow]::SetThreadDpiAwarenessContext([IntPtr](-4))
try {
    Invoke-StarTidePreview normal 1280 720
    Invoke-StarTidePreview wide 1600 720
    Invoke-StarTidePreview notch 1640 720 -Cutout
    Invoke-StarTidePreview compact 1024 768
} finally {
    if ($previous -ne [IntPtr]::Zero) { [void][StarTide.PreviewWindow]::SetThreadDpiAwarenessContext($previous) }
}
