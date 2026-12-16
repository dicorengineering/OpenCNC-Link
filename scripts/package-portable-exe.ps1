param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PortableZip,
    [Parameter(Mandatory)][string]$NsisCompiler,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') {
    throw 'Version must be a semantic version such as 0.1.37.'
}
$zipPath = (Resolve-Path -LiteralPath $PortableZip).ProviderPath
$outputPath = [IO.Path]::GetFullPath($Output)
$outputDirectory = [IO.Path]::GetDirectoryName($outputPath)
$payload = Join-Path $outputDirectory ('.portable-payload-' + [Guid]::NewGuid().ToString('N'))
$bundleHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
$cacheId = "$Version-$($bundleHash.Substring(0, 16).ToLowerInvariant())"
$windowsVersion = ($Version -split '-', 2)[0] + '.0'
$script = Join-Path (Split-Path $PSScriptRoot -Parent) 'packaging/OpenCncLinkPortable.nsi'

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $payload)
    foreach ($file in @('OpenCnc.Desktop.exe', 'OpenCnc.Desktop.dll', 'coreclr.dll', 'Runtimes/NotepadPlusPlus/notepad++.exe', 'Runtimes/LSV2/python.exe')) {
        if (-not (Test-Path -LiteralPath (Join-Path $payload $file) -PathType Leaf)) {
            throw "The portable ZIP is missing $file."
        }
    }
    & $NsisCompiler /WX "/DVERSION=$Version" "/DWINDOWS_VERSION=$windowsVersion" "/DCACHE_ID=$cacheId" "/DPAYLOAD=$payload" "/DOUTPUT=$outputPath" $script
    if ($LASTEXITCODE) { throw 'Portable launcher compilation failed.' }
}
finally {
    if (Test-Path -LiteralPath $payload -PathType Container) {
        $resolvedPayload = (Resolve-Path -LiteralPath $payload).ProviderPath
        $stagingPrefix = Join-Path $outputDirectory '.portable-payload-'
        if ($resolvedPayload -eq $payload -and $resolvedPayload.StartsWith($stagingPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedPayload -Recurse -Force
        }
    }
}
