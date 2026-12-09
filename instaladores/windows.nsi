Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
Name "IdlePanel"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\IdlePanel"
RequestExecutionLevel user
SetCompressor /SOLID lzma
!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\IdlePanel"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "IdlePanel"
VIAddVersionKey "CompanyName" "Jad Labs"
VIAddVersionKey "FileDescription" "Instalador do IdlePanel"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Jad Labs"

!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\IdlePanel.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Abrir o IdlePanel"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

!macro CheckRunning
  check:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\JadLabs.PainelPokeIdle") p.r0'
  StrCmp $0 0 done
  System::Call 'kernel32::CloseHandle(p r0)'
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Feche o IdlePanel para continuar." /SD IDCANCEL IDRETRY check
  Abort
  done:
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "O IdlePanel precisa do Windows de 64 bits." /SD IDOK
    Abort
  ${EndIf}
  !insertmacro CheckRunning
FunctionEnd

Function un.onInit
  !insertmacro CheckRunning
FunctionEnd

!ifndef SEP
  !define SEP "\"
!endif

Section
  SetOutPath "$INSTDIR"
  File "${PAYLOAD}${SEP}IdlePanel.exe"
  File "${PAYLOAD}${SEP}IdlePanel.exe.config"
  File "${PAYLOAD}${SEP}Microsoft.Web.WebView2.Core.dll"
  File "${PAYLOAD}${SEP}Microsoft.Web.WebView2.WinForms.dll"
  SetOutPath "$INSTDIR\runtimes\win-x64\native"
  File "${PAYLOAD}${SEP}runtimes${SEP}win-x64${SEP}native${SEP}WebView2Loader.dll"
  SetOutPath "$INSTDIR\Licencas"
  File "${PAYLOAD}${SEP}Licencas${SEP}WebView2.txt"
  File "${PAYLOAD}${SEP}Licencas${SEP}IdlePanel.txt"
  File "${PAYLOAD}${SEP}Licencas${SEP}Terceiros.md"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Desinstalar.exe"
  CreateShortcut "$SMPROGRAMS\IdlePanel.lnk" "$INSTDIR\IdlePanel.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "IdlePanel"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "Jad Labs"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\IdlePanel.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Desinstalar.exe"'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Delete "$SMPROGRAMS\IdlePanel.lnk"
  Delete "$INSTDIR\IdlePanel.exe"
  Delete "$INSTDIR\IdlePanel.exe.config"
  Delete "$INSTDIR\Microsoft.Web.WebView2.Core.dll"
  Delete "$INSTDIR\Microsoft.Web.WebView2.WinForms.dll"
  Delete "$INSTDIR\runtimes\win-x64\native\WebView2Loader.dll"
  Delete "$INSTDIR\Licencas\WebView2.txt"
  Delete "$INSTDIR\Licencas\IdlePanel.txt"
  Delete "$INSTDIR\Licencas\Terceiros.md"
  Delete "$INSTDIR\Extensoes\Hunt-for-PokeIdle-1.0.20.zip"
  Delete "$INSTDIR\Extensoes\Auto-Hunt-for-PokeIdle-1.1.1.zip"
  Delete "$INSTDIR\Desinstalar.exe"
  RMDir "$INSTDIR\runtimes\win-x64\native"
  RMDir "$INSTDIR\runtimes\win-x64"
  RMDir "$INSTDIR\runtimes"
  RMDir "$INSTDIR\Licencas"
  RMDir "$INSTDIR\Extensoes"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
SectionEnd
