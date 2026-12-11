# Publishes the single-file, self-contained exe to artifacts/publish/ and prints its size and SHA-256.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts/publish'
if (Test-Path $out) { Remove-Item -Recurse -Force $out }

dotnet publish (Join-Path $root 'src/LobbyBuddy/LobbyBuddy.csproj') `
    -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $out 'LobbyBuddy.exe'
if (-not (Test-Path $exe)) { throw "Missing $exe" }
$mb = [math]::Round((Get-Item $exe).Length / 1MB, 1)
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
Write-Host "Exe:    $exe"
Write-Host "Size:   $mb MB"
Write-Host "SHA256: $hash"
