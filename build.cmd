@echo off
rem Baut bin\FT991A-Manager.exe mit dem C#-Compiler von .NET Framework 4.8 (in Windows 10/11 enthalten).
rem Fuer ein komplettes Release (Selbsttest, Setup, ZIP, Pruefsummen): powershell -File build\release.ps1
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%~dp0bin" mkdir "%~dp0bin"
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /out:"%~dp0bin\FT991A-Manager.exe" ^
  /win32icon:"%~dp0assets\app.ico" /win32manifest:"%~dp0src\app.manifest" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Management.dll ^
  "%~dp0src\*.cs"
if errorlevel 1 (echo Build fehlgeschlagen. & exit /b 1)
echo Fertig: %~dp0bin\FT991A-Manager.exe
