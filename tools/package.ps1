# Makes what people download, in the folder "publish": open-ape-<version>-windows-x64.zip and its check sum.
# Needs Windows and the .NET 10 SDK. The version stands in src/Open-Ape.csproj.
#   powershell -ExecutionPolicy Bypass -File tools/package.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src/Open-Ape.csproj'
$publish = Join-Path $root 'publish'
$folder = Join-Path $publish 'files'

function Invoke-Dotnet {
    $answer = & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $args`n$($answer -join "`n")" }
    $answer
}

$version = (Invoke-Dotnet msbuild $project '-getProperty:Version').Trim()
$name = "open-ape-$version-windows-x64"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

# One file with .NET in it, so nobody has to install anything first. It is large, because Windows Forms does not support leaving
# out what is not needed. Compressing the program itself would not make the download smaller, only its start slower.
$one = '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:SatelliteResourceLanguages=en', '-p:DebugType=none'
Invoke-Dotnet publish $project @one '-o' $folder | Out-Null
if (@(Get-ChildItem $folder).Count -ne 1) { throw "There is more than Open-Ape.exe in $folder." }

# Its own licence, and those of the .NET that is packed in.
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $folder 'LICENSE.txt')
$packs = Invoke-Dotnet msbuild $project '-t:ResolveFrameworkReferences' '-getItem:ResolvedRuntimePack' '-p:RuntimeIdentifier=win-x64' '-p:SelfContained=true' |
    Out-String | ConvertFrom-Json
$notices = foreach ($pack in $packs.Items.ResolvedRuntimePack) {
    "$($pack.NuGetPackageId) $($pack.NuGetPackageVersion)`n"
    Get-ChildItem $pack.PackageDirectory -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$' | ForEach-Object { Get-Content $_.FullName -Raw }
}
if (@($notices).Count -lt 4) { throw 'The licences of .NET were not found.' }
$utf8 = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText((Join-Path $folder 'NOTICES-dotnet.txt'), ($notices -join "`n"), $utf8)
$readme = (Get-Content (Join-Path $PSScriptRoot 'README.txt') -Raw).Replace('@VERSION@', $version) -replace "`r?`n", "`r`n"
[IO.File]::WriteAllText((Join-Path $folder 'README.txt'), $readme, $utf8)

# The same files give the same archive. (Another version of PowerShell may pack them a little differently.)
Add-Type -AssemblyName System.IO.Compression
$zip = Join-Path $publish "$name.zip"
$stream = [IO.File]::Create($zip)
$archive = New-Object IO.Compression.ZipArchive $stream, 'Create'
foreach ($file in Get-ChildItem $folder -File | Sort-Object Name) {
    $entry = $archive.CreateEntry($file.Name, 'Optimal')
    $entry.LastWriteTime = [DateTimeOffset]'2026-01-01T00:00:00Z'
    $into = $entry.Open()
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $into.Write($bytes, 0, $bytes.Length)
    $into.Dispose()
}
$archive.Dispose()
$stream.Dispose()

$sums = foreach ($file in $zip, (Join-Path $folder 'Open-Ape.exe')) {
    '{0}  {1}' -f (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $file -Leaf)
}
[IO.File]::WriteAllText((Join-Path $publish "$name.sha256"), ($sums -join "`n") + "`n", $utf8)
"Made with the .NET SDK $(Invoke-Dotnet --version):"
Get-ChildItem $publish, $folder -File | ForEach-Object { '{0,12:N0}  {1}' -f $_.Length, $_.Name }
$sums
