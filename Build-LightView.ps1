# LightView contributors, 2026-12-29. GPL-3.0
# Run with PowerShell 7 and .NET 11 SDK on Windows x64.
param([switch]$Smoke, [switch]$Benchmark, [switch]$NoRestore, [string]$Destination)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'source\ImageGlass.Win32\ImageGlass.Win32.csproj'
$resources = Join-Path $PSScriptRoot 'source\__assets\__app'
if ($Smoke -and $Benchmark) { throw 'Choose one test mode.' }
if (!$Destination) {
    $name = if ($Smoke) { 'Smoke' } elseif ($Benchmark) { 'Benchmark' } else { 'LightView' }
    $Destination = Join-Path $PSScriptRoot "artifacts\$name"
}
$Destination = [IO.Path]::GetFullPath($Destination)
if ((Test-Path -LiteralPath $Destination) -and (Get-ChildItem -LiteralPath $Destination -Force | Select-Object -First 1)) {
    throw "Use a new, empty output folder. Existing installations and saved settings are never overwritten."
}
$staging = Join-Path $PSScriptRoot ('artifacts\publish-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
$options = @('-p:Platform=x64','-p:PublishTrimmed=false','-p:DebugType=None',
    '-p:EnableCompressionInSingleFile=false','-c','Release','-r','win-x64',
    '--self-contained','true','-o',$staging)
if ($Benchmark) { $options += '-p:DefineConstants=LIGHTVIEW_BENCH' }
if ($Smoke) { $options += '-p:DefineConstants=LIGHTVIEW_SMOKE' }
if ($NoRestore) { $options += '--no-restore' }
dotnet publish $project @options
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
Get-ChildItem -LiteralPath $staging -File | Where-Object Extension -ne '.pdb' |
    Copy-Item -Destination $Destination
foreach ($folder in @('_credits','_transitions','_ext_icons','_themes','_lang')) {
    Copy-Item -LiteralPath (Join-Path $resources $folder) -Destination $Destination -Recurse
}
foreach ($file in @('LICENSE','NOTICE.md','使用说明.md','RELEASE-NOTES.md')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $Destination
}
$assets = Get-Content (Join-Path $PSScriptRoot 'source\ImageGlass.Win32\obj\project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
$credits = Join-Path $Destination '_credits'
$notices = foreach ($entry in $assets.libraries.GetEnumerator()) {
    if ($entry.Value.type -ne 'package') { continue }
    foreach ($root in $assets.packageFolders.Keys) {
        $dir = Join-Path $root $entry.Value.path
        if (!(Test-Path -LiteralPath $dir)) { continue }
        $pkg = Get-ChildItem -LiteralPath $dir -Filter '*.nuspec' | Select-Object -First 1
        if ($pkg) {
            [xml]$xml = Get-Content -LiteralPath $pkg.FullName -Raw
            $license = $xml.package.metadata.license.InnerText
            "$($entry.Key)  $license  https://www.nuget.org/packages/$($entry.Key)"
        }
        Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(LICENSE|NOTICE|THIRD-PARTY-NOTICES)(\..*)?$' | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $credits ($entry.Key.Replace('/','-') + '-' + $_.Name))
        }
        break
    }
}
$notices | Sort-Object | Set-Content (Join-Path $credits 'Dependencies.txt') -Encoding utf8
foreach ($root in $assets.packageFolders.Keys) {
    $runtime = Join-Path $root 'microsoft.netcore.app.runtime.win-x64'
    if (!(Test-Path $runtime)) { continue }
    Get-ChildItem -LiteralPath $runtime -Directory | ForEach-Object {
        foreach ($file in @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')) {
            $notice = Join-Path $_.FullName $file
            if (Test-Path $notice) { Copy-Item $notice (Join-Path $credits ("dotnet-" + $_.Name + "-" + $file)) }
        }
    }
}
New-Item -ItemType File -Path (Join-Path $Destination '.lvportable') | Out-Null
if ($Smoke) {
    & (Join-Path $PSScriptRoot 'Test-Images.ps1') -AppFolder $Destination
    $proc = Start-Process -FilePath (Join-Path $Destination 'LightView.exe') -WorkingDirectory $Destination -PassThru -WindowStyle Hidden
    if (!$proc.WaitForExit(90000)) { throw 'Smoke test timed out.' }
    $log = Get-Content (Join-Path $Destination 'smoke\test.log')
    $log
    if ($proc.ExitCode -ne 0 -or $log[-1] -ne 'DONE') { throw 'Smoke test failed.' }
}
if ($Benchmark) { Set-Content (Join-Path $Destination "performance-build.txt") "LightView Benchmark" }
Write-Output $Destination
