param([string]$OutputFile)
Add-Type -AssemblyName System.Drawing
$stream = [IO.MemoryStream]::new()
$bitmap = [Drawing.Bitmap]::new(256,256)
$g = [Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$path = [Drawing.Drawing2D.GraphicsPath]::new()
foreach ($x in @(@(4,4,180),@(152,4,270),@(152,152,0),@(4,152,90))) {
 $path.AddArc($x[0],$x[1],100,100,$x[2],90)
}
$path.CloseFigure()
$fill = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0,0),[Drawing.Point]::new(210,256),[Drawing.Color]::FromArgb(0,167,138),[Drawing.Color]::FromArgb(11,63,91))
$g.FillPath($fill,$path)
$pen = [Drawing.Pen]::new([Drawing.Color]::White,26)
$pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($pen,54,54,148,148,46,268)
$g.DrawLine($pen,130,128,202,128)
$g.FillEllipse([Drawing.Brushes]::Aquamarine,103,102,52,52)
$bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
$writer = [IO.BinaryWriter]::new([IO.File]::Create($OutputFile))
try {
 foreach($item in 0,1,1,0,0,1,32){$writer.Write([uint16]$item)}
 $writer.Write([int]$stream.Length)
 $writer.Write([int]22)
 $writer.Write($stream.ToArray())
} finally {
 $writer.Dispose()
 foreach($item in $g,$pen,$fill,$path,$stream,$bitmap){$item.Dispose()}
}
