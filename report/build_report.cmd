@echo off
rem MusicYearbook report builder - usage: build_report.cmd 2026 ^| all
setlocal
set "HERE=%~dp0"
set "PY="
if exist "%HERE%python.txt" set /p PY=<"%HERE%python.txt"
if not defined PY set "PY=C:\Users\bark\AppData\Local\Doubao\User Data\sandbox_runtime\bases\443d029cf52a32ab98529bf54f395ce1\python\python.exe"
if not exist "%PY%" set "PY=python"
"%PY%" "%HERE%build_report.py" %1
exit /b %errorlevel%
