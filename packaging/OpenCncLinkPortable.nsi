Unicode True
!include "x64.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

Name "OpenCNC Link Portable"
OutFile "${OUTPUT}"
Icon "..\src\OpenCnc.Desktop\Assets\OpenCncLink.ico"
RequestExecutionLevel user
SilentInstall silent
CRCCheck force
SetCompressor zlib
AllowSkipFiles off
VIProductVersion "${WINDOWS_VERSION}"
VIAddVersionKey "ProductName" "OpenCNC Link Portable"
VIAddVersionKey "FileDescription" "OpenCNC Link portable launcher"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright 2026 OpenCNC Link contributors"

Var CacheRoot
Var CacheLock

Section
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "OpenCNC Link requires 64-bit Windows."
    SetErrorLevel 1
    Quit
  ${EndIf}
  SetShellVarContext current
  StrCpy $CacheRoot "$LOCALAPPDATA\OpenCncLink\Portable"
  StrCpy $INSTDIR "$CacheRoot\${CACHE_ID}"
  ClearErrors
  CreateDirectory "$CacheRoot"
  IfErrors cacheFailed

  ; The exclusive file handle is released by Windows if the launcher is interrupted.
  StrCpy $2 0
  lockCache:
    System::Call 'kernel32::CreateFileW(w "$CacheRoot\${CACHE_ID}.lock", i 0x40000000, i 0, p 0, i 4, i 0x80, p 0) p.r0 ?e'
    Pop $1
    StrCpy $CacheLock $0
    IntCmp $CacheLock -1 lockFailed checkCache checkCache
  lockFailed:
    IntCmp $1 32 0 cacheFailed cacheFailed
    IntOp $2 $2 + 1
    IntCmp $2 180 cacheFailed 0 cacheFailed
    Sleep 250
    Goto lockCache

  checkCache:
    IfFileExists "$INSTDIR\.ready" 0 unpack
    IfFileExists "$INSTDIR\OpenCnc.Desktop.exe" 0 unpack
    IfFileExists "$INSTDIR\OpenCnc.Desktop.dll" 0 unpack
    IfFileExists "$INSTDIR\coreclr.dll" 0 unpack
    IfFileExists "$INSTDIR\Runtimes\NotepadPlusPlus\notepad++.exe" 0 unpack
    IfFileExists "$INSTDIR\Runtimes\LSV2\python.exe" launch unpack

  unpack:
    ClearErrors
    IfFileExists "$INSTDIR\.ready" 0 setDestination
    Delete "$INSTDIR\.ready"
    IfErrors cacheFailed
  setDestination:
    SetOutPath "$INSTDIR"
    IfErrors cacheFailed
    SetOverwrite on
    File /r "${PAYLOAD}\*.*"
    IfErrors cacheFailed
    ; Publish the readiness marker only after the last file has been extracted.
    FileOpen $0 "$INSTDIR\.ready" w
    IfErrors cacheFailed
    FileClose $0

  launch:
    System::Call 'kernel32::CloseHandle(p $CacheLock)'
    ${GetParameters} $3
    SetOutPath "$INSTDIR"
    ClearErrors
    Exec '"$INSTDIR\OpenCnc.Desktop.exe" $3'
    IfErrors launchFailed
    SetErrorLevel 0
    Quit

  cacheFailed:
    MessageBox MB_OK|MB_ICONSTOP "OpenCNC Link could not prepare its portable files in $CacheRoot.$\r$\nClose any other copy, check available disk space and folder access, then try again."
    SetErrorLevel 1
    Quit
  launchFailed:
    MessageBox MB_OK|MB_ICONSTOP "Windows could not start OpenCNC Link from $INSTDIR."
    SetErrorLevel 1
    Quit
SectionEnd
