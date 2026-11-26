param([string]$Configuration = 'Release', [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
$dotnet = if (Test-Path '.tools/dotnet/dotnet.exe') { Join-Path $root '.tools/dotnet/dotnet.exe' } else { 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $root '.tools/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $root '.tools/nuget'
if (Test-Path '.tools/pythonlibs') { $env:PYTHONPATH = Join-Path $root '.tools/pythonlibs' }
& $dotnet restore OpenCncLink.sln --locked-mode
if ($LASTEXITCODE) { throw 'Restore failed' }
& $dotnet build OpenCncLink.sln -c $Configuration --no-restore
if ($LASTEXITCODE) { throw 'Build failed' }
if (-not $SkipTests) {
    & $dotnet test tests/OpenCnc.Tests -c $Configuration --no-build --logger 'trx;LogFileName=regression.trx'
    if ($LASTEXITCODE) { throw 'Tests failed. Install pyftpdlib==2.1.0 for FTP integration tests.' }
}
