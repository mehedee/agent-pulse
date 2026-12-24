# Draws the AgentPulse app icon: Assets/AppIcon-1024.png (macOS iconset source) and Assets/pulse.ico (Windows).
# Run in PowerShell 7 on Windows (System.Drawing). Small sizes drop the pulse line so the rings stay legible.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Split-Path $PSScriptRoot -Parent
function New-Icon([int]$s){
 $b=New-Object System.Drawing.Bitmap $s,$s
 $g=[System.Drawing.Graphics]::FromImage($b)
 $g.SmoothingMode='AntiAlias';$g.PixelOffsetMode='HighQuality';$g.Clear([System.Drawing.Color]::Transparent)
 $f={param($v)[single]($v*$s/1024)}
 # Continuous-looking squircle: rounded rectangle with a 22.4% radius inside the 1024 grid margin.
 $m=& $f 100;$w=$s-2*$m;$r=[single]($w*0.224)
 $p=New-Object System.Drawing.Drawing2D.GraphicsPath
 $p.AddArc($m,$m,2*$r,2*$r,180,90);$p.AddArc($m+$w-2*$r,$m,2*$r,2*$r,270,90)
 $p.AddArc($m+$w-2*$r,$m+$w-2*$r,2*$r,2*$r,0,90);$p.AddArc($m,$m+$w-2*$r,2*$r,2*$r,90,90);$p.CloseFigure()
 $bg=New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0,$m)),([System.Drawing.PointF]::new(0,$m+$w)),([System.Drawing.Color]::FromArgb(255,0x24,0x2A,0x52)),([System.Drawing.Color]::FromArgb(255,0x0B,0x0F,0x24))
 $g.FillPath($bg,$p)
 $c=$s/2
 $arc={param($radius,$thick,$c1,$c2,$sweep)
  $rect=New-Object System.Drawing.RectangleF ([single]($c-$radius)),([single]($c-$radius)),([single](2*$radius)),([single](2*$radius))
  $track=New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(40,255,255,255)),$thick
  $g.DrawEllipse($track,$rect)
  $br=New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect,$c1,$c2,45
  $pen=New-Object System.Drawing.Pen $br,$thick;$pen.StartCap='Round';$pen.EndCap='Round'
  $g.DrawArc($pen,$rect,-90,$sweep)}
 & $arc (& $f 300) (& $f 62) ([System.Drawing.Color]::FromArgb(255,0x34,0xE5,0xA8)) ([System.Drawing.Color]::FromArgb(255,0xBC,0xFF,0x57)) 290
 & $arc (& $f 200) (& $f 52) ([System.Drawing.Color]::FromArgb(255,0xFF,0x7A,0x59)) ([System.Drawing.Color]::FromArgb(255,0xFF,0xD8,0x6B)) 235
 if($s -ge 48){
  $pl=New-Object System.Drawing.Pen ([System.Drawing.Color]::White),(& $f 40);$pl.LineJoin='Round';$pl.StartCap='Round';$pl.EndCap='Round'
  $pts=@(@(400,512),@(452,512),@(482,440),@(530,600),@(566,488),@(588,512),@(624,512)) | % {[System.Drawing.PointF]::new((& $f $_[0]),(& $f $_[1]))}
  $g.DrawLines($pl,[System.Drawing.PointF[]]$pts)
 } else {
  $dot=& $f 90;$g.FillEllipse([System.Drawing.Brushes]::White,[single]($c-$dot/2),[single]($c-$dot/2),$dot,$dot)
 }
 $g.Dispose();return $b
}
$big=New-Icon 1024;$big.Save("$root\Assets\AppIcon-1024.png",[System.Drawing.Imaging.ImageFormat]::Png);$big.Dispose()
# PNG-compressed ICO: 6-byte header, 16-byte directory entries, then PNG payloads.
$sizes=16,24,32,48,64,128,256;$pngs=@()
foreach($z in $sizes){$i=New-Icon $z;$ms=New-Object IO.MemoryStream;$i.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png);$pngs+=,$ms.ToArray();$i.Dispose()}
$out=New-Object IO.MemoryStream;$bw=New-Object IO.BinaryWriter $out
$bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]$sizes.Count)
$off=6+16*$sizes.Count
for($n=0;$n -lt $sizes.Count;$n++){$z=$sizes[$n];$d=$pngs[$n]
 $bw.Write([byte]($z%256));$bw.Write([byte]($z%256));$bw.Write([byte]0);$bw.Write([byte]0);$bw.Write([uint16]1);$bw.Write([uint16]32);$bw.Write([uint32]$d.Length);$bw.Write([uint32]$off);$off+=$d.Length}
foreach($d in $pngs){$bw.Write($d)}
[IO.File]::WriteAllBytes("$root\Assets\pulse.ico",$out.ToArray())
"Wrote Assets\AppIcon-1024.png and Assets\pulse.ico"
