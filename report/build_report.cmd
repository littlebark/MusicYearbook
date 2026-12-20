@echo off
rem MusicYearbook report builder
rem usage: build_report.cmd 2026 [--open]   |   build_report.cmd all
setlocal
set "HERE=%~dp0"
set "PY="

rem 1) 本目录 python.txt 里写死的解释器（可选）
if exist "%HERE%python.txt" set /p PY=<"%HERE%python.txt"

rem 2) 系统 Python 启动器 / python
if not defined PY (
  where py >nul 2>nul && set "PY=py -3"
)
if not defined PY (
  where python >nul 2>nul && set "PY=python"
)

rem 3) 兜底：Wrapped 时代留下的沙箱解释器
if not defined PY set "PY=C:\Users\bark\AppData\Local\Doubao\User Data\sandbox_runtime\bases\443d029cf52a32ab98529bf54f395ce1\python\python.exe"

%PY% "%HERE%build_report.py" %*
exit /b %errorlevel%
