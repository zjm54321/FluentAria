Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$iconDir = Join-Path $root 'src\FluentAria.App\Assets\AppIcon'
New-Item -ItemType Directory -Force -Path $iconDir | Out-Null

function Draw-FluentAriaBitmap {
    param([int]$sz)
    $bmp = [System.Drawing.Bitmap]::new($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    [float]$pad = $sz * 0.06
    [float]$w = $sz - 2 * $pad
    [float]$r = $sz * 0.24
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($pad, $pad, $r, $r, 180, 90)
    $path.AddArc($pad + $w - $r, $pad, $r, $r, 270, 90)
    $path.AddArc($pad + $w - $r, $pad + $w - $r, $r, $r, 0, 90)
    $path.AddArc($pad, $pad + $w - $r, $r, $r, 90, 90)
    $path.CloseFigure()

    $p1 = [System.Drawing.PointF]::new($pad, $pad)
    $p2 = [System.Drawing.PointF]::new($pad + $w, $pad + $w)
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        $p1, $p2,
        [System.Drawing.Color]::FromArgb(255, 98, 205, 255),
        [System.Drawing.Color]::FromArgb(255, 0, 95, 184))
    $g.FillPath($brush, $path)

    [float]$penW = [Math]::Max(1.5, $sz * 0.095)
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, $penW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    [float]$cx = $sz * 0.5
    $g.DrawLine($pen, $cx, [float]($sz * 0.25), $cx, [float]($sz * 0.62))
    $pts = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float]($sz * 0.33), [float]($sz * 0.48)),
        [System.Drawing.PointF]::new($cx, [float]($sz * 0.64)),
        [System.Drawing.PointF]::new([float]($sz * 0.67), [float]($sz * 0.48))
    )
    $g.DrawLines($pen, $pts)
    $g.DrawLine($pen, [float]($sz * 0.28), [float]($sz * 0.76), [float]($sz * 0.72), [float]($sz * 0.76))

    $pen.Dispose(); $brush.Dispose(); $path.Dispose(); $g.Dispose()
    return $bmp
}

$b48 = Draw-FluentAriaBitmap 48
$b48.Save((Join-Path $iconDir 'app-48.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$b48.Dispose()

$b256 = Draw-FluentAriaBitmap 256
$b256.Save((Join-Path $iconDir 'app-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$b256.Dispose()

$sizes = @(16, 20, 24, 32, 48, 256)
$entries = [System.Collections.Generic.List[object]]::new()
foreach ($s in $sizes) {
    $b = Draw-FluentAriaBitmap $s
    $ms = [System.IO.MemoryStream]::new()
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $entries.Add(@{ Size = $s; Bytes = $ms.ToArray() })
    $ms.Dispose(); $b.Dispose()
}

$icoStream = [System.IO.File]::Create((Join-Path $iconDir 'app.ico'))
$bw = [System.IO.BinaryWriter]::new($icoStream)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $sz = [int]$e.Size; $bytes = [byte[]]$e.Bytes
    $bw.Write([byte]($sz -ge 256 ? 0 : $sz))
    $bw.Write([byte]($sz -ge 256 ? 0 : $sz))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$bytes.Length); $bw.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($e in $entries) { $bw.Write([byte[]]$e.Bytes) }
$bw.Dispose(); $icoStream.Dispose()
Write-Host "Generated app.ico, app-48.png, app-256.png"
