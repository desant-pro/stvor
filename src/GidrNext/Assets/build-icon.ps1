# Re-encode the approved transparent emblem as a multi-resolution Windows ICO.
Add-Type -AssemblyName System.Drawing
$sourceImage = [System.Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot 'stvor-emblem.png'))
$iconStream = [IO.File]::Create((Join-Path $PSScriptRoot 'stvor.ico'))
$writer = [IO.BinaryWriter]::new($iconStream)
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$frames = @()
try {
    foreach ($size in $sizes) {
        $bitmap = [System.Drawing.Bitmap]::new($size,$size,[System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.DrawImage($sourceImage,0,0,$size,$size)
            $pngStream = [IO.MemoryStream]::new()
            try { $bitmap.Save($pngStream,[System.Drawing.Imaging.ImageFormat]::Png); $frames += ,$pngStream.ToArray() }
            finally { $pngStream.Dispose() }
        }
        finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length); $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
}
finally { $writer.Dispose(); $sourceImage.Dispose() }
