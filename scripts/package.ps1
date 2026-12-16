param(
    [string]$Version = '0.1.37',
    [string]$NsisCompiler = '',
    [switch]$SkipTests,
    [string]$FocasRuntimeDirectory = ''
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') { throw 'Version must be a semantic version such as 0.1.0 or 0.1.0-beta.1.' }
$focasSource = if ($FocasRuntimeDirectory) {
    (Resolve-Path -LiteralPath $FocasRuntimeDirectory).ProviderPath
}
$root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
$artifactDirectory = Join-Path $root 'artifacts'
$packageName = "OpenCncLink-$Version"
if ($focasSource) {
    foreach ($file in @('Fwlib64.dll', 'fwlibe64.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $focasSource $file) -PathType Leaf)) {
            throw "The FOCAS runtime directory must include $file."
        }
    }
    $artifactDirectory = Join-Path $artifactDirectory 'private-focas'
    $packageName += '-private-focas'
}
$output = Join-Path $artifactDirectory "$packageName-win-x64"
$resolvedOutput = [System.IO.Path]::GetFullPath($output)
$separator = [System.IO.Path]::DirectorySeparatorChar
$artifactRoot = [System.IO.Path]::GetFullPath($artifactDirectory) + $separator
if (-not $resolvedOutput.StartsWith($artifactRoot, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'Package output escaped the artifacts directory.' }
if ($focasSource -and ($focasSource.TrimEnd($separator) + $separator).StartsWith($resolvedOutput + $separator, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw 'The FOCAS runtime directory must be outside the generated package directory.'
}

$runtimeCache = Join-Path $root '.tools/lsv2-package'
New-Item -ItemType Directory -Path $runtimeCache -Force | Out-Null
function Get-PinnedArchive([string]$cache, [string]$uri, [string]$sha256, [string]$name = ([Uri]$uri).Segments[-1]) {
    $archive = Join-Path $cache $name
    if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
        $download = "$archive.$([Guid]::NewGuid().ToString('N')).tmp"
        try {
            Invoke-WebRequest -Uri $uri -UseBasicParsing -TimeoutSec 120 -OutFile $download
            if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $sha256) {
                throw "Downloaded archive did not match its pinned SHA-256: $uri"
            }
            Move-Item -LiteralPath $download -Destination $archive -Force
        }
        finally { [System.IO.File]::Delete($download) }
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha256) {
        throw "Cached archive did not match its pinned SHA-256. Remove it and rerun packaging: $archive"
    }
    return $archive
}

# Release hashes from python.org and PyPI. The wheel has no required dependencies.
$pythonArchive = Get-PinnedArchive $runtimeCache 'https://www.python.org/ftp/python/3.14.10/python-3.14.10-embed-amd64.zip' '90905E64A840557D8C1BC4F5B74DB3D7EE85E3FFB217611CAC1C7813ACEA4159'
$lsv2Wheel = Get-PinnedArchive $runtimeCache 'https://files.pythonhosted.org/packages/d9/aa/22ca6fb6947b33463f75d24aebb13c61a37e284bc29bac4cbd4f5a8e3223/pylsv2-1.8.0-py3-none-any.whl' 'D5A8120D22C7505D21158CB6A99E561ECE6AB5AE85D67D35A31E015BD434C6C0'

$editorVersion = '8.9.9.1'
$editorCache = Join-Path $root '.tools/notepad-plus-plus'
New-Item -ItemType Directory -Path $editorCache -Force | Out-Null
# The executable digest is published in the official release. Bundle its matching source and GPL notice.
$editorArchive = Get-PinnedArchive $editorCache "https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v$editorVersion/npp.$editorVersion.portable.x64.zip" 'CBCEFA34677E10FE6DD19802F7D6B3B9860CD6DE62AFEAAE7680E09C51B47779'
$editorSource = Get-PinnedArchive $editorCache "https://codeload.github.com/notepad-plus-plus/notepad-plus-plus/zip/refs/tags/v$editorVersion" 'DF5F24FA89C03170C609CF96FF2B4B70E8934CB4F713EDAB1F50F196E897E87E' "npp.$editorVersion-source.zip"
$zigCache = Join-Path $root '.tools/zig'
New-Item -ItemType Directory -Path $zigCache -Force | Out-Null
$zigVersion = '0.15.2'
$zigName = "zig-x86_64-windows-$zigVersion"
$zigArchive = Get-PinnedArchive $zigCache "https://ziglang.org/download/$zigVersion/$zigName.zip" '3A0ED1E8799A2F8CE2A6E6290A9FF22E6906F8227865911FB7DDEDC3CC14CB0C'
$zig = Join-Path $zigCache "$zigName/zig.exe"
if (-not (Test-Path -LiteralPath $zig)) { [System.IO.Compression.ZipFile]::ExtractToDirectory($zigArchive, $zigCache) }
$env:ZIG_GLOBAL_CACHE_DIR = Join-Path $zigCache 'cache'
$env:ZIG_LOCAL_CACHE_DIR = Join-Path $zigCache 'local'
$editorSourceTree = Join-Path $editorCache "source/notepad-plus-plus-$editorVersion"
if (-not (Test-Path -LiteralPath (Join-Path $editorSourceTree 'PowerEditor/src/MISC/PluginsManager/PluginInterface.h'))) {
    [System.IO.Compression.ZipFile]::ExtractToDirectory($editorSource, (Split-Path -Parent $editorSourceTree))
}
$editorPlugin = Join-Path $editorCache 'OpenCncEditor.dll'
& "$PSScriptRoot/build-notepad-editor.ps1" -Zig $zig -Upstream $editorSourceTree `
    -Source (Join-Path $root 'src/OpenCnc.NotepadPlusPlus/TransferPanel.cpp') -Output $editorPlugin

& "$PSScriptRoot/build.ps1" -SkipTests:$SkipTests
$dotnet = if (Test-Path '.tools/dotnet/dotnet.exe') { Join-Path $root '.tools/dotnet/dotnet.exe' } else { 'dotnet' }
if (Test-Path -LiteralPath $resolvedOutput) { Remove-Item -LiteralPath $resolvedOutput -Recurse -Force }
New-Item -ItemType Directory -Path $output -Force | Out-Null

function Publish-Project([string]$project, [string]$destination) {
    & $dotnet publish "src/OpenCnc.$project/OpenCnc.$project.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:RestoreLockedMode=true -o $destination
    if ($LASTEXITCODE) { throw "Publish failed: $project" }
}

Publish-Project 'Desktop' $output
# The Windows Desktop runtime replaces these base-runtime assemblies with its desktop versions.
$desktopRuntimeAssemblies = @('Microsoft.VisualBasic.dll', 'System.Drawing.dll', 'WindowsBase.dll')
$stagingRoot = Join-Path $artifactRoot ('.publish-tools-' + [Guid]::NewGuid().ToString('N'))
$legacyCleanup = @()
try {
    foreach ($project in @('Simulator','Broker')) {
        $staging = Join-Path $stagingRoot $project
        Publish-Project $project $staging
        $legacyCleanup += 'IfFileExists "$INSTDIR\' + $project + '\OpenCnc.' + $project + '.exe" 0 cleanup_' + $project + '_done'
        foreach ($file in Get-ChildItem -LiteralPath $staging -File -Recurse) {
            $relative = [System.IO.Path]::GetRelativePath($staging, $file.FullName)
            $target = Join-Path $output $relative
            if (Test-Path -LiteralPath $target) {
                if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
                    throw "OpenCnc.$project conflicts with another app at $relative"
                }
                if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
                    $matchingDesktopVersion = $relative -in $desktopRuntimeAssemblies -and
                        $file.VersionInfo.FileVersion -eq (Get-Item -LiteralPath $target).VersionInfo.FileVersion
                    if (-not $matchingDesktopVersion) { throw "OpenCnc.$project conflicts with another app at $relative" }
                }
            }
            else {
                New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
                Copy-Item -LiteralPath $file.FullName -Destination $target
            }
            $legacyCleanup += 'Delete "$INSTDIR\' + $project + '\' + $relative.Replace('$', '$$') + '"'
        }
        foreach ($directory in Get-ChildItem -LiteralPath $staging -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending) {
            $relative = [System.IO.Path]::GetRelativePath($staging, $directory.FullName).Replace('$', '$$')
            $legacyCleanup += 'RMDir "$INSTDIR\' + $project + '\' + $relative + '"'
        }
        $legacyCleanup += 'RMDir "$INSTDIR\' + $project + '"'
        $legacyCleanup += 'cleanup_' + $project + '_done:'
    }
}
finally {
    if (Test-Path -LiteralPath $stagingRoot -PathType Container) {
        $resolvedStaging = (Resolve-Path -LiteralPath $stagingRoot).ProviderPath
        if ($resolvedStaging.StartsWith($artifactRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
        }
    }
}
Copy-Item -LiteralPath README.md,LICENSE,CHANGELOG.md,THIRD-PARTY-NOTICES.md -Destination $output -Force
Copy-Item -LiteralPath 'scripts/install-focas-runtime.ps1' -Destination $output -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/Assets/OpenCncLink.ico' -Destination (Join-Path $output 'OpenCncLink-Search.ico') -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/OpenCnc.Desktop.VisualElementsManifest.xml' -Destination $output -Force
Copy-Item -LiteralPath 'src/OpenCnc.Desktop/Assets/ShellAssets' -Destination $output -Recurse -Force
foreach ($folder in @('docs','examples','licenses')) { if (Test-Path $folder) { Copy-Item -LiteralPath $folder -Destination $output -Recurse -Force } }

$lsv2Runtime = Join-Path $output 'Runtimes/LSV2'
[System.IO.Compression.ZipFile]::ExtractToDirectory($pythonArchive, $lsv2Runtime)
[System.IO.Compression.ZipFile]::ExtractToDirectory($lsv2Wheel, $lsv2Runtime)
& (Join-Path $lsv2Runtime 'python.exe') -I -B -c "from importlib.metadata import version; from pyLSV2 import LSV2; from pyLSV2.const import Login, LSV2StatusCode; assert version('pyLSV2') == '1.8.0'"
if ($LASTEXITCODE) { throw 'The packaged HEIDENHAIN LSV2 runtime could not load.' }

$editorRuntime = Join-Path $output 'Runtimes/NotepadPlusPlus'
New-Item -ItemType Directory -Path $editorRuntime -Force | Out-Null
$editorZip = [System.IO.Compression.ZipFile]::OpenRead($editorArchive)
try {
    foreach ($entry in $editorZip.Entries) {
        # Plug-ins and updater are independently versioned. Ship the upstream editor and its stock data.
        if (-not $entry.Name -or $entry.FullName -match '^(plugins|updater)/') { continue }
        $target = Join-Path $editorRuntime $entry.FullName
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target)
    }
}
finally { $editorZip.Dispose() }
Copy-Item -LiteralPath $editorSource -Destination $editorRuntime
$editorPluginFolder = Join-Path $editorRuntime 'plugins/OpenCncEditor'
New-Item -ItemType Directory -Path $editorPluginFolder -Force | Out-Null
Copy-Item -LiteralPath $editorPlugin -Destination $editorPluginFolder
$editorPluginSource = Join-Path $editorRuntime 'OpenCncEditor-source'
New-Item -ItemType Directory -Path $editorPluginSource -Force | Out-Null
Copy-Item -LiteralPath 'src/OpenCnc.NotepadPlusPlus/TransferPanel.cpp','src/OpenCnc.NotepadPlusPlus/ProgramColors.h','src/OpenCnc.NotepadPlusPlus/EditorAppearance.h','scripts/build-notepad-editor.ps1' -Destination $editorPluginSource
if ((Get-Item -LiteralPath (Join-Path $editorRuntime 'notepad++.exe')).VersionInfo.ProductVersion -ne $editorVersion) {
    throw 'The packaged Notepad++ executable does not match the bundled source version.'
}

if ($focasSource) {
    $focasRuntime = Join-Path $output 'Runtimes/FANUC'
    New-Item -ItemType Directory -Path $focasRuntime | Out-Null
    Get-ChildItem -LiteralPath $focasSource -File | Copy-Item -Destination $focasRuntime
}

$zip = Join-Path $artifactDirectory "$packageName-win-x64.zip"
Compress-Archive -Path "$output/*" -DestinationPath $zip -Force
if (-not $NsisCompiler) {
    $local = Join-Path $root '.tools/nsis-package/tools/makensis.exe'
    $NsisCompiler = if (Test-Path $local) { $local } elseif (Get-Command makensis -ErrorAction SilentlyContinue) { (Get-Command makensis).Source } else { '' }
}
if (-not $NsisCompiler) { throw 'Portable ZIP built. Install NSIS 3.11+ and rerun with -NsisCompiler <absolute makensis.exe path> to create the installer.' }
$manifest = Join-Path $artifactDirectory 'uninstall-files.nsh'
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
$legacyManifest = Join-Path $artifactDirectory 'upgrade-tools.nsh'
$legacyCleanup | Set-Content -LiteralPath $legacyManifest -Encoding utf8
$setup = Join-Path $artifactDirectory "$packageName-Setup.exe"
$windowsVersion = ($Version -split '-', 2)[0] + '.0'
$nsisOptions = if ($focasSource) { @('/DBUNDLED_FOCAS') } else { @() }
& $NsisCompiler /WX @nsisOptions "/DVERSION=$Version" "/DWINDOWS_VERSION=$windowsVersion" "/DPAYLOAD=$output" "/DUNINSTALL_MANIFEST=$manifest" "/DUPGRADE_TOOLS_MANIFEST=$legacyManifest" "/DOUTPUT=$setup" "packaging/OpenCncLink.nsi"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
$portableExe = Join-Path $artifactDirectory "$packageName-Portable.exe"
& "$PSScriptRoot/package-portable-exe.ps1" -Version $Version -PortableZip $zip -NsisCompiler $NsisCompiler -Output $portableExe
Get-FileHash -LiteralPath $setup,$zip,$portableExe -Algorithm SHA256 | ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([System.IO.Path]::GetFileName($_.Path))" } | Set-Content -LiteralPath (Join-Path $artifactDirectory 'SHA256SUMS.txt')
