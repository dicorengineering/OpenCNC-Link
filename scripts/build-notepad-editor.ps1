param(
    [Parameter(Mandatory)][string]$Zig,
    [Parameter(Mandatory)][string]$Upstream,
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$headers = Join-Path $Upstream 'PowerEditor/src'
& $Zig c++ -shared -target x86_64-windows-gnu -std=c++17 -Os -fno-exceptions -fno-rtti '-Wl,--strip-all' -DUNICODE `
    "-I$Upstream/scintilla/include" "-I$headers" "-I$headers/MISC/PluginsManager" "-I$headers/WinControls/DockingWnd" `
    $Source -luser32 -lgdi32 -o $Output
if ($LASTEXITCODE -ne 0) { throw 'OpenCNC Notepad++ integration build failed.' }
