# Draws Toastie's icons (a slice of toast cut corner to corner, a toastie cut in half) and writes them
# to src/Toastie/Assets as .ico files. Run: pwsh tools/make-icons.ps1
# The tile, edge, sizes and dimming match Brisket's and Chowder's make-icons.ps1.

Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\Toastie\Assets'
New-Item -ItemType Directory -Force $out, (Join-Path $PSScriptRoot '..\docs') | Out-Null

function New-RoundRect([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($r * 2)
    $p.AddArc([float]$x, [float]$y, $d, $d, 180, 90)
    $p.AddArc([float]($x + $w - $d), [float]$y, $d, $d, 270, 90)
    $p.AddArc([float]($x + $w - $d), [float]($y + $h - $d), $d, $d, 0, 90)
    $p.AddArc([float]$x, [float]($y + $h - $d), $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# The outline of a slice of bread: a squared-off bottom and a domed top that overhangs the sides a little.
function New-Slice([double]$x, [double]$y, [double]$s) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $w = $s * 0.80; $left = $x + ($s - $w) / 2; $right = $left + $w
    $top = $y + $s * 0.10; $bottom = $y + $s * 0.92
    $shoulder = $y + $s * 0.44     # where the crown meets the sides
    $inset = $s * 0.07             # the sides step in under the crown
    $r = $s * 0.08                 # bottom corner radius

    $p.StartFigure()
    $p.AddLine([float]($left + $inset), [float]$shoulder, [float]($left + $inset), [float]($bottom - $r))
    $p.AddArc([float]($left + $inset), [float]($bottom - 2 * $r), [float](2 * $r), [float](2 * $r), 180, -90)
    $p.AddLine([float]($left + $inset + $r), [float]$bottom, [float]($right - $inset - $r), [float]$bottom)
    $p.AddArc([float]($right - $inset - 2 * $r), [float]($bottom - 2 * $r), [float](2 * $r), [float](2 * $r), 90, -90)
    $p.AddLine([float]($right - $inset), [float]($bottom - $r), [float]($right - $inset), [float]$shoulder)
    # Crown: two lobes, like the top of a sandwich loaf.
    $p.AddBezier([float]($right - $inset), [float]$shoulder, [float]($right + $s * 0.04), [float]($shoulder - $s * 0.02),
                 [float]($right + $s * 0.03), [float]($top + $s * 0.02), [float]($x + $s * 0.68), [float]$top)
    $p.AddBezier([float]($x + $s * 0.68), [float]$top, [float]($x + $s * 0.60), [float]($top - $s * 0.01),
                 [float]($x + $s * 0.54), [float]($top + $s * 0.03), [float]($x + $s * 0.50), [float]($top + $s * 0.07))
    $p.AddBezier([float]($x + $s * 0.50), [float]($top + $s * 0.07), [float]($x + $s * 0.46), [float]($top + $s * 0.03),
                 [float]($x + $s * 0.40), [float]($top - $s * 0.01), [float]($x + $s * 0.32), [float]$top)
    $p.AddBezier([float]($x + $s * 0.32), [float]$top, [float]($left - $s * 0.03), [float]($top + $s * 0.02),
                 [float]($left - $s * 0.04), [float]($shoulder - $s * 0.02), [float]($left + $inset), [float]$shoulder)
    $p.CloseFigure()
    return $p
}

# Draws the glyph into $g inside the square ($x, $y, $s).
function Draw-Toast {
    param($g, [double]$x, [double]$y, [double]$s, [System.Drawing.Color]$Color, [bool]$Dim)
    if ($Dim) { $Color = [System.Drawing.Color]::FromArgb(115, $Color.R, $Color.G, $Color.B) }
    $brush = New-Object System.Drawing.SolidBrush $Color
    # Cut corner to corner (bottom-left to top-right), and the right half pulled away a little,
    # so it reads as a sandwich cut in half rather than a crossed-out one.
    $shift = [Math]::Max(1.0, $s * 0.05)
    $inner = $s * 0.86
    $ox = $x - $inner * 0.03; $oy = $y - $inner * 0.03
    $slice = New-Slice $ox $oy $inner

    $leftHalf = New-Object System.Drawing.Drawing2D.GraphicsPath
    $leftHalf.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ([float]($ox - $s)), ([float]($oy - $s))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 0.86)), ([float]($oy - $s))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 0.86)), ([float]($oy + $inner * 0.12))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 0.14)), ([float]($oy + $inner * 0.98))),
        (New-Object System.Drawing.PointF ([float]($ox - $s)), ([float]($oy + $inner * 2)))))
    $rightHalf = New-Object System.Drawing.Drawing2D.GraphicsPath
    $rightHalf.AddPolygon([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 0.86)), ([float]($oy + $inner * 0.12))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 2)), ([float]($oy - $s))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 2)), ([float]($oy + $inner * 2))),
        (New-Object System.Drawing.PointF ([float]($ox + $inner * 0.14)), ([float]($oy + $inner * 0.98)))))

    $state = $g.Save()
    $g.SetClip($leftHalf)
    $g.FillPath($brush, $slice)
    $g.Restore($state)

    $state = $g.Save()
    $g.TranslateTransform([float]($s * 0.075), [float](-$s * 0.035))
    $g.SetClip($rightHalf)
    $g.FillPath($brush, $slice)
    $g.Restore($state)
}

# While recording, the tray shows a stop square instead, so a click reads as "stop".
function Draw-Stop {
    param($g, [double]$x, [double]$y, [double]$s, [System.Drawing.Color]$Color)
    $brush = New-Object System.Drawing.SolidBrush $Color
    $side = $s * 0.62
    $g.FillPath($brush, (New-RoundRect ($x + ($s - $side) / 2) ($y + ($s - $side) / 2) $side $side ([Math]::Max(1, $s * 0.1))))
}

function New-Canvas([int]$Size) {
    $bmp = New-Object System.Drawing.Bitmap $Size, $Size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    return $bmp, $g
}

function New-TrayBitmap([int]$Size, [System.Drawing.Color]$Color, [bool]$Dim) {
    $bmp, $g = New-Canvas $Size
    Draw-Toast $g 0 0 $Size $Color $Dim
    $g.Dispose(); return $bmp
}

function New-StopBitmap([int]$Size, [System.Drawing.Color]$Color) {
    $bmp, $g = New-Canvas $Size
    Draw-Stop $g 0 0 $Size $Color
    $g.Dispose(); return $bmp
}

function New-AppBitmap([int]$Size) {
    $bmp, $g = New-Canvas $Size
    $s = [double]$Size
    $inset = [Math]::Max(0.5, $s * 0.03)
    $tile = New-RoundRect $inset $inset ($s - 2 * $inset) ($s - 2 * $inset) ($s * 0.115)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 14, 14))), $tile)
    $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 58, 58, 58)), ([float][Math]::Max(1, $s / 128))), $tile)
    $glyph, $gg = New-Canvas $Size
    Draw-Toast $gg ($s * 0.16) ($s * 0.15) ($s * 0.68) ([System.Drawing.Color]::FromArgb(255, 245, 245, 245)) $false
    $gg.Dispose()
    $g.DrawImage($glyph, 0, 0)
    $g.Dispose(); return $bmp
}

function Write-Ico([string]$Path, [System.Drawing.Bitmap[]]$Images) {
    $pngs = foreach ($img in $Images) { $ms = New-Object System.IO.MemoryStream; $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray() }
    $w = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($Path))
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$Images.Count)
    $offset = 6 + 16 * $Images.Count
    for ($i = 0; $i -lt $Images.Count; $i++) {
        $dim = $Images[$i].Width; $b = if ($dim -ge 256) { 0 } else { $dim }
        $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $w.Write([byte[]]$p) }
    $w.Close()
}

$white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
$black = [System.Drawing.Color]::FromArgb(255, 18, 18, 18)
$sizes = 16, 20, 24, 32, 40, 48
foreach ($v in @(@{ Name = 'white'; Color = $white }, @{ Name = 'black'; Color = $black })) {
    foreach ($state in 'on', 'off') {
        Write-Ico (Join-Path $out "tray-$($v.Name)-$state.ico") ($sizes | % { New-TrayBitmap $_ $v.Color ($state -eq 'off') })
    }
    Write-Ico (Join-Path $out "tray-$($v.Name)-stop.ico") ($sizes | % { New-StopBitmap $_ $v.Color })
}
Write-Ico (Join-Path $out 'toastie.ico') (16, 24, 32, 48, 64, 128, 256 | % { New-AppBitmap $_ })
(New-AppBitmap 256).Save((Join-Path $PSScriptRoot '..\docs\icon.png'))

$sheet = New-Object System.Drawing.Bitmap 360, 120
$sg = [System.Drawing.Graphics]::FromImage($sheet)
$sg.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 32))
$sg.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 238, 238, 238))), 180, 0, 180, 120)
$px = 10
foreach ($sz in 16, 24, 32) {
    $sg.DrawImage((New-TrayBitmap $sz $white $false), $px, 10); $sg.DrawImage((New-StopBitmap $sz $white), $px, 60)
    $sg.DrawImage((New-TrayBitmap $sz $black $false), $px + 180, 10); $sg.DrawImage((New-StopBitmap $sz $black), $px + 180, 60)
    $px += $sz + 14
}
$sg.DrawImage((New-AppBitmap 48), 120, 60)
$sg.DrawImage((New-AppBitmap 48), 300, 60)
$sheet.Save((Join-Path $env:TEMP 'toastie-icon-sheet.png'))
"done"
