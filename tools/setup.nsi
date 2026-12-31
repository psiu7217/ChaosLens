Unicode true
!include "x64.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!define VERSION "1.9.6"
!define SOURCE "..\artifacts\win-x64"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ChaosLens"

Name "ChaosLens"
OutFile "..\artifacts\ChaosLens-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\ChaosLens"
RequestExecutionLevel user
ManifestSupportedOS all
Icon "..\data\lens.ico"
UninstallIcon "..\data\lens.ico"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "ChaosLens"
VIAddVersionKey "FileDescription" "ChaosLens Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "ChaosLens contributors"
SetCompressor zlib
AllowSkipFiles off
AutoCloseWindow true
ShowInstDetails nevershow
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles
LoadLanguageFile "${NSISDIR}\Contrib\Language files\English.nlf"
LoadLanguageFile "${NSISDIR}\Contrib\Language files\Russian.nlf"
LangString Unsupported ${LANG_ENGLISH} "ChaosLens requires Windows 10 version 2004 or later (x64)."
LangString Unsupported ${LANG_RUSSIAN} "Для ChaosLens нужна Windows 10 версии 2004 или новее (x64)."
LangString InUse ${LANG_ENGLISH} "Exit ChaosLens from the system tray and try again."
LangString InUse ${LANG_RUSSIAN} "Закройте ChaosLens через меню в трее и повторите попытку."

Function .onInit
  ReadRegStr $0 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
  ${IfNot} ${RunningX64}
  ${OrIf} $0 < 19041
    MessageBox MB_OK|MB_ICONSTOP "$(Unsupported)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
FunctionEnd

!macro CheckClosed
  ${If} ${FileExists} "$INSTDIR\ChaosLens.exe"
    ClearErrors
    FileOpen $0 "$INSTDIR\ChaosLens.exe" a
    ${If} ${Errors}
      MessageBox MB_OK|MB_ICONSTOP "$(InUse)" /SD IDOK
      SetErrorLevel 1
      Abort
    ${EndIf}
    FileClose $0
  ${EndIf}
!macroend

Section
  SetShellVarContext current
  ; An in-app update starts setup just before the old tray process exits.
  ${GetParameters} $2
  StrCmp $2 "/UPDATE" 0 install
  ${If} ${FileExists} "$INSTDIR\ChaosLens.exe"
    StrCpy $1 40
    waitForExit:
    ClearErrors
    FileOpen $0 "$INSTDIR\ChaosLens.exe" a
    ${IfNot} ${Errors}
      FileClose $0
      Goto install
    ${EndIf}
    Sleep 150
    IntOp $1 $1 - 1
    IntCmp $1 0 install install waitForExit
  ${EndIf}
  install:
  !insertmacro CheckClosed
  SetOutPath "$INSTDIR"
  File "${SOURCE}\ChaosLens.exe"
  File "${SOURCE}\market.zip"
  File "${SOURCE}\README.md"
  File "${SOURCE}\LICENSE"
  SetOutPath "$INSTDIR\docs"
  File "${SOURCE}\docs\equipment.png"
  File "${SOURCE}\docs\currency.png"
  File "${SOURCE}\docs\runeshapes.png"
  SetOutPath "$INSTDIR\licenses"
  File "${SOURCE}\licenses\*.txt"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\ChaosLens.lnk" "$INSTDIR\ChaosLens.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "ChaosLens"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\ChaosLens.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  IfSilent done
  Exec '"$INSTDIR\ChaosLens.exe"'
  done:
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  !insertmacro CheckClosed
  Delete "$SMPROGRAMS\ChaosLens.lnk"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  Delete "$INSTDIR\ChaosLens.exe"
  Delete "$INSTDIR\market.zip"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\docs\equipment.png"
  Delete "$INSTDIR\docs\currency.png"
  Delete "$INSTDIR\docs\runeshapes.png"
  RMDir "$INSTDIR\docs"
  Delete "$INSTDIR\licenses\dotnet-desktop.txt"
  Delete "$INSTDIR\licenses\dotnet-runtime.txt"
  Delete "$INSTDIR\licenses\THIRD-PARTY-NOTICES.TXT"
  Delete "$INSTDIR\licenses\Exiled-Exchange-2.txt"
  Delete "$INSTDIR\licenses\RePoE-PoE2.txt"
  Delete "$INSTDIR\licenses\StashSage.txt"
  RMDir "$INSTDIR\licenses"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
