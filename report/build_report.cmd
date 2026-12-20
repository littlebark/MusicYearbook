@echo off
rem MusicYearbook report builder
rem usage: build_report.cmd 2026   ^|   build_report.cmd all
rem exit codes: 9001 = python not found, other = python exit code
setlocal enabledelayedexpansion
set "HERE=%~dp0"
set "PY="

rem 1) user override: report\python.txt holds a full path to python.exe
if exist "%HERE%python.txt" (
  set /p PY=<"%HERE%python.txt"
  set "PY=!PY:"=!"
)

rem 2) python launcher / python on PATH
if not defined PY (
  where py >nul 2>nul && set "PY=py -3"
)
if not defined PY (
  where python >nul 2>nul && set "PY=python"
)
if not defined PY (
  where python3 >nul 2>nul && set "PY=python3"
)

rem 3) default install locations (per-user first, then machine-wide)
if not defined PY (
  for /d %%D in ("%LOCALAPPDATA%\Programs\Python\Python3*") do (
    if exist "%%D\python.exe" set "PY=%%D\python.exe"
  )
)
if not defined PY (
  for /d %%D in ("%ProgramFiles%\Python3*") do (
    if exist "%%D\python.exe" set "PY=%%D\python.exe"
  )
)

if not defined PY (
  echo [MusicYearbook] Python 3 not found.
  exit /b 9001
)

%PY% "%HERE%build_report.py" %*
exit /b %errorlevel%
