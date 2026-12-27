# Check a fully visible results page. Title text and the five
# vertex dots can be present even when the radar polygons never rendered.
param(
    [Parameter(Mandatory)][string]$File,
    [ValidateRange(0,3)][int[]]$Teams = @(0,1,2,3),
    [int]$Left = 0, [int]$Top = 0, [int]$Right = 0, [int]$Bottom = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $File).Path)
try {
    $width = $image.Width - $Left - $Right
    $height = $image.Height - $Top - $Bottom
    $scale = [Math]::Min($width / 852, $height / 480)
    $ox = $Left + ($width - 852 * $scale) / 2
    $oy = $Top + ($height - 480 * $scale) / 2
    $counts = foreach ($team in $Teams) {
        $tinted = 0
        # The minimum radius is 7.7 canvas units. A 7x7 patch around the
        # centre falls inside even an empty team's polygon, clear of its dots.
        foreach ($dy in -3..3) {
            foreach ($dx in -3..3) {
                $x = [int][Math]::Floor($ox + (114 + 208 * $team + $dx) * $scale)
                $y = [int][Math]::Floor($oy + (247 + $dy) * $scale)
                $p = $image.GetPixel($x, $y)
                $match = switch ($team) {
                    0 { $p.R -gt $p.G + 18 }
                    1 { $p.G -gt $p.R + 18 }
                    2 { $p.B -gt $p.R + 24 }
                    3 { $p.R -gt $p.B + 16 -and $p.G -gt $p.B + 8 }
                }
                if ($match) { $tinted++ }
            }
        }
        if ($tinted -lt 35) { throw "Missing radar fill for team $team ($tinted/49 pixels) in $File" }
        $tinted
    }
    "PASS radar fill ($($counts -join ', ') of 49 pixels per team)"
} finally { $image.Dispose() }
