#requires -Version 7.4
# PowerShell 7.4+ preserves the PNG bytes from adb exec-out.
# This is a device test for the existing 2400x1080 Pixel 6 compatibility
# fixture. It never starts a virtual machine, wipes data or changes settings.
param(
    [ValidatePattern('^emulator-\d+$')][string]$Serial = 'emulator-5554',
    [ValidatePattern('^[A-Za-z0-9_-]+$')][string]$Tag = 'device',
    [string]$Adb = "$env:LOCALAPPDATA/Android/Sdk/platform-tools/adb.exe",
    [ValidateRange(1,5)][int]$ResumeCycles = 1,
    [switch]$Commander,
    [switch]$ExitGame,
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$captures = Join-Path $root 'Captures'
$app = 'com.starcurrent.startide'
$activity = "$app/com.unity3d.player.UnityPlayerActivity"
Add-Type -AssemblyName System.Drawing

function Invoke-StarTideAdb {
    & $Adb -s $Serial @args
    if ($LASTEXITCODE) { throw "ADB failed on $Serial ($LASTEXITCODE)" }
}

function Get-StarTideFocus {
    Invoke-StarTideAdb shell 'dumpsys window displays | grep mCurrentFocus || true'
}

function Assert-StarTideFocus {
    if ((Get-StarTideFocus) -notlike "*$activity*") { throw "Game is not focused. No input sent." }
}

function Test-StarTideGold($Pixel) {
    return $Pixel.R -gt 195 -and $Pixel.G -gt 130 -and $Pixel.R -gt $Pixel.B + 55
}

function Wait-StarTideScreen([string]$Name, [string]$State) {
    $file = Join-Path $captures "$Tag-$Name.png"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt 55) {
        Start-Sleep -Milliseconds 750
        $focus = Get-StarTideFocus
        if ($focus -like '*ImmersiveModeConfirmation*') {
            throw 'Confirm the Android full-screen hint on the emulator, then rerun the test.'
        }
        if ($focus -notlike "*$activity*") { continue }
        & $Adb -s $Serial exec-out screencap -p > $file
        if ($LASTEXITCODE) { throw "Capture failed on $Serial" }
        $shot = [Drawing.Bitmap]::new($file)
        try {
            if ($shot.Width -ne 2400 -or $shot.Height -ne 1080) { continue }
            if ($State -eq 'title') {
                if (!(Test-StarTideGold $shot.GetPixel(500,400))) { continue }
            } elseif ($State -eq 'confirm') {
                if (!(Test-StarTideGold $shot.GetPixel(1395,665)) -or
                    !(Test-StarTideGold $shot.GetPixel(1563,656))) { continue }
            } elseif ($State -eq 'teams') {
                $red = $shot.GetPixel(892,509)
                $green = $shot.GetPixel(1145,509)
                $blue = $shot.GetPixel(1398,509)
                if ($red.R -lt $red.G + 25 -or $green.G -lt $green.R + 25 -or $blue.B -lt $blue.R + 25) { continue }
            } elseif ($State -eq 'locked') {
                # The gold brackets pulse slightly. Verify all four corners
                # of the red turret, not just the static red shield.
                $corners = 0
                foreach ($x in 1287,1433) {
                    foreach ($y in 67,213) {
                        $gold = 0
                        foreach ($px in ($x-15)..($x+15)) {
                            foreach ($py in ($y-15)..($y+15)) {
                                $p = $shot.GetPixel($px,$py)
                                if ($p.R -gt 190 -and $p.G -gt 130 -and
                                    $p.R -gt $p.B + 60 -and $p.G -gt $p.B + 40) { $gold++ }
                            }
                        }
                        if ($gold -ge 20) { $corners++ }
                    }
                }
                if ($corners -lt 4) { continue }
            } elseif ($State -eq 'pause') {
                if (!(Test-StarTideGold $shot.GetPixel(1045,392))) { continue }
            } elseif ($State -eq 'match') {
                # Two launcher rims prove the battle actually opened. The
                # trails alone can look alive while the whole sky is missing.
                $red = $shot.GetPixel(1360,252)
                $blue = $shot.GetPixel(1360,830)
                if ($red.R -lt $red.B + 50 -or $blue.B -lt $blue.R + 50) { continue }
                $dark = 0
                $count = 0
                $same = 0
                $pairs = 0
                for ($y=220; $y -lt 885; $y+=8) {
                    for ($x=1270; $x -lt 2240; $x+=8) {
                        $c = $shot.GetPixel($x,$y)
                        if ($c.R + $c.G + $c.B -lt 6) { $dark++ }
                        $count++
                        # A clamped Y coordinate can smear a single row over
                        # the entire board, despite having non-black pixels.
                        if ($y -ge 300) {
                            $d = $shot.GetPixel($x,$y-80)
                            $delta = [Math]::Abs($c.R-$d.R) + [Math]::Abs($c.G-$d.G) + [Math]::Abs($c.B-$d.B)
                            if ($delta -lt 9) { $same++ }
                            $pairs++
                        }
                    }
                }
                if ($dark -gt $count * .15) { throw "Black arena ($dark/$count samples). See $file" }
                if ($same -gt $pairs * .65) { throw "Repeated rows ($same/$pairs pairs). See $file" }
                "Arena black samples $dark/$count, repeated samples $same/$pairs"
            }
            "PASS $Name ($file)"
            return
        } finally { $shot.Dispose() }
    }
    throw "Timed out waiting for $State. See $file"
}

$device = (Invoke-StarTideAdb emu avd name | Select-Object -First 1).Trim()
if ($device -ne 'StarTide_API35_Compat') { throw "Unexpected AVD $device" }
if ((Invoke-StarTideAdb shell getprop sys.boot_completed) -ne '1') { throw 'Android has not finished starting' }
if (Invoke-StarTideAdb shell "pidof $app || true") { throw 'Close the game before this cold-start test.' }
if ($Install) {
    $apk = "$root/Builds/Android/StarTide.apk"
    & "$PSScriptRoot/check-apk.ps1" -Apk $apk
    Invoke-StarTideAdb install -r $apk
    $installed = (Invoke-StarTideAdb shell pm path $app | Out-String).Trim()
    if ($installed -notmatch '^package:(/data/app/[a-zA-Z0-9/~_.+=-]+/base\.apk)$') {
        throw 'Expected one installed base APK.'
    }
    $remote = (Invoke-StarTideAdb shell sha256sum $Matches[1] | Out-String).Trim()
    $expected = (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash
    if (($remote -split '\s+')[0] -ne $expected) { throw 'Installed APK hash mismatch' }
    "PASS installed APK matches local file"
}
[void][IO.Directory]::CreateDirectory($captures)
Invoke-StarTideAdb shell am start -W -n $activity
Wait-StarTideScreen title title
$original = Invoke-StarTideAdb shell pidof $app
if ($original -notmatch '^\d+$') { throw 'Expected one game process' }
try {
    Assert-StarTideFocus
    if ($Commander) {
        Invoke-StarTideAdb shell input tap 674 400
        Wait-StarTideScreen teams teams
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input tap 1380 558
    } else {
        Invoke-StarTideAdb shell input tap 674 520
    }
    Wait-StarTideScreen battle match
    if ($Commander) {
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input tap 1360 140
        Wait-StarTideScreen locked locked
    }
    Assert-StarTideFocus
    Invoke-StarTideAdb shell input keyevent KEYCODE_BACK
    Wait-StarTideScreen back pause
    Assert-StarTideFocus
    Invoke-StarTideAdb shell input keyevent KEYCODE_BACK
    Wait-StarTideScreen continued match
    for ($cycle = 1; $cycle -le $ResumeCycles; ++$cycle) {
        $suffix = if ($cycle -eq 1) { '' } else { "-$cycle" }
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input keyevent KEYCODE_HOME
        Start-Sleep -Seconds 2
        if ((Get-StarTideFocus) -like "*$activity*") { throw 'Game did not leave foreground' }
        Invoke-StarTideAdb shell am start -W -n $activity
        Wait-StarTideScreen "restored$suffix" pause
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input keyevent KEYCODE_BACK
        Wait-StarTideScreen "after-restore$suffix" match
        if ((Invoke-StarTideAdb shell pidof $app) -ne $original) { throw "Game restarted on cycle $cycle" }
    }
    Assert-StarTideFocus
    Invoke-StarTideAdb shell input keyevent KEYCODE_BACK
    Wait-StarTideScreen paused-again pause
    if ((Invoke-StarTideAdb shell pidof $app) -ne $original) { throw 'Game process changed during test' }
    "PASS pause/resume on $device, $ResumeCycles cycles, PID $original"
    if ($ExitGame) {
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input tap 1264 788
        Wait-StarTideScreen leave confirm
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input tap 1040 664
        Wait-StarTideScreen home title
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input keyevent KEYCODE_BACK
        Wait-StarTideScreen quit confirm
        Assert-StarTideFocus
        Invoke-StarTideAdb shell input tap 1040 664
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while (Invoke-StarTideAdb shell "pidof $app || true") {
            if ($timer.Elapsed.TotalSeconds -gt 15) { throw 'Player did not quit' }
            Start-Sleep -Milliseconds 400
        }
        "PASS in-game exit, PID $original"
    }
} finally {
    Invoke-StarTideAdb logcat -d "--pid=$original" -v threadtime > "$PSScriptRoot/$Tag-player.log"
}
foreach ($entry in (Get-Content -LiteralPath "$PSScriptRoot/$Tag-player.log")) {
    if ($entry -match 'FATAL EXCEPTION|Fatal signal \d+|Scripting proxy object was destroyed|[EF] Unity\s*: .*(Exception:|Shader error|failed to compile)') {
        # Unity probes Google Play's optional delivery API even when all
        # assets are inside this standalone APK. Keep the original log.
        if ($entry -like '*java.lang.ClassNotFoundException: Didn''t find class "com.google.android.play.core.assetpacks.AssetPackManager"*') {
            Write-Warning 'Google Play AssetPackManager unavailable. This APK uses bundled assets.'
        } else {
            throw "Runtime error in $Tag-player.log"
        }
    }
}
