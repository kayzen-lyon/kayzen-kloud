@echo off
REM Compilation et tests de Kayzen Kloud (journal dans artifacts\verif.log)
cd /d "%~dp0"
if not exist artifacts mkdir artifacts
echo === %date% %time% === > artifacts\verif.log
dotnet build KayzenKloud.slnx -c Debug -nologo -v q >> artifacts\verif.log 2>&1
echo BUILD_EXIT=%errorlevel% >> artifacts\verif.log
dotnet test KayzenKloud.slnx -c Debug --no-build -nologo -v q >> artifacts\verif.log 2>&1
echo TEST_EXIT=%errorlevel% >> artifacts\verif.log
echo FIN >> artifacts\verif.log
