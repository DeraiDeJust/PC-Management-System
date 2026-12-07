@echo off
title Konfigurasi Auto-Start Server & Watchdog - Perpustakaan Daerah Tuban
cd /d "%~dp0"

:: Check for Administrator elevation
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [INFO] Memerlukan hak akses Administrator...
    powershell -Command "Start-Process '%~f0' -Verb RunAs"
    exit /b
)

echo ================================================================
echo   MENGAKTIFKAN AUTO-START SERVER & WATCHDOG
echo   PC Management System - Perpustakaan Umum Daerah Kabupaten Tuban
echo ================================================================
echo.
echo [1/3] Menghapus task scheduler background lama jika ada...
schtasks /delete /tn "PCManagementServer" /f >nul 2>&1

echo [2/3] Mendaftarkan pintasan otomatis di folder Startup Windows...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$watchdogPath = '%~dp0PCManagement.Server.Watchdog.exe';" ^
    "$serverPath = '%~dp0PCManagement.Server.exe';" ^
    "$workDir = '%~dp0';" ^
    "if (Test-Path $watchdogPath) { $exePath = $watchdogPath; $desc = 'PC Management Server Watchdog (Perpustakaan Tuban)'; Write-Host '  [INFO] Menggunakan Server Watchdog Tray Daemon.' -ForegroundColor Cyan; } elseif (Test-Path $serverPath) { $exePath = $serverPath; $desc = 'PC Management System Server (Perpustakaan Tuban)'; } else { Write-Host '  [ERROR] File executable server tidak ditemukan di folder ini!' -ForegroundColor Red; exit 1 };" ^
    "$startupFolder = [Environment]::GetFolderPath('Startup');" ^
    "$shortcutPath = Join-Path $startupFolder 'PCManagementServer.lnk';" ^
    "$wsh = New-Object -ComObject WScript.Shell;" ^
    "$shortcut = $wsh.CreateShortcut($shortcutPath);" ^
    "$shortcut.TargetPath = $exePath;" ^
    "$shortcut.WorkingDirectory = $workDir;" ^
    "$shortcut.Description = $desc;" ^
    "$shortcut.WindowStyle = 1;" ^
    "$shortcut.Save();" ^
    "Write-Host '  [OK] Pintasan Startup berhasil dipasang di folder Startup Windows!' -ForegroundColor Green;" ^
    "$desktopFolder = [Environment]::GetFolderPath('Desktop');" ^
    "$desktopShortcutPath = Join-Path $desktopFolder 'PC Management Server.lnk';" ^
    "$desktopShortcut = $wsh.CreateShortcut($desktopShortcutPath);" ^
    "$desktopShortcut.TargetPath = $exePath;" ^
    "$desktopShortcut.WorkingDirectory = $workDir;" ^
    "$desktopShortcut.Description = $desc;" ^
    "$desktopShortcut.WindowStyle = 1;" ^
    "$desktopShortcut.Save();" ^
    "Write-Host '  [OK] Pintasan Desktop PC Management Server berhasil dibuat!' -ForegroundColor Green;"

echo [3/3] Membersihkan pintasan lama dengan nama lain jika ada...
powershell -NoProfile -Command "Get-ChildItem -Path @(\"$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\", \"$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup\") -Filter '*CafeManagement*' -ErrorAction SilentlyContinue | Remove-Item -Force"

echo.
echo ================================================================
echo   SUKSES: Server & Watchdog akan otomatis menyala saat login ke Windows.
echo   Ikon server akan tampil di System Tray (dekat jam Windows).
echo   Pustakawan terlindungi dari ketidaksengajaan menutup aplikasi server.
echo ================================================================
echo.
pause
exit
