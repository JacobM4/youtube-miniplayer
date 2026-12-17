# Draws app.ico: a glossy floating player card over a glass screen.
# Small sizes get a simpler drawing so they stay crisp in the tray.
param([string]$Path = (Join-Path $PSScriptRoot 'app.ico'), [string]$Preview)
Add-Type -AssemblyName System.Drawing

function New-Round([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    , $p
}
function Get-Color([int]$a, [string]$hex) { [Drawing.Color]::FromArgb($a, [Drawing.ColorTranslator]::FromHtml($hex)) }

function Add-Card($g, $x, $y, $w, $h, $r) {
    $box = New-Object Drawing.RectangleF ($x - 1), ($y - 1), ($w + 2), ($h + 2)
    $brush = New-Object Drawing.Drawing2D.LinearGradientBrush $box, (Get-Color 255 '#FF6A3D'), (Get-Color 255 '#7B2FF7'), 45
    $blend = New-Object Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = (Get-Color 255 '#FF6A3D'), (Get-Color 255 '#F72C6B'), (Get-Color 255 '#7B2FF7')
    $blend.Positions = [single[]](0, 0.48, 1)
    $brush.InterpolationColors = $blend
    $g.FillPath($brush, (New-Round $x $y $w $h $r))
}
function Add-Play($g, $cx, $cy, $s) {
    # A filled triangle with a round-joined outline gives soft corners.
    $pts = [Drawing.PointF[]]@((New-Object Drawing.PointF ($cx - 0.36 * $s), ($cy - 0.46 * $s)),
        (New-Object Drawing.PointF ($cx - 0.36 * $s), ($cy + 0.46 * $s)), (New-Object Drawing.PointF ($cx + 0.48 * $s), $cy))
    $pen = New-Object Drawing.Pen ([Drawing.Color]::White), ([single]($s * 0.26))
    $pen.LineJoin = 'Round'
    $g.DrawPolygon($pen, $pts); $g.FillPolygon([Drawing.Brushes]::White, $pts)
}

function New-Picture([int]$size) {
    $big = New-Object Drawing.Bitmap 1024, 1024
    $g = [Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform(4, 4)
    if ($size -le 24) {
        Add-Card $g 8 8 240 240 62
        Add-Play $g 128 128 112
    } else {
        # Glass screen behind
        $back = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 20), (New-Object Drawing.Point 0, 190), (Get-Color 255 '#3A3F55'), (Get-Color 255 '#171925')
        $screen = New-Round 4 22 200 160 36
        $g.FillPath($back, $screen)
        $g.DrawPath((New-Object Drawing.Pen (Get-Color 90 '#FFFFFF'), 3), (New-Round 5.5 23.5 197 157 34.5))
        # Soft shadow, then the floating card
        for ($i = 14; $i -gt 0; $i--) {
            $g.FillPath((New-Object Drawing.SolidBrush (Get-Color 9 '#000000')), (New-Round (52 - $i) (88 - $i + 4) (184 + 2 * $i) (144 + 2 * $i) (38 + $i)))
        }
        Add-Card $g 52 86 184 144 38
        $card = New-Round 52 86 184 144 38
        $g.SetClip($card)
        $sheen = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 85), (New-Object Drawing.Point 0, 160), (Get-Color 85 '#FFFFFF'), (Get-Color 0 '#FFFFFF')
        $g.FillRectangle($sheen, 52, 86, 184, 73)
        $g.ResetClip()
        $g.DrawPath((New-Object Drawing.Pen (Get-Color 80 '#FFFFFF'), 2.5), (New-Round 53.25 87.25 181.5 141.5 36.75))
        Add-Play $g 144 158 60
    }
    $g.Dispose()
    $out = New-Object Drawing.Bitmap $size, $size
    $o = [Drawing.Graphics]::FromImage($out)
    $o.InterpolationMode = 'HighQualityBicubic'; $o.PixelOffsetMode = 'HighQuality'
    # Halve repeatedly so small sizes do not alias.
    $cur = $big
    while ($cur.Width -ge 2 * $size -and $cur.Width -gt 32) {
        $half = New-Object Drawing.Bitmap ([int]($cur.Width / 2)), ([int]($cur.Height / 2))
        $hg = [Drawing.Graphics]::FromImage($half)
        $hg.InterpolationMode = 'HighQualityBilinear'; $hg.PixelOffsetMode = 'HighQuality'
        $hg.DrawImage($cur, 0, 0, $half.Width, $half.Height); $hg.Dispose()
        $cur = $half
    }
    $o.DrawImage($cur, 0, 0, $size, $size); $o.Dispose()
    , $out
}

# Uncompressed icon image: header, pixels bottom-up, then an empty transparency mask.
function Get-Dib($bmp) {
    $n = $bmp.Width
    $m = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $m
    $w.Write([int]40); $w.Write([int]$n); $w.Write([int](2 * $n)); $w.Write([int16]1); $w.Write([int16]32)
    foreach ($zero in 1..6) { $w.Write([int]0) }
    $data = $bmp.LockBits((New-Object Drawing.Rectangle 0, 0, $n, $n), 'ReadOnly', 'Format32bppArgb')
    $row = New-Object byte[] (4 * $n)
    for ($y = $n - 1; $y -ge 0; $y--) {
        [Runtime.InteropServices.Marshal]::Copy([IntPtr]($data.Scan0.ToInt64() + $y * $data.Stride), $row, 0, $row.Length)
        $w.Write($row)
    }
    $bmp.UnlockBits($data)
    $w.Write((New-Object byte[] ([int][Math]::Ceiling($n / 32) * 4 * $n)))
    , $m.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pictures = @{}
$images = foreach ($s in $sizes) {
    $pictures[$s] = New-Picture $s
    # Windows Forms can only read uncompressed images; just the 256px one is PNG, to save space.
    if ($s -lt 256) { , (Get-Dib $pictures[$s]); continue }
    $m = New-Object IO.MemoryStream
    $pictures[$s].Save($m, [Drawing.Imaging.ImageFormat]::Png)
    , $m.ToArray()
}
$ms = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $b = [byte]($sizes[$i] % 256)
    $w.Write($b); $w.Write($b); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
[IO.File]::WriteAllBytes($Path, $ms.ToArray())

if ($Preview) {
    $sheet = New-Object Drawing.Bitmap 900, 600
    $g = [Drawing.Graphics]::FromImage($sheet)
    $g.Clear([Drawing.Color]::FromArgb(243, 243, 243))
    $g.FillRectangle((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(28, 28, 28))), 0, 300, 900, 300)
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    foreach ($y in 20, 320) {
        $g.DrawImage($pictures[256], 20, $y, 256, 256)
        $g.DrawImage($pictures[48], 310, $y, 48, 48); $g.DrawImage($pictures[32], 380, $y, 32, 32)
        $g.DrawImage($pictures[24], 430, $y, 24, 24); $g.DrawImage($pictures[16], 470, $y, 16, 16)
        $g.DrawImage($pictures[16], 310, $y + 80, 160, 160); $g.DrawImage($pictures[24], 490, $y + 72, 168, 168); $g.DrawImage($pictures[32], 680, $y + 56, 192, 192)
    }
    $sheet.Save($Preview)
}
