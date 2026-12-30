param([Parameter(Mandatory=$true)][string]$AppFolder)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$dest = Join-Path (Resolve-Path $AppFolder) 'smoke\图片 samples'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
$bmp=[Drawing.Bitmap]::new(1600,900)
$g=[Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode='AntiAlias'
$sky=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,1600,900),[Drawing.Color]::FromArgb(42,77,121),[Drawing.Color]::FromArgb(255,183,109),90.0)
$g.FillRectangle($sky,0,0,1600,900)
$g.FillEllipse([Drawing.Brushes]::LemonChiffon,950,147,275,275)
foreach($i in 0..5){
    $b=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(100-$i*17,120-$i*15,140-$i*12))
    $points=0..80 | ForEach-Object { [Drawing.PointF]::new($_*20,400+94*$i+93*[Math]::Sin($_/8.0+$i*2.0)+32*[Math]::Cos($_/2.9+$i)) }
    $points+=[Drawing.PointF]::new(1600,900)
    $points+=[Drawing.PointF]::new(0,900)
    $g.FillPolygon($b,[Drawing.PointF[]]$points)
    $b.Dispose()
}
$g.Dispose()
$sky.Dispose()
$i=0
foreach($format in @('Png','Jpeg','Bmp','Gif','Tiff')){
    $i++
    $bmp.Save((Join-Path $dest "0$i 山影.$format"),[Drawing.Imaging.ImageFormat]::$format)
}
$bmp.Dispose()
Copy-Item (Join-Path $PSScriptRoot 'source\__assets\__app\_themes\Kobe\logo.svg') (Join-Path $dest '06 图标.svg')

# Mixed aspect ratios exercise the virtual gallery and column packing.
$mixed = Join-Path (Resolve-Path $AppFolder) 'smoke\山海集'
New-Item -ItemType Directory -Force -Path $mixed | Out-Null
$palettes = @(
    '16486C,AADCD4,5DA1A4,276074,11334F', '482E61,FCAE77,C17278,6F4668,342E50',
    '23586B,FFE6A6,77A692,37736E,1B474E', '415578,F5A1A5,A07597,5D557D,353553',
    '3B6590,CDECF5,759DBB,3C6694,213858', 'B2554B,FFE0A3,D88B5C,A85043,563040')
$labels = @('潮汐','晚霞','松间','暮色','云海','日落')
foreach ($n in 0..119) {
    $h = @(265,495,330,400,277,340,520,285,455,245,415,305,345)[$n % 13]
    $k = ($n + [int][Math]::Floor($n / 6)) % 6
    $colors = $palettes[$k].Split(',') | ForEach-Object { [Drawing.ColorTranslator]::FromHtml('#' + $_) }
    $frame = [Drawing.Bitmap]::new(400,$h)
    $draw = [Drawing.Graphics]::FromImage($frame)
    $draw.SmoothingMode = 'AntiAlias'
    $bg = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,400,$h),$colors[0],$colors[1],90.0)
    $draw.FillRectangle($bg,0,0,400,$h)
    $r = 40 + ($n*13)%65
    $draw.FillEllipse([Drawing.Brushes]::LemonChiffon,50+($n*73)%235,[int]($h*.34-$r*.5),$r,$r)
    foreach($layer in 0..2) {
        $brush = [Drawing.SolidBrush]::new($colors[2+$layer])
        $points = 0..40 | ForEach-Object {
            [Drawing.PointF]::new($_*10,$h*(.52+.15*$layer+.105*[Math]::Sin($_/6+$n+$layer*2)+.031*[Math]::Cos($_/2+$n)))
        }
        $points += [Drawing.PointF]::new(400,$h)
        $points += [Drawing.PointF]::new(0,$h)
        $draw.FillPolygon($brush,[Drawing.PointF[]]$points)
        $brush.Dispose()
    }
    $frame.Save((Join-Path $mixed ('{0:D3} {1}.jpg' -f $n, $labels[$k])),[Drawing.Imaging.ImageFormat]::Jpeg)
    $bg.Dispose()
    $draw.Dispose()
    $frame.Dispose()
}
