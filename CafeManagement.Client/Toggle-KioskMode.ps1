param (
    [Switch]$Enable,
    [Switch]$Disable
)

$registryPath = "HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon"

if ($Enable) {
    # Pastikan aplikasi sudah di-build dan path-nya benar
    $appPath = "$PSScriptRoot\bin\Debug\net10.0-windows\PMS.exe"
    if (-Not (Test-Path $appPath)) {
        $appPath = "C:\Cafe-Management-main\Publish\Client\PMS.exe"
    }

    if (-Not (Test-Path $registryPath)) {
        New-Item -Path $registryPath -Force | Out-Null
    }

    Set-ItemProperty -Path $registryPath -Name "Shell" -Value $appPath
    Write-Host "✅ Kiosk Mode AKTIF! Pada saat login berikutnya, Windows tidak akan membuka Desktop, melainkan langsung membuka aplikasi CafeManagement." -ForegroundColor Green
    Write-Host "Path aplikasi: $appPath" -ForegroundColor Yellow
}
elseif ($Disable) {
    if (Test-Path $registryPath) {
        Remove-ItemProperty -Path $registryPath -Name "Shell" -ErrorAction SilentlyContinue
    }
    Write-Host "❌ Kiosk Mode NONAKTIF! Desktop Windows (explorer.exe) akan kembali normal saat login berikutnya." -ForegroundColor Cyan
}
else {
    Write-Host "Gunakan parameter -Enable atau -Disable."
    Write-Host "Contoh: .\Toggle-KioskMode.ps1 -Enable"
}

