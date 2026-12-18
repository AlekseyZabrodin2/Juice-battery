; NSIS wrapper around Velopack Setup (Juice-win-Setup.exe).
; Gives the user a folder picker while keeping Velopack auto-updates intact.

Unicode True

!include "MUI2.nsh"

!ifndef APP_VERSION
  !define APP_VERSION "1.0.0"
!endif

!ifndef VELOPACK_SETUP
  !error "VELOPACK_SETUP must point to Juice-win-Setup.exe"
!endif

!ifndef OUT_FILE
  !define OUT_FILE "Juice-Installer.exe"
!endif

!ifndef APP_ICON
  !define APP_ICON "..\Juice.UI.Wpf\Assets\Juice.ico"
!endif

Name "Juice ${APP_VERSION}"
OutFile "${OUT_FILE}"
InstallDir "$LOCALAPPDATA\Juice"
RequestExecutionLevel user
SetCompressor /SOLID lzma

!define MUI_ICON "${APP_ICON}"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Установка Juice ${APP_VERSION}"
!define MUI_WELCOMEPAGE_TEXT "Мастер установит Juice на ваш компьютер.$\r$\n$\r$\nВы сможете выбрать папку установки на следующем шаге. Для работы автообновлений без прав администратора рекомендуется выбирать папку с правами записи (например, в профиле пользователя или на диске D:)."
!define MUI_DIRECTORYPAGE_TEXT_TOP "Выберите папку, в которую нужно установить Juice. Чтобы автообновления работали без запроса прав администратора, не выбирайте Program Files."
!define MUI_FINISHPAGE_TITLE "Установка Juice завершена"
!define MUI_FINISHPAGE_TEXT "Juice установлен в выбранную папку и готов к работе."
; Checkbox on the last page, checked by default. The app lives in <install dir>\current (Velopack layout).
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Запустить Juice"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchJuice

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_LANGUAGE "Russian"

Function LaunchJuice
  ExecShell "open" "$INSTDIR\current\Juice.exe"
FunctionEnd

Section "Установка Juice" SecMain
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"

  DetailPrint "Распаковка установщика Velopack..."
  File "/oname=Juice-win-Setup.exe" "${VELOPACK_SETUP}"

  DetailPrint "Установка Juice в $INSTDIR..."
  ExecWait '"$PLUGINSDIR\Juice-win-Setup.exe" --silent --installto "$INSTDIR"' $0

  IntCmp $0 0 done
    MessageBox MB_OK|MB_ICONSTOP "Не удалось установить Juice (код ошибки: $0).$\r$\nУбедитесь, что у вас есть права на запись в выбранную папку."
    Abort

  done:
SectionEnd
