@echo off
setlocal
cd /d "%~dp0"

rem Build with the C# compiler included in .NET Framework on Windows.
set "SHINE_CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%SHINE_CSC%" set "SHINE_CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%SHINE_CSC%" (
    echo .NET Framework C# compiler was not found.
    exit /b 1
)

"%SHINE_CSC%" /nologo /codepage:65001 /langversion:5 /target:winexe /platform:anycpu /optimize+ /win32manifest:app.manifest /out:KeyboardProfileSwitcher.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll src\WindowsHid.cs src\ProfileDevice.cs src\ProfileRules.cs src\ProfileSettings.cs src\FocusPolicy.cs src\NativeForeground.cs src\MainForm.cs src\Program.cs
if errorlevel 1 exit /b 1

echo Built KeyboardProfileSwitcher.exe v0.4.0-preview
endlocal
