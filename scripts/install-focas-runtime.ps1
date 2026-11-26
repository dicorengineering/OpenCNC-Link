$ErrorActionPreference = 'Stop'

$revision = 'ff605dbf6f6e6ad2422736ffc9a261d4359fcbb4'
$source = "https://raw.githubusercontent.com/Ladder99/fanuc-cnc-api/$revision"
$destinationRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'OpenCncLink/Runtimes'
$destination = Join-Path $destinationRoot 'FANUC-7.3.0.1'
$checksums = [ordered]@{
    'Fwlib64.dll'     = '7B3837E3925902D1E06C5C7E4F9CE39FE7F39AA9CAED029096187F5641EC04AB'
    'fwlibe64.dll'    = 'D3341B43BF3945BDB49D03D1D96436A75911BF3C8D1CDF4F30B9167EF935BFD6'
    'fwlib30i64.dll'  = '808A15F25D104415351526FFE695A4103D84E37876C52FA2B2A1A6031C6B9D61'
    'fwlib0iD64.dll'  = 'E81C62634D0F657D227F46EB96669FEF45562C7DB6E7F9E73BFE0DDBCE413DB3'
}

function Test-FanucRuntime([string]$folder) {
    foreach ($name in $checksums.Keys) {
        $file = Join-Path $folder $name
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $checksums[$name]) {
            throw "Unexpected checksum for $file. Use the four files from the pinned source."
        }
        $signature = Get-AuthenticodeSignature -LiteralPath $file
        if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=FANUC CORPORATION,') {
            throw "The FANUC digital signature could not be verified for $file."
        }
    }
}

if (!(Test-Path -LiteralPath $destination -PathType Container)) {
    $staging = Join-Path $destinationRoot ('.focas-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    try {
        foreach ($name in $checksums.Keys) {
            Invoke-WebRequest -Uri "$source/$name" -UseBasicParsing -TimeoutSec 60 -OutFile (Join-Path $staging $name)
        }
        Test-FanucRuntime $staging
        [IO.Directory]::Move($staging, $destination)
    }
    finally {
        if (Test-Path -LiteralPath $staging -PathType Container) {
            foreach ($name in $checksums.Keys) { [IO.File]::Delete((Join-Path $staging $name)) }
            [IO.Directory]::Delete($staging)
        }
    }
}

Test-FanucRuntime $destination
Join-Path $destination 'Fwlib64.dll'
