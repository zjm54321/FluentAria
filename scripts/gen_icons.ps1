$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$iconDir = Join-Path $root 'src\FluentAria.App\Assets\AppIcon'
New-Item -ItemType Directory -Force -Path $iconDir | Out-Null

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$Width, [float]$Height, [float]$Radius)
    $d = [Math]::Min($Radius * 2.0, [Math]::Min($Width, $Height))
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-MasterIcon {
    $sz = 1024
    $bmp = [System.Drawing.Bitmap]::new($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Windows 11 smooth squircle base
    [float]$pad = 64
    [float]$w = $sz - 2 * $pad
    [float]$radius = 200
    $squircle = New-RoundedRectPath -X $pad -Y $pad -Width $w -Height $w -Radius $radius

    # Rich Fluent Azure gradient (#1890FF -> #005FB8)
    $bgBrush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.PointF]::new($pad, $pad),
        [System.Drawing.PointF]::new($pad + $w, $pad + $w),
        [System.Drawing.Color]::FromArgb(255, 24, 144, 255),
        [System.Drawing.Color]::FromArgb(255, 0, 95, 184)
    )
    $g.FillPath($bgBrush, $squircle)

    # Soft radial highlight clipped to squircle (seamless, no horizontal band)
    $g.SetClip($squircle)
    $glowPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $glowPath.AddEllipse($pad - $w * 0.15, $pad - $w * 0.35, $w * 1.3, $w * 1.1)
    $sheenBrush = [System.Drawing.Drawing2D.PathGradientBrush]::new($glowPath)
    $sheenBrush.CenterColor = [System.Drawing.Color]::FromArgb(52, 255, 255, 255)
    $sheenBrush.SurroundColors = [System.Drawing.Color[]]@([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
    $g.FillPath($sheenBrush, $glowPath)
    $glowPath.Dispose()
    $g.ResetClip()

    # Subtle top-edge highlight rim
    $rimPen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(64, 255, 255, 255), 4.0)
    $rimPath = New-RoundedRectPath -X ($pad + 2) -Y ($pad + 2) -Width ($w - 4) -Height ($w - 4) -Radius ($radius - 2)
    $g.DrawPath($rimPen, $rimPath)

    # Soft shadow under glyph for subtle depth
    [float]$cx = $sz * 0.5
    [float]$shadowOffset = 14
    $shadowPen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(45, 0, 32, 74), 84.0)
    $shadowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $shadowPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $shadowPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $g.DrawLine($shadowPen, $cx, [float](258 + $shadowOffset), $cx, [float](604 + $shadowOffset))
    $shadowChevron = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float]338, [float](458 + $shadowOffset)),
        [System.Drawing.PointF]::new($cx, [float](614 + $shadowOffset)),
        [System.Drawing.PointF]::new([float]686, [float](458 + $shadowOffset))
    )
    $g.DrawLines($shadowPen, $shadowChevron)
    $shadowTray = New-RoundedRectPath -X 290 -Y (716 + $shadowOffset) -Width 444 -Height 64 -Radius 32
    $shadowTrayBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(45, 0, 32, 74))
    $g.FillPath($shadowTrayBrush, $shadowTray)

    # Crisp centered white download arrow + sleek rounded tray bar
    $glyphPen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, 84.0)
    $glyphPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $glyphPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $glyphPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $g.DrawLine($glyphPen, $cx, [float]258, $cx, [float]604)
    $chevron = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float]338, [float]458),
        [System.Drawing.PointF]::new($cx, [float]614),
        [System.Drawing.PointF]::new([float]686, [float]458)
    )
    $g.DrawLines($glyphPen, $chevron)

    $trayPath = New-RoundedRectPath -X 290 -Y 716 -Width 444 -Height 64 -Radius 32
    $trayBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(245, 255, 255, 255))
    $g.FillPath($trayBrush, $trayPath)

    $trayBrush.Dispose(); $trayPath.Dispose()
    $glyphPen.Dispose()
    $shadowTrayBrush.Dispose(); $shadowTray.Dispose(); $shadowPen.Dispose()
    $rimPen.Dispose(); $rimPath.Dispose()
    $sheenBrush.Dispose(); $bgBrush.Dispose(); $squircle.Dispose()
    $g.Dispose()
    return $bmp
}

function Resize-IconBitmap {
    param([System.Drawing.Bitmap]$Master, [int]$Size)
    $dst = [System.Drawing.Bitmap]::new($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($Master, 0, 0, $Size, $Size)
    $g.Dispose()
    return $dst
}

function New-CenteredIconBitmap {
    param([System.Drawing.Bitmap]$Master, [int]$Width, [int]$Height, [double]$IconHeightRatio)
    $dst = [System.Drawing.Bitmap]::new($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        $size = [int][Math]::Round($Height * $IconHeightRatio)
        $x = [int][Math]::Round(($Width - $size) / 2.0)
        $y = [int][Math]::Round(($Height - $size) / 2.0)
        $g.DrawImage($Master, $x, $y, $size, $size)
    }
    finally {
        $g.Dispose()
    }
    return $dst
}

$master = New-MasterIcon
try {
    $b48 = Resize-IconBitmap -Master $master -Size 48
    $b48.Save((Join-Path $iconDir 'app-48.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $b48.Dispose()

    $b256 = Resize-IconBitmap -Master $master -Size 256
    $b256.Save((Join-Path $iconDir 'app-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $b256.Dispose()

    $squareAssets = [ordered]@{
        'StoreLogo.png' = 50
        'StoreLogo.scale-200.png' = 100
        'Square44x44Logo.png' = 44
        'Square44x44Logo.scale-200.png' = 88
        'Square44x44Logo.targetsize-24_altform-unplated.png' = 24
        'Square44x44Logo.targetsize-48_altform-unplated.png' = 48
        'Square44x44Logo.targetsize-256_altform-unplated.png' = 256
        'Square150x150Logo.png' = 150
        'Square150x150Logo.scale-200.png' = 300
        'SmallTile.png' = 71
        'SmallTile.scale-200.png' = 142
        'LargeTile.png' = 310
        'LargeTile.scale-200.png' = 620
    }
    foreach ($asset in $squareAssets.GetEnumerator()) {
        $bitmap = Resize-IconBitmap -Master $master -Size $asset.Value
        try {
            $bitmap.Save((Join-Path $iconDir $asset.Key), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $bitmap.Dispose()
        }
    }

    $wideAssets = @(
        @{ Name = 'Wide310x150Logo.png'; Width = 310; Height = 150; Ratio = 0.60 }
        @{ Name = 'Wide310x150Logo.scale-200.png'; Width = 620; Height = 300; Ratio = 0.60 }
        @{ Name = 'SplashScreen.png'; Width = 620; Height = 300; Ratio = 0.45 }
        @{ Name = 'SplashScreen.scale-200.png'; Width = 1240; Height = 600; Ratio = 0.45 }
    )
    foreach ($asset in $wideAssets) {
        $bitmap = New-CenteredIconBitmap -Master $master -Width $asset.Width -Height $asset.Height -IconHeightRatio $asset.Ratio
        try {
            $bitmap.Save((Join-Path $iconDir $asset.Name), [System.Drawing.Imaging.ImageFormat]::Png)
        }
        finally {
            $bitmap.Dispose()
        }
    }

    $sizes = @(16, 20, 24, 32, 48, 256)
    $entries = [System.Collections.Generic.List[object]]::new()
    foreach ($s in $sizes) {
        $b = Resize-IconBitmap -Master $master -Size $s
        $ms = [System.IO.MemoryStream]::new()
        $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $entries.Add(@{ Size = $s; Bytes = $ms.ToArray() })
        $ms.Dispose()
        $b.Dispose()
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
}
finally {
    $master.Dispose()
}

Write-Host "Generated polished Windows 11 Fluent app.ico, app-48.png, app-256.png and all MSIX visual assets in $iconDir"
