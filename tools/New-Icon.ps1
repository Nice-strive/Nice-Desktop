param([Parameter(Mandatory=$true)][string]$Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$images = [System.Collections.Generic.List[byte[]]]::new()
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
function Draw-Band($g, $x1, $y1, $x2, $y2, $width, $from, $to) {
    $a = [Drawing.PointF]::new($x1,$y1)
    $b = [Drawing.PointF]::new($x2,$y2)
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new($a,$b,[Drawing.ColorTranslator]::FromHtml($from),[Drawing.ColorTranslator]::FromHtml($to))
    $brush.WrapMode = [Drawing.Drawing2D.WrapMode]::TileFlipXY
    $pen = [Drawing.Pen]::new($brush,[single]$width)
    try {
        $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $g.DrawLine($pen,$a,$b)
    } finally { $pen.Dispose(); $brush.Dispose() }
}

# Draw the folded N and its Dock baseline once at high resolution.
$art = [Drawing.Bitmap]::new(1024,1024)
$g = [Drawing.Graphics]::FromImage($art)
$shape = [Drawing.Drawing2D.GraphicsPath]::new()
$edge = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#D9E3F0'),[single]0.6)
try {
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform(16,16)
    $shape.AddArc(1,1,28,28,180,90); $shape.AddArc(35,1,28,28,270,90)
    $shape.AddArc(35,35,28,28,0,90); $shape.AddArc(1,35,28,28,90,90); $shape.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White,$shape)
    $g.DrawPath($edge,$shape)
    Draw-Band $g 19 18 19 37 10.5 '#172D98' '#416CFF'
    Draw-Band $g 45 18 45 37 10.5 '#19D1BD' '#0068A0'
    Draw-Band $g 19 18 45 37 10.5 '#446DFF' '#0ABDE3'
    Draw-Band $g 19 49.5 45 49.5 4.5 '#1D3271' '#1E4FA9'
} finally { $edge.Dispose(); $shape.Dispose(); $g.Dispose() }
try {
    foreach ($size in $sizes) {
        $bmp = [Drawing.Bitmap]::new($size,$size)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $stream = [IO.MemoryStream]::new()
        try {
            $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
            $g.DrawImage($art,[Drawing.Rectangle]::new(0,0,$size,$size))
            $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
            $images.Add($stream.ToArray())
            if ($size -eq 256) { [IO.File]::WriteAllBytes([IO.Path]::ChangeExtension($Path,'.png'),$stream.ToArray()) }
        } finally { $stream.Dispose(); $g.Dispose(); $bmp.Dispose() }
    }
} finally { $art.Dispose() }
$file = [IO.File]::Open($Path,[IO.FileMode]::Create)
$writer = [IO.BinaryWriter]::new($file)
try {
    $writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
    $offset = 6 + 16*$sizes.Count
    for ($i=0; $i -lt $sizes.Count; ++$i) {
        $writer.Write([byte]($sizes[$i] % 256)); $writer.Write([byte]($sizes[$i] % 256)); $writer.Write([UInt16]0)
        $writer.Write([UInt16]1); $writer.Write([UInt16]32); $writer.Write([UInt32]$images[$i].Length); $writer.Write([UInt32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write($image) }
} finally { $writer.Dispose() }
