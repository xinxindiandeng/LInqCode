param(
    [string]$OutputDirectory = "src/LinqCode.UI/Assets"
)

Add-Type -AssemblyName System.Drawing

$size = 1024
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

$rect = New-Object System.Drawing.Rectangle 24, 24, 976, 976
$radius = 210
$diameter = $radius * 2
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddArc($rect.X, $rect.Y, $diameter, $diameter, 180, 90)
$path.AddArc($rect.Right - $diameter, $rect.Y, $diameter, $diameter, 270, 90)
$path.AddArc($rect.Right - $diameter, $rect.Bottom - $diameter, $diameter, $diameter, 0, 90)
$path.AddArc($rect.X, $rect.Bottom - $diameter, $diameter, $diameter, 90, 90)
$path.CloseFigure()

$gradient = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $rect,
    [System.Drawing.Color]::FromArgb(255, 37, 99, 235),
    [System.Drawing.Color]::FromArgb(255, 109, 74, 255),
    45.0)
$g.FillPath($gradient, $path)

$white = [System.Drawing.Brushes]::White
$separator = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 76, 86, 235))
$dbTop = New-Object System.Drawing.Rectangle 470, 300, 390, 170
$dbBody = New-Object System.Drawing.Rectangle 470, 385, 390, 260
$dbBottom = New-Object System.Drawing.Rectangle 470, 560, 390, 170
$g.FillEllipse($white, $dbTop)
$g.FillRectangle($white, $dbBody)
$g.FillEllipse($white, $dbBottom)

$separatorPen = New-Object System.Drawing.Pen $separator.Color, 22
$separatorPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$separatorPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($separatorPen, (New-Object System.Drawing.Rectangle 470, 430, 390, 130), 8, 164)
$g.DrawArc($separatorPen, (New-Object System.Drawing.Rectangle 470, 520, 390, 130), 8, 164)

$chevronPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 72
$chevronPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$chevronPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$chevronPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
$chevronPoints = [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF 370, 420),
    (New-Object System.Drawing.PointF 235, 512),
    (New-Object System.Drawing.PointF 370, 604))
$g.DrawLines($chevronPen, $chevronPoints)

$output = Join-Path (Get-Location) $OutputDirectory
New-Item -ItemType Directory -Force -Path $output | Out-Null
$pngPath = Join-Path $output "app-icon.png"
$bmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)

# 多尺寸 ICO：每个尺寸单独 PNG 编码后写入 ICO 容器（Vista+ 支持 PNG 条目）。
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$entries = @()
foreach ($s in $sizes) {
    $scaled = New-Object System.Drawing.Bitmap $s, $s
    $sg = [System.Drawing.Graphics]::FromImage($scaled)
    $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $sg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $sg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $sg.DrawImage($bmp, (New-Object System.Drawing.Rectangle 0, 0, $s, $s))
    $sg.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $scaled.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $entries += [pscustomobject]@{ Size = $s; Bytes = $ms.ToArray() }
    $ms.Dispose()
    $scaled.Dispose()
}

$icoPath = Join-Path $output "app.ico"
$stream = [System.IO.File]::Create($icoPath)
$writer = New-Object System.IO.BinaryWriter $stream
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($entry in $entries) {
    $dimension = if ($entry.Size -ge 256) { 0 } else { $entry.Size }
    $writer.Write([byte]$dimension)
    $writer.Write([byte]$dimension)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$entry.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $entry.Bytes.Length
}
foreach ($entry in $entries) {
    $writer.Write($entry.Bytes)
}
$writer.Flush()
$writer.Dispose()
$stream.Dispose()

$g.Dispose()
$bmp.Dispose()
$gradient.Dispose()
$separator.Dispose()
$separatorPen.Dispose()
$chevronPen.Dispose()
$path.Dispose()

Write-Output "Wrote $pngPath and $icoPath"
