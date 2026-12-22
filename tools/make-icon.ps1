Add-Type -AssemblyName System.Drawing

$outDir = Join-Path $PSScriptRoot "..\Assets"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$icoPath = Join-Path $outDir "app.ico"

function New-MasterBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [int]($size * 0.06)
    $r = [int]($size * 0.26)
    $rect = New-Object System.Drawing.Rectangle($pad, $pad, ($size - 2 * $pad), ($size - 2 * $pad))

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 76, 194, 255),
        [System.Drawing.Color]::FromArgb(255, 122, 92, 255),
        45.0)
    $g.FillPath($brush, $path)
    $brush.Dispose()

    # Clock face
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(240, 255, 255, 255), [float]([Math]::Max(1.4, $size * 0.045)))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $cx = $size / 2.0
    $cy = $size / 2.0
    $cr = $size * 0.235
    $g.DrawEllipse($pen, [float]($cx - $cr), [float]($cy - $cr), [float]($cr * 2), [float]($cr * 2))
    $g.DrawLine($pen, [float]$cx, [float]$cy, [float]$cx, [float]($cy - $cr * 0.58))
    $g.DrawLine($pen, [float]$cx, [float]$cy, [float]($cx + $cr * 0.46), [float]($cy + $cr * 0.12))
    $pen.Dispose()

    # Three widget dots along the bottom
    $dot = [Math]::Max(2.0, $size * 0.052)
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 255, 255, 255))
    for ($i = -1; $i -le 1; $i++) {
        $x = $cx + $i * $dot * 2.3 - $dot / 2
        $y = $size * 0.795
        $g.FillEllipse($dotBrush, [float]$x, [float]$y, [float]$dot, [float]$dot)
    }
    $dotBrush.Dispose()

    $g.Dispose()
    $path.Dispose()
    return $bmp
}

$master = New-MasterBitmap 256
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = @()

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($master, 0, 0, $s, $s)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += ,@($s, $ms.ToArray())
    $bmp.Dispose()
    $ms.Dispose()
}
$master.Dispose()

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$images.Count)

$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $size = $img[0]
    $data = $img[1]
    $bw.Write([Byte]($(if ($size -ge 256) { 0 } else { $size })))
    $bw.Write([Byte]($(if ($size -ge 256) { 0 } else { $size })))
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}

foreach ($img in $images) {
    $bw.Write($img[1])
}

$bw.Flush()
$bw.Close()
$fs.Close()

Write-Host "wrote $icoPath ($((Get-Item $icoPath).Length) bytes)"
