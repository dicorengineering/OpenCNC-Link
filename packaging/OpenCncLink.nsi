Unicode True
!include "MUI2.nsh"
!include "x64.nsh"
!include "Sections.nsh"
!ifndef VERSION
!define VERSION "0.1.39"
!endif
!ifndef WINDOWS_VERSION
!define WINDOWS_VERSION "0.1.39.0"
!endif
Name "OpenCNC Link"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\OpenCNC Link"
InstallDirRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "InstallLocation"
Icon "..\src\OpenCnc.Desktop\Assets\OpenCncLink.ico"
UninstallIcon "..\src\OpenCnc.Desktop\Assets\OpenCncLink.ico"
RequestExecutionLevel user
SetCompressor zlib
VIProductVersion "${WINDOWS_VERSION}"
VIAddVersionKey "ProductName" "OpenCNC Link"
VIAddVersionKey "FileDescription" "OpenCNC Link per-user installer (experimental)"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright 2026 OpenCNC Link contributors"
!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
Section "OpenCNC Link"
  SectionIn RO
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  File /r "${PAYLOAD}\*.*"
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "InstallLocation"
  ${If} $0 == $INSTDIR
    ; Remove only known files from the previous standalone tools.
    !include "${UPGRADE_TOOLS_MANIFEST}"
  ${EndIf}
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\OpenCNC Link"
  CreateShortcut "$SMPROGRAMS\OpenCNC Link\OpenCNC Link.lnk" "$INSTDIR\OpenCnc.Desktop.exe" "" "$INSTDIR\OpenCncLink-Search.ico" 0
  ExecWait '"$INSTDIR\OpenCnc.Desktop.exe" --identify-start-menu-shortcut' $0
  ${If} $0 != 0
    DetailPrint "Could not register the OpenCNC Link Start menu identity. The shortcut can still launch the application."
  ${EndIf}
  ; Refresh the link and its visual assets after setting the application identity.
  System::Call 'shell32::SHChangeNotify(i 0x00002000, i 0x0005, w "$SMPROGRAMS\OpenCNC Link\OpenCNC Link.lnk", p 0)'
  CreateShortcut "$SMPROGRAMS\OpenCNC Link\CNC simulator.lnk" "$INSTDIR\OpenCnc.Simulator.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "DisplayName" "OpenCNC Link"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "Publisher" "OpenCNC Link contributors"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "DisplayIcon" "$INSTDIR\OpenCncLink-Search.ico,0"
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "NoRepair" 1
SectionEnd
!ifndef BUNDLED_FOCAS
Section "FANUC FOCAS2 support (downloads if needed)"
  nsExec::ExecToLog /TIMEOUT=300000 '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$INSTDIR\install-focas-runtime.ps1"'
  Pop $0
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "OpenCNC Link installed. FANUC FOCAS2 setup could not finish. Check your internet connection and the installer details, then run Setup again to add FANUC support." /SD IDOK
  ${EndIf}
SectionEnd
!endif
Section "Launch OpenCNC Link when I sign in" StartupSection
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink" '"$INSTDIR\OpenCnc.Desktop.exe" --startup'
SectionEnd
Section -FinalizeStartup
  ${IfNot} ${SectionIsSelected} ${StartupSection}
    ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink"
    ${If} $0 == '"$INSTDIR\OpenCnc.Desktop.exe" --startup'
      DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink"
    ${EndIf}
  ${EndIf}
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "StartupConfigured" 1
SectionEnd
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "OpenCNC Link requires 64-bit Windows."
    Abort
  ${EndIf}
  ReadRegDWORD $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink" "StartupConfigured"
  ${If} $0 == 1
    ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink"
    ${If} $0 == ""
      SectionSetFlags ${StartupSection} 0
    ${EndIf}
  ${EndIf}
FunctionEnd
Section "Uninstall"
  SetShellVarContext current
  ; Exact build-generated file list; never recursively erase an installation directory.
  !include "${UNINSTALL_MANIFEST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\OpenCNC Link\OpenCNC Link.lnk"
  Delete "$SMPROGRAMS\OpenCNC Link\CNC simulator.lnk"
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink"
  ${If} $0 == '"$INSTDIR\OpenCnc.Desktop.exe" --startup'
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "OpenCNCLink"
  ${EndIf}
  RMDir "$SMPROGRAMS\OpenCNC Link"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenCNCLink"
SectionEnd
