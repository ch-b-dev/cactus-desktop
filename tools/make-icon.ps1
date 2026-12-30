# Draws src/Cactus.Desktop/Assets/cactus.ico, with the shapes and colors of the Android icon.
Add-Type -AssemblyName PresentationCore, WindowsBase
$target = Join-Path $PSScriptRoot '..\src\Cactus.Desktop\Assets\cactus.ico'
$convert = [Windows.Media.ColorConverter]
$green = New-Object Windows.Media.SolidColorBrush $convert::ConvertFromString('#3DDC74')
$back = New-Object Windows.Media.LinearGradientBrush $convert::ConvertFromString('#0E4025'), $convert::ConvertFromString('#06170E'), 90
$pen = New-Object Windows.Media.Pen $green, 2.8
$pen.StartLineCap = $pen.EndLineCap = $pen.LineJoin = 'Round'
$arms = [Windows.Media.Geometry]::Parse('M12,16 H8 Q6,16 6,14 V11 M12,13.5 H16 Q18,13.5 18,11.5 V9')
$body = [Windows.Media.Geometry]::Parse('M9,21 V7 A3,3 0 0 1 15,7 V21 Z')

$images = foreach ($size in 16, 24, 32, 48, 64, 256) {
    $visual = New-Object Windows.Media.DrawingVisual
    $draw = $visual.RenderOpen()
    $draw.DrawRoundedRectangle($back, $null, (New-Object Windows.Rect 0, 0, $size, $size), $size * 0.22, $size * 0.22)
    # The cactus fills most of the square, and its middle is at 12, 12.5
    $scale = $size / 30
    $draw.PushTransform((New-Object Windows.Media.MatrixTransform $scale, 0, 0, $scale, ($size / 2 - 12 * $scale), ($size / 2 - 12.5 * $scale)))
    $draw.DrawGeometry($null, $pen, $arms)
    $draw.DrawGeometry($green, $null, $body)
    $draw.Pop(); $draw.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    [pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() }
}

$file = New-Object IO.BinaryWriter ([IO.File]::Create($target))
$file.Write([uint16]0); $file.Write([uint16]1); $file.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    # 0 means 256
    $file.Write([byte]($image.Size % 256)); $file.Write([byte]($image.Size % 256))
    $file.Write([uint16]0); $file.Write([uint16]1); $file.Write([uint16]32)
    $file.Write([uint32]$image.Bytes.Length); $file.Write([uint32]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $file.Write([byte[]]$image.Bytes) }
$file.Close()
