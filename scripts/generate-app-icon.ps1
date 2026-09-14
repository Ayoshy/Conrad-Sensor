param(
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\src\ConradSensor\Assets\ConradSensor.ico')
)

Add-Type -AssemblyName System.Drawing

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$frames = foreach ($size in $sizes) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $scale = $size / 64.0

        $tilePath = [System.Drawing.Drawing2D.GraphicsPath]::new()
        try {
            $radius = 14 * $scale
            $rect = [System.Drawing.RectangleF]::new(2 * $scale, 2 * $scale, 60 * $scale, 60 * $scale)
            $diameter = 2 * $radius
            $tilePath.AddArc($rect.Left, $rect.Top, $diameter, $diameter, 180, 90)
            $tilePath.AddArc($rect.Right - $diameter, $rect.Top, $diameter, $diameter, 270, 90)
            $tilePath.AddArc($rect.Right - $diameter, $rect.Bottom - $diameter, $diameter, $diameter, 0, 90)
            $tilePath.AddArc($rect.Left, $rect.Bottom - $diameter, $diameter, $diameter, 90, 90)
            $tilePath.CloseFigure()
            $tileBrush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
                $rect,
                [System.Drawing.Color]::FromArgb(255, 15, 24, 34),
                [System.Drawing.Color]::FromArgb(255, 23, 43, 55),
                45.0)
            try { $graphics.FillPath($tileBrush, $tilePath) } finally { $tileBrush.Dispose() }
        }
        finally { $tilePath.Dispose() }

        $cyan = [System.Drawing.Color]::FromArgb(255, 91, 200, 255)
        $coral = [System.Drawing.Color]::FromArgb(255, 255, 111, 97)
        $white = [System.Drawing.Color]::FromArgb(255, 235, 244, 248)
        $line = [Math]::Max(1.4, 4.2 * $scale)

        $wavePen = [System.Drawing.Pen]::new($cyan, $line)
        $wavePen.StartCap = $wavePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        try {
            $graphics.DrawArc($wavePen, 8 * $scale, 17 * $scale, 20 * $scale, 30 * $scale, 110, 140)
            $graphics.DrawArc($wavePen, 36 * $scale, 17 * $scale, 20 * $scale, 30 * $scale, -70, 140)
        }
        finally { $wavePen.Dispose() }

        $tubePen = [System.Drawing.Pen]::new($white, $line)
        $tubePen.StartCap = $tubePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        try { $graphics.DrawLine($tubePen, 32 * $scale, 15 * $scale, 32 * $scale, 39 * $scale) }
        finally { $tubePen.Dispose() }

        $mercuryPen = [System.Drawing.Pen]::new($coral, [Math]::Max(1.2, 2.5 * $scale))
        $mercuryPen.StartCap = $mercuryPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        try { $graphics.DrawLine($mercuryPen, 32 * $scale, 25 * $scale, 32 * $scale, 43 * $scale) }
        finally { $mercuryPen.Dispose() }

        $bulbBrush = [System.Drawing.SolidBrush]::new($coral)
        try { $graphics.FillEllipse($bulbBrush, 24 * $scale, 37 * $scale, 16 * $scale, 16 * $scale) }
        finally { $bulbBrush.Dispose() }

        $stream = [System.IO.MemoryStream]::new()
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        [pscustomobject]@{ Size = $size; Data = $stream.ToArray() }
        $stream.Dispose()
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

$resolvedOutput = [System.IO.Path]::GetFullPath($OutputPath)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($resolvedOutput)) | Out-Null
$file = [System.IO.File]::Create($resolvedOutput)
$writer = [System.IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + (16 * $frames.Count)
    foreach ($frame in $frames) {
        $writer.Write([byte]($(if ($frame.Size -ge 256) { 0 } else { $frame.Size })))
        $writer.Write([byte]($(if ($frame.Size -ge 256) { 0 } else { $frame.Size })))
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Data.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Data.Length
    }
    foreach ($frame in $frames) { $writer.Write($frame.Data) }
}
finally {
    $writer.Dispose()
    $file.Dispose()
}

Write-Host "Generated $resolvedOutput with $($frames.Count) PNG frames."
