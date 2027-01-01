@echo off
rem Builds the two halves of live DLSS 5. First run dlss5\server\build_worker.bat (or build.bat there), then: build.bat <that same folder>
rem live_helper.exe is the DLSS 5 worker for videos (DLSS5-Feeder, MIT license) plus helper.inc. NVIDIA's nvngx_dlssnr.dll is never part of it.
call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
cd /d "%~dp0"
cl /nologo /O1 /GS- /MT /LD game.cpp /link d3d11.lib dxguid.lib kernel32.lib user32.lib /OUT:live_game.dll || exit /b 1
set HOST=%~1\src\native\DLSS5-Feeder\host
powershell -NoProfile -Command "$s=[IO.File]::ReadAllText('%HOST%\qs-worker.cpp'); $s=$s.Replace('#include \"qs-fast.inc\"', '#include \"qs-fast.inc\"' + [Environment]::NewLine + '#include \"%~dp0helper.inc\"'.Replace('\\','/')); $a='    if (!InitDisguise()) return 1;'; $s=$s.Replace($a, '    if (argc > 3 && strcmp(argv[1], \"--live\") == 0) { wchar_t n[100]; MultiByteToWideChar(CP_UTF8, 0, argv[2], -1, n, 100); return RunLive(n, strtoul(argv[3], nullptr, 10)); }' + [Environment]::NewLine + $a); [IO.File]::WriteAllText('%HOST%\qs-live.cpp', $s)" || exit /b 1
cl /nologo /O2 /EHsc /W3 /MD /I"%~1\src\native\NVIDIA-DLSS\include" "%HOST%\qs-live.cpp" /Fe:live_helper.exe /link "%~1\src\native\NVIDIA-DLSS\lib\Windows_x86_64\x64\nvsdk_ngx_d.lib" version.lib kernel32.lib user32.lib gdi32.lib advapi32.lib ole32.lib shell32.lib
