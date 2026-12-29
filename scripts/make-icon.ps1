# Generates Assets\app.ico (rainbow ring on a dark disc). Run once; the .ico is committed.
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$out = Join-Path $PSScriptRoot '..\Assets\app.ico'
$stops = @('#EF4444', '#F97316', '#FBBF24', '#22C55E', '#06B6D4', '#6366F1', '#A855F7', '#EC4899')

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $pad = $s * 0.04
    $disc = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#16161C'))
    $g.FillEllipse($disc, $pad, $pad, $s - 2 * $pad, $s - 2 * $pad)
    $pw = [Math]::Max(2.0, $s * 0.16)
    $r = $s * 0.5 - $pad - $pw * 0.5 - $s * 0.04
    $n = $stops.Count
    for ($i = 0; $i -lt $n; $i++) {
        $pen = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml($stops[$i])), $pw
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawArc($pen, $s / 2 - $r, $s / 2 - $r, 2 * $r, 2 * $r, (360.0 / $n) * $i - 90 + 3, (360.0 / $n) - 6)
        $pen.Dispose()
    }
    $dot = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#F8FAFC'))
    $dr = $s * 0.12
    $g.FillEllipse($dot, $s / 2 - $dr, $s / 2 - $dr, 2 * $dr, 2 * $dr)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$frames = foreach ($s in $sizes) { , (New-Frame $s) }
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $w.Write($d) }
$w.Dispose(); $fs.Dispose()
"Wrote $out ($((Get-Item $out).Length) bytes)"
