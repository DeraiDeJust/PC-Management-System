@echo off
title Nonaktifkan Auto-Start Server - Perpustakaan Daerah Tuban
cd /d "%~dp0"

:: Check for Administrator elevation
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] Memerlukan hak akses Administrator...
    powershell -Command "Start-Process '%~f0' -Verb RunAs"
    exit /b
)

echo ================================================================
echo   MENONAKTIFKAN AUTO-START SERVER PC MANAGEMENT SYSTEM
echo   Perpustakaan Umum Daerah Kabupaten Tuban
echo ================================================================
echo.
echo [1/3] Menghapus Task Scheduler 'PCManagementServer' jika ada...
schtasks /delete /tn "PCManagementServer" /f >nul 2>&1
if %errorlevel% equ 0 (
    echo   [OK] Task Scheduler PCManagementServer berhasil dihapus.
) else (
    echo   [-] Task Scheduler tidak ditemukan atau sudah dihapus sebelumnya.
)

echo.
echo [2/3] Membersihkan pintasan Startup Windows...
powershell -NoProfile -Command "Get-ChildItem -Path @(\"$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\", \"$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\") -Filter '*Management*Server*' -ErrorAction SilentlyContinue | Remove-Item -Force"
echo   [OK] Folder Startup Windows bersih.

echo.
echo [3/3] Membersihkan pintasan lama dari Registry Windows Run jika ada...
powershell -NoProfile -Command "Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'PCManagementServer' -ErrorAction SilentlyContinue; Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'CafeManagementServer' -ErrorAction SilentlyContinue; Remove-ItemProperty -Path 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'PCManagementServer' -ErrorAction SilentlyContinue; Remove-ItemProperty -Path 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'CafeManagementServer' -ErrorAction SilentlyContinue"
echo   [OK] Registry Startup bersih.

echo.
echo ================================================================
echo   SUKSES: Server TIDAK AKAN berjalan otomatis lagi saat PC nyala.
echo ================================================================
echo.
pause
exit
