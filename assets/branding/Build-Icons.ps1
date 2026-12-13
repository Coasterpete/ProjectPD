# Run on Windows with PowerShell. Keep the original PNG untouched.
param([string] $Source = "$PSScriptRoot/PDV_STUDIO_LOGO1.png")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = @{}
$image = [Drawing.Bitmap]::FromFile((Resolve-Path -LiteralPath $Source).Path)
try {
    if ($image.Width -ne $image.Height) { throw 'Supply square artwork to avoid distortion.' }
    # Reduce in stages to keep fine features when scaling down large artwork.
    foreach ($size in (2048, 1024, 512, 256, 128, 64, 48, 32, 24, 16)) {
        if ($size -gt 256 -and $size -ge $image.Width) { continue }
        $next = [Drawing.Bitmap]::new($size, $size)
        $graphics = [Drawing.Graphics]::FromImage($next)
        try {
            $graphics.CompositingMode = 'SourceCopy'
            $graphics.InterpolationMode = 'HighQualityBicubic'
            $graphics.PixelOffsetMode = 'Half'
            $graphics.DrawImage($image, 0, 0, $size, $size)
        } finally { $graphics.Dispose() }
        $image.Dispose()
        $image = $next
        if ($size -in $sizes) {
            $buffer = [IO.MemoryStream]::new()
            try {
                $image.Save($buffer, [Drawing.Imaging.ImageFormat]::Png)
                $frames[$size] = $buffer.ToArray()
            } finally { $buffer.Dispose() }
        }
    }
} finally { $image.Dispose() }

# ICONDIR and ICONDIRENTRY use a zero dimension for 256 pixels.
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $dimension = [byte]($size % 256)
        $writer.Write([byte[]]@($dimension, $dimension, 0, 0))
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$frames[$size].Length)
        $writer.Write([int]$offset)
        $offset += $frames[$size].Length
    }
    foreach ($size in $sizes) { $writer.Write($frames[$size]) }
    [IO.File]::WriteAllBytes("$PSScriptRoot/PDVStudio.ico", $stream.ToArray())
    [IO.File]::WriteAllBytes("$PSScriptRoot/PDVStudio.png", $frames[256])
} finally { $writer.Dispose() }
