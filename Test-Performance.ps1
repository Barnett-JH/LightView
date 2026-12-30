# LightView 0.2 - deterministic test data and timings. PowerShell 7, Windows x64.
param([Parameter(Mandatory)][string]$AppFolder, [int]$Runs=3)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path $AppFolder).Path
if (!(Test-Path "$dir\.lvportable") -or !(Test-Path "$dir\performance-build.txt")) { throw 'Build with -Benchmark in an empty directory first.' }
$images=Join-Path $dir 'bench\photos'
New-Item -ItemType Directory -Force $images | Out-Null
Add-Type -AssemblyName System.Drawing
$bmp=[Drawing.Bitmap]::new(3840,2160)
$g=[Drawing.Graphics]::FromImage($bmp)
$rand=[Random]::new(20261229)
foreach($num in 0..31) {
    $background=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,3840,2160),[Drawing.Color]::DarkCyan,[Drawing.Color]::MidnightBlue,[single]($num*7))
    $g.FillRectangle($background,0,0,3840,2160)
    $background.Dispose()
    foreach($i in 1..650) {
        $brush=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(150,$rand.Next(256),$rand.Next(256),$rand.Next(256)))
        $g.FillEllipse($brush,$rand.Next(3840),$rand.Next(2160),$rand.Next(20,350),$rand.Next(20,350))
        $brush.Dispose()
    }
    $bmp.Save((Join-Path $images ('{0:D3}.jpg' -f $num)),[Drawing.Imaging.ImageFormat]::Jpeg)
}
$g.Dispose()
$bmp.Dispose()
foreach($n in 1..$Runs) {
    $result=Join-Path $dir 'bench\result.txt'
    Set-Content $result 'Pending'
    $p=Start-Process -FilePath "$dir\LightView.exe" -WorkingDirectory $dir -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit(60000)) {throw "Timeout $($p.Id)"}
    $lines=Get-Content $result
    $lines
    if ($p.ExitCode -ne 0 -or $lines[-1] -ne 'DONE') {throw 'Benchmark failed'}
    Copy-Item $result (Join-Path $dir "bench\run$n.txt") -Force
}
