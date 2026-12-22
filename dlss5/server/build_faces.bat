@echo off
rem Builds faces.exe, the face finder. It only uses what is part of Windows (and the Windows SDK to build it).
rem   build_faces.bat C:\QSBuild\dlss5\run
set N=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
set W=
for /d %%d in ("%ProgramFiles(x86)%\Windows Kits\10\UnionMetadata\10.*") do if exist "%%d\Windows.winmd" set "W=%%d\Windows.winmd"
if "%W%"=="" echo The Windows SDK is missing & exit /b 1
"%N%\csc.exe" /nologo /optimize /platform:x64 /out:"%~1\faces.exe" /r:"%W%" /r:"%N%\System.Runtime.WindowsRuntime.dll" /r:"%N%\System.Runtime.dll" /r:"%N%\System.Runtime.InteropServices.WindowsRuntime.dll" "%~dp0faces.cs"
