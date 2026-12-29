@echo off
setlocal
cd /d "%~dp0"
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist bin mkdir bin
"%FX%\csc.exe" /nologo /optimize+ /target:winexe /platform:x64 /out:bin\ContextMeter.exe /r:"%FX%\WPF\UIAutomationClient.dll" /r:"%FX%\WPF\UIAutomationTypes.dll" /r:"%FX%\WPF\WindowsBase.dll" ContextMeter.cs
if errorlevel 1 exit /b 1
start /wait "" "bin\ContextMeter.exe" --self-test
if errorlevel 1 exit /b 1
echo Build and self-tests passed.
