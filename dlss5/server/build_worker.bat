@echo off
rem Builds the DLSS 5 worker from the MIT licensed source inside github.com/perseval-BLR/DLSS5-Video-Converter (cloned to %1\src) into %1\run.
rem The frame loop is swapped for the faster one in fast.inc (next to this file). It also fixes videos whose width isn't a multiple of 64.
rem You also need NVIDIA's own nvngx_dlssnr.dll in %1\run. With NVIDIA's nvngx_dlss.dll in %1\run\sr, videos smaller than 1080p come back as 1080p.
call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul 2>nul
cd /d %1 || exit /b 1
if not exist build mkdir build
if not exist run mkdir run
copy /y "%~dp0fast.inc" "src\native\DLSS5-Feeder\host\qs-fast.inc" >nul || exit /b 1
powershell -NoProfile -Command "$p='src\native\DLSS5-Feeder\host\dlss5-feed-host64.cpp'; $s=[IO.File]::ReadAllText((Resolve-Path $p)); $a='static int RunVideo()'; if (-not $s.Contains($a)) { exit 1 }; [IO.File]::WriteAllText((Join-Path (Get-Location) 'src\native\DLSS5-Feeder\host\qs-worker.cpp'), $s.Replace($a, '#include \"qs-fast.inc\"' + [Environment]::NewLine + 'static int RunVideoOriginal()'))" || exit /b 1
cl /nologo /O2 /EHsc /W3 /MD /Fo:"build\\" /I"src\native\NVIDIA-DLSS\include" "src\native\DLSS5-Feeder\host\qs-worker.cpp" /Fe:"run\nvngx.dll" /link "src\native\NVIDIA-DLSS\lib\Windows_x86_64\x64\nvsdk_ngx_d.lib" version.lib kernel32.lib user32.lib gdi32.lib advapi32.lib ole32.lib
