Unicode true
!include MUI2.nsh
!include x64.nsh
Name "OMEGA SEARCH"
OutFile "shared\OmegaSearch-1.1-Setup.exe"
InstallDir "$PROGRAMFILES64\OMEGA SEARCH"
RequestExecutionLevel admin
SetCompressor /SOLID zlib
!define MUI_ICON "OmegaSearch\app.ico"
!define MUI_UNICON "OmegaSearch\app.ico"
!define MUI_WELCOMEPAGE_TEXT "Install OMEGA SEARCH and its local NTFS volume service.$\r$\n$\r$\nExit any running copy using Exit in its tray menu first.$\r$\n$\r$\nOMEGA SEARCH stores filenames and extracted document text on this PC in your local user profile."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TEXT "Open OMEGA SEARCH from the Start menu. The first scan runs in the background. Use Ctrl+Alt+F to return to search while OMEGA SEARCH is running."
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "64-bit Windows is required."
    Abort
  ${EndIf}
FunctionEnd
Section "OMEGA SEARCH and volume service"
  SectionIn RO
  SetRegView 64
  SetShellVarContext all
  StrCpy $INSTDIR "$PROGRAMFILES64\OMEGA SEARCH"
  nsExec::ExecToLog 'sc.exe stop OmegaSearch'
  Pop $0
  Sleep 1200
  SetOutPath "$INSTDIR"
  File /r /x "*.pdb" "omega-package\*.*"
  File "Guide.txt"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\OMEGA SEARCH" "DisplayName" "OMEGA SEARCH"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\OMEGA SEARCH" "DisplayVersion" "1.1.0"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\OMEGA SEARCH" "DisplayIcon" "$INSTDIR\OmegaSearch.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\OMEGA SEARCH" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  CreateShortcut "$SMPROGRAMS\OMEGA SEARCH.lnk" "$INSTDIR\OmegaSearch.exe"
  CreateShortcut "$SMPROGRAMS\OMEGA SEARCH Guide.lnk" "$INSTDIR\Guide.txt"
  nsExec::ExecToLog 'sc.exe create OmegaSearch binPath= "\"$INSTDIR\OmegaSearch.exe\" --service" start= auto DisplayName= "OMEGA SEARCH Volume Service"'
  Pop $0
  nsExec::ExecToLog 'sc.exe start OmegaSearch'
  Pop $0
  StrCmp $0 0 +2
  MessageBox MB_OK "The NTFS service could not start. OMEGA SEARCH will use normal folder scanning."
SectionEnd
Section "Desktop shortcut"
  SetShellVarContext all
  CreateShortcut "$DESKTOP\OMEGA SEARCH.lnk" "$INSTDIR\OmegaSearch.exe"
SectionEnd
Section "Start in the tray when Windows starts"
  SetRegView 64
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "OMEGA SEARCH" '"$INSTDIR\OmegaSearch.exe" --background'
SectionEnd
Section "Uninstall"
  SetShellVarContext all
  SetRegView 64
  StrCpy $INSTDIR "$PROGRAMFILES64\OMEGA SEARCH"
  nsExec::ExecToLog 'sc.exe stop OmegaSearch'
  Pop $0
  Sleep 1200
  nsExec::ExecToLog 'sc.exe delete OmegaSearch'
  Pop $0
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\OMEGA SEARCH"
  DeleteRegValue HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "OMEGA SEARCH"
  Delete "$DESKTOP\OMEGA SEARCH.lnk"
  Delete "$SMPROGRAMS\OMEGA SEARCH.lnk"
  Delete "$SMPROGRAMS\OMEGA SEARCH Guide.lnk"
  Delete "$INSTDIR\Guide.txt"
  Delete "$INSTDIR\Uninstall.exe"
  !include "remove.nsh"
  RMDir "$INSTDIR"
SectionEnd
