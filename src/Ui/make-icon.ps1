# Writes app.ico (the icon of DevYar.exe) from the same drawing the window uses.
# Run after changing the look: powershell -ExecutionPolicy Bypass -File src\Ui\make-icon.ps1
Add-Type -AssemblyName PresentationCore, WindowsBase
$frames = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $scale = $size / 64.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($scale, $scale)))
    $gradient = New-Object System.Windows.Media.LinearGradientBrush(
        [System.Windows.Media.Color]::FromRgb(124, 108, 255), [System.Windows.Media.Color]::FromRgb(192, 92, 245), 45)
    $dc.DrawRoundedRectangle($gradient, $null, (New-Object System.Windows.Rect(2, 2, 60, 60)), 16, 16)
    $typeface = New-Object System.Windows.Media.Typeface((New-Object System.Windows.Media.FontFamily("Segoe UI")),
        [System.Windows.FontStyles]::Normal, [System.Windows.FontWeights]::Bold, [System.Windows.FontStretches]::Normal)
    $letter = New-Object System.Windows.Media.FormattedText("D", [System.Globalization.CultureInfo]::InvariantCulture,
        [System.Windows.FlowDirection]::LeftToRight, $typeface, 40, [System.Windows.Media.Brushes]::White)
    $dc.DrawText($letter, (New-Object System.Windows.Point(((64 - $letter.Width) / 2), ((64 - $letter.Height) / 2))))
    $dc.Pop(); $dc.Close()

    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object System.IO.MemoryStream
    $png.Save($stream)
    [pscustomobject]@{ Size = $size; Data = $stream.ToArray() }
}

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($out)
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($frame in $frames) {
    $side = if ($frame.Size -ge 256) { 0 } else { $frame.Size }
    $writer.Write([byte]$side); $writer.Write([byte]$side); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$frame.Data.Length); $writer.Write([uint32]$offset)
    $offset += $frame.Data.Length
}
foreach ($frame in $frames) { $writer.Write($frame.Data) }
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "app.ico"), $out.ToArray())
"app.ico written"
