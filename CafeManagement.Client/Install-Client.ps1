param(
    [string]$ServerIP = ""
)

Write-Host "========================================="
Write-Host " Cafe Management Client Setup"
Write-Host "========================================="

if ([string]::IsNullOrWhiteSpace($ServerIP)) {
    $ServerIP = Read-Host "Masukkan IP Address dari Server (contoh: 192.168.1.10)"
}

if ([string]::IsNullOrWhiteSpace($ServerIP)) {
    Write-Host "IP Address tidak boleh kosong. Instalasi dibatalkan." -ForegroundColor Red
    exit
}

$baseUrl = "http://${ServerIP}:5032"

$appSettingsPath = Join-Path -Path $PSScriptRoot -ChildPath "appsettings.json"

if (Test-Path $appSettingsPath) {
    # Read the JSON file
    $json = Get-Content $appSettingsPath -Raw | ConvertFrom-Json
    
    # Update the BaseUrl
    if ($json.ServerSettings) {
        $json.ServerSettings.BaseUrl = $baseUrl
    } else {
        $json | Add-Member -Type NoteProperty -Name ServerSettings -Value @{ BaseUrl = $baseUrl }
    }

    # Save it back
    $json | ConvertTo-Json -Depth 10 | Set-Content $appSettingsPath -Encoding UTF8
    
    Write-Host ""
    Write-Host "Berhasil!" -ForegroundColor Green
    Write-Host "Server URL diatur ke: $baseUrl"
    Write-Host "Konfigurasi telah disimpan di appsettings.json."
} else {
    Write-Host "File appsettings.json tidak ditemukan di $appSettingsPath" -ForegroundColor Red
}

Write-Host "========================================="
Write-Host "Instalasi/Setup Selesai. Anda dapat menjalankan PMS sekarang."
