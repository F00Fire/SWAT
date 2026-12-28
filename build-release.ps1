<#
.SYNOPSIS
  Builds S.W.A.T., runs the automated tests and produces the portable release files in .\dist\.

.DESCRIPTION
  Output (for version YYYY.MM.DD.N read from Directory.Build.props):
    dist\SWAT-<version>\SWAT.exe          single portable executable
    dist\SWAT-<version>\SHA256.txt        checksum of SWAT.exe
    dist\SWAT-<version>\RELEASE-NOTES.md  copy of the changelog
    dist\SWAT-<version>\LICENSE.txt       the MIT licence
    dist\SWAT-<version>.zip               the folder above, zipped for download
    dist\SWAT-<version>-source.zip        source archive (no bin/obj/dist/.git)

  Requirements: .NET SDK 8 (or newer) and Windows 11 or Windows 10 22H2 (.NET Framework 4.8 is built in).
  Nothing is signed (see the Download section of README.md for what users will see).
#>
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    [xml]$props = Get-Content (Join-Path $PSScriptRoot 'Directory.Build.props')
    $version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if ($version -notmatch '^\d{4}\.\d{2}\.\d{2}\.\d+$') { throw "Version '$version' is not YYYY.MM.DD.N" }
    Write-Host "Building S.W.A.T. $version"

    dotnet build SWAT.sln -c Release -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

    if (-not $SkipTests) {
        Write-Host 'Running automated tests...'
        dotnet test SWAT.Tests -c Release -nologo --no-build
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed. Release not produced.' }
    }

    $exe = Join-Path $PSScriptRoot 'SWAT.App\bin\Release\net48\SWAT.exe'
    if (-not (Test-Path $exe)) { throw "Missing $exe" }

    $dist = Join-Path $PSScriptRoot 'dist'
    $out = Join-Path $dist "SWAT-$version"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    New-Item -ItemType Directory -Path $out -Force | Out-Null

    Copy-Item $exe (Join-Path $out 'SWAT.exe')
    Copy-Item (Join-Path $PSScriptRoot 'CHANGELOG.md') (Join-Path $out 'RELEASE-NOTES.md')
    Copy-Item (Join-Path $PSScriptRoot 'LICENSE') (Join-Path $out 'LICENSE.txt')
    $hash = (Get-FileHash (Join-Path $out 'SWAT.exe') -Algorithm SHA256).Hash
    "$hash  SWAT.exe" | Set-Content (Join-Path $out 'SHA256.txt') -Encoding ASCII

    $zip = Join-Path $dist "SWAT-$version.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip

    # Source archive without build output.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $srcZip = Join-Path $dist "SWAT-$version-source.zip"
    if (Test-Path $srcZip) { Remove-Item $srcZip -Force }
    $archive = [System.IO.Compression.ZipFile]::Open($srcZip, 'Create')
    try {
        Get-ChildItem $PSScriptRoot -Recurse -File -Force |
            Where-Object { $_.FullName -notmatch '\\(bin|obj|dist|\.git|\.vs|TestResults)\\' } |
            ForEach-Object {
                $rel = $_.FullName.Substring($PSScriptRoot.Length + 1)
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $rel)
            }
    } finally { $archive.Dispose() }

    Write-Host ''
    Write-Host "Done. Portable EXE : $out\SWAT.exe  ($([math]::Round((Get-Item $exe).Length / 1KB)) KB)"
    Write-Host "SHA-256            : $hash"
    Write-Host "Download package   : $zip"
    Write-Host "Source archive     : $srcZip"
}
finally {
    Pop-Location
}
