@echo off
rem Double-click to build Elenchus, then start it.
powershell -NoProfile -Command "& '%~dp0build.ps1'; exit $LASTEXITCODE"
if errorlevel 1 (
  echo Build failed. Copy the errors above.
  pause
  exit /b 1
)
start "" "%~dp0publish\Elenchus.exe"
