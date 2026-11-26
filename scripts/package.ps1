param([string]$Version = '0.1.9', [string]$NsisCompiler = '', [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') { throw 'Version must be a semantic version such as 0.1.0 or 0.1.0-beta.1.' }
$root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
& "$PSScriptRoot/build.ps1" -SkipTests:$SkipTests
$dotnet = if (Test-Path '.tools/dotnet/dotnet.exe') { Join-Path $root '.tools/dotnet/dotnet.exe' } else { 'dotnet' }
$output = Join-Path $root "artifacts/OpenCncLink-$Version-win-x64"
$resolvedOutput = [System.IO.Path]::GetFullPath($output)
$artifactRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'artifacts')) + [System.IO.Path]::DirectorySeparatorChar
if (-not $resolvedOutput.StartsWith($artifactRoot, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'Package output escaped the artifacts directory.' }
if (Test-Path -LiteralPath $resolvedOutput) { Remove-Item -LiteralPath $resolvedOutput -Recurse -Force }
New-Item -ItemType Directory -Path $output -Force | Out-Null
foreach ($project in @('Desktop','Simulator','Broker')) {
    $destination = if ($project -eq 'Desktop') { $output } else { Join-Path $output $project }
    & $dotnet publish "src/OpenCnc.$project/OpenCnc.$project.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:RestoreLockedMode=true -o $destination
    if ($LASTEXITCODE) { throw "Publish failed: $project" }
}
Copy-Item -LiteralPath README.md,LICENSE,CHANGELOG.md,THIRD-PARTY-NOTICES.md -Destination $output -Force
Copy-Item -LiteralPath 'scripts/install-focas-runtime.ps1' -Destination $output -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/Assets/OpenCncLink.ico' -Destination (Join-Path $output 'OpenCncLink-Search.ico') -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/OpenCnc.Desktop.VisualElementsManifest.xml' -Destination $output -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/Assets/ShellAssets' -Destination $output -Recurse -Force
foreach ($folder in @('docs','examples','licenses')) { if (Test-Path $folder) { Copy-Item -LiteralPath $folder -Destination $output -Recurse -Force } }
$zip = Join-Path $root "artifacts/OpenCncLink-$Version-win-x64.zip"
Compress-Archive -Path "$output/*" -DestinationPath $zip -Force
if (-not $NsisCompiler) {
    $local = Join-Path $root '.tools/nsis-package/tools/makensis.exe'
    $NsisCompiler = if (Test-Path $local) { $local } elseif (Get-Command makensis -ErrorAction SilentlyContinue) { (Get-Command makensis).Source } else { '' }
}
if (-not $NsisCompiler) { throw 'Portable ZIP built. Install NSIS 3.11+ and rerun with -NsisCompiler <absolute makensis.exe path> to create the installer.' }
$manifest = Join-Path $root 'artifacts/uninstall-files.nsh'
$uninstallLines = @()
Get-ChildItem -LiteralPath $output -File -Recurse | ForEach-Object {
    $relative = [System.IO.Path]::GetRelativePath($output, $_.FullName).Replace('$', '$$')
    $uninstallLines += 'Delete "$INSTDIR\' + $relative + '"'
}
Get-ChildItem -LiteralPath $output -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
    $relative = [System.IO.Path]::GetRelativePath($output, $_.FullName).Replace('$', '$$')
    $uninstallLines += 'RMDir "$INSTDIR\' + $relative + '"'
}
$uninstallLines | Set-Content -LiteralPath $manifest -Encoding utf8
$setup = Join-Path $root "artifacts/OpenCncLink-$Version-Setup.exe"
$windowsVersion = ($Version -split '-', 2)[0] + '.0'
& $NsisCompiler /WX "/DVERSION=$Version" "/DWINDOWS_VERSION=$windowsVersion" "/DPAYLOAD=$output" "/DUNINSTALL_MANIFEST=$manifest" "/DOUTPUT=$setup" "packaging/OpenCncLink.nsi"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
Get-FileHash -LiteralPath $setup,$zip -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([System.IO.Path]::GetFileName($_.Path))" } | Set-Content -LiteralPath 'artifacts/SHA256SUMS.txt'
