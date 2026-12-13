Add-Type -AssemblyName System.Drawing
$ErrorActionPreference='Stop'
$bitmap=[System.Drawing.Bitmap]::new(1024,1024)
$g=[System.Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.ScaleTransform(8,8)
$shape=[System.Drawing.Drawing2D.GraphicsPath]::new()
$shape.AddArc(1,1,60,60,180,90); $shape.AddArc(67,1,60,60,270,90); $shape.AddArc(67,67,60,60,0,90); $shape.AddArc(1,67,60,60,90,90); $shape.CloseFigure()
$orange=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255,84,5))
$graphite=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(26,26,24))
$g.FillPath($orange,$shape)
$p=[System.Drawing.Pen]::new($graphite,13)
$p.LineJoin='Round'; $p.StartCap='Round'; $p.EndCap='Round'
$g.DrawLines($p,[System.Drawing.Point[]]@('18,36','37,95','64,44','84,95','110,34'))
$g.FillEllipse($graphite,51,31,26,26)
$g.FillEllipse($orange,59,39,10,10)
$g.Dispose(); $p.Dispose(); $shape.Dispose(); $orange.Dispose(); $graphite.Dispose()
$sizes=@(16,24,32,48,64,96,128,256)
$items=[System.Collections.Generic.List[byte[]]]::new()
foreach($size in $sizes){
 $img=[System.Drawing.Bitmap]::new($size,$size)
 $g=[System.Drawing.Graphics]::FromImage($img)
 $g.InterpolationMode=[System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
 $g.PixelOffsetMode=[System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
 $g.DrawImage($bitmap,0,0,$size,$size)
 $stream=[IO.MemoryStream]::new()
 $img.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
 $items.Add($stream.ToArray())
 $stream.Dispose(); $g.Dispose(); $img.Dispose()
}
$bitmap.Dispose()
[IO.File]::WriteAllBytes("$PWD\Brand.png",$items[-1])
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PWD\Watt-Studio.ico"))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset=6+$sizes.Count*16
foreach($i in 0..($sizes.Count-1)){
 $size=[byte]($sizes[$i]%256)
 $writer.Write($size);$writer.Write($size);$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
 $writer.Write([int]$items[$i].Length); $writer.Write([int]$offset)
 $offset+=$items[$i].Length
}
foreach($item in $items){$writer.Write($item)}
$writer.Dispose()
