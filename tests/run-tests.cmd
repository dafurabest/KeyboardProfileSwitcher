@echo off
setlocal
cd /d "%~dp0.."

set "SHINE_CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%SHINE_CSC%" set "SHINE_CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%SHINE_CSC%" (
    echo .NET Framework C# compiler was not found.
    exit /b 1
)

"%SHINE_CSC%" /nologo /codepage:65001 /langversion:5 /target:exe /out:tests\Tests.exe /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll src\WindowsHid.cs src\ProfileDevice.cs src\ProfileRules.cs src\ProfileSettings.cs src\FocusPolicy.cs src\NativeForeground.cs tests\Tests.cs
if errorlevel 1 exit /b 1
tests\Tests.exe
exit /b %errorlevel%
