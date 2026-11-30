# Local Windows build: produces .\out\DiscPlayer.exe (single self-contained file)
# Requires: .NET 8 SDK (winget install Microsoft.DotNet.SDK.8) and 7-Zip (winget install 7zip.7zip)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not (Test-Path src/native/libmpv-2.dll)) {
    Write-Host "Downloading libmpv..."
    $rel = Invoke-RestMethod https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest
    $asset = $rel.assets | Where-Object { $_.name -match '^mpv-dev-x86_64-\d.*\.7z$' } | Select-Object -First 1
    Invoke-WebRequest $asset.browser_download_url -OutFile libmpv.7z
    $cmd = Get-Command 7z -ErrorAction SilentlyContinue
    if ($cmd) { $7z = $cmd.Source } else { $7z = "$env:ProgramFiles\7-Zip\7z.exe" }
    & $7z e libmpv.7z libmpv-2.dll -osrc/native -y
    Remove-Item libmpv.7z
}

dotnet publish src/DiscPlayer.csproj -c Release -o out
Write-Host "`nDone: $PSScriptRoot\out\DiscPlayer.exe"
