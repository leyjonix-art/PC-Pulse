param([string]$Dotnet = 'dotnet', [string]$InnoCompiler, [switch]$NoRestore)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Push-Location $root
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    if (-not $NoRestore) {
        & $Dotnet restore 'src/RiseMonitor.sln' --locked-mode --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Paketler yüklenemedi.' }
    }
    & $Dotnet build 'src/RiseMonitor.sln' -c Release --no-restore --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }
    New-Item -ItemType Directory -Force -Path 'dist' | Out-Null
    & $Dotnet 'src/RiseMonitor.Tests/bin/Release/net10.0/RiseMonitor.Tests.dll' '--output=dist/core-results.json'
    if ($LASTEXITCODE -ne 0) { throw 'Doğrulama testleri başarısız.' }
    & $Dotnet 'src/RiseMonitor.IntegrationTests/bin/Release/net10.0-windows/RiseMonitor.IntegrationTests.dll' '--output=dist/integration-results.json'
    if ($LASTEXITCODE -ne 0) { throw 'Süreç ve Windows sayaç testleri başarısız.' }
    & $Dotnet publish 'src/RiseMonitor.App/RiseMonitor.App.csproj' -c Release -r win-x64 --self-contained true --no-restore -o 'publish/RiseMonitor' --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Dağıtım paketi hazırlanamadı.' }
    Copy-Item -LiteralPath 'KULLANIM.md' -Destination 'publish/RiseMonitor/KULLANIM.md'
    if ($InnoCompiler) {
        & (Join-Path $root 'package.ps1') -InnoCompiler $InnoCompiler
    }
    Write-Host 'Hazır: publish/RiseMonitor/RiseMonitor.exe'
} finally { Pop-Location }
