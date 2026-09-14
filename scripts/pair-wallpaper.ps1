param(
    [string]$WallpaperPath = 'C:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\projects\myprojects\gta-vi-wallpaper'
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath (Join-Path $WallpaperPath 'conrad.js'))) {
    throw 'Le module Conrad doit être installé dans ce fond avant association.'
}
$conradDirectory = Join-Path $env:LOCALAPPDATA 'ConradSensor'
New-Item -ItemType Directory -Path $conradDirectory -Force | Out-Null
$tokenPath = Join-Path $conradDirectory 'wallpaper-token.txt'
if (-not (Test-Path -LiteralPath $tokenPath)) {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $token = [BitConverter]::ToString($bytes).Replace('-', '')
    [IO.File]::WriteAllText($tokenPath, $token)
}
$token = [IO.File]::ReadAllText($tokenPath).Trim()
$connection = @{ token = $token } | ConvertTo-Json -Compress
$target = Join-Path $WallpaperPath 'conrad-connection.js'
[IO.File]::WriteAllText($target, "// Association privée à ce PC. Ne pas publier ce fichier.`nwindow.CONRAD_CONNECTION = $connection;`n", (New-Object Text.UTF8Encoding $false))
Write-Host 'Fond GTA associé à Conrad Sensor sur ce PC.'
