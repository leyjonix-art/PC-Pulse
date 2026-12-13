param(
    [Parameter(Mandatory = $true)][string]$InnoCompiler,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = $PSScriptRoot
$publish = Join-Path $root 'publish\RiseMonitor'
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'src\Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$binary = Join-Path $publish 'RiseMonitor.exe'
if (-not (Test-Path -LiteralPath $binary)) { throw 'Önce build.ps1 ile derleyip test edin.' }
if ((Get-Item -LiteralPath $binary).VersionInfo.ProductVersion.Split('+')[0] -ne $version) { throw 'Derlenmiş uygulamanın sürümü kaynakla aynı değil.' }
foreach ($result in @('core-results.json', 'integration-results.json')) {
    $file = Join-Path $root ('dist\' + $result)
    if (-not (Test-Path -LiteralPath $file)) { throw 'Önce build.ps1 ile testleri çalıştırın.' }
    if ((Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).passed -le 0) { throw 'Test sonucu başarılı değil.' }
}
$compiler = (Resolve-Path -LiteralPath $InnoCompiler).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $output | Out-Null

# Include corresponding source, excluding local measurements, caches and build products.
$sourceZip = Join-Path $publish 'KaynakKod.zip'
$files = @()
foreach ($folder in @('src', 'third-party-source', 'installer')) {
    $files += Get-ChildItem -LiteralPath (Join-Path $root $folder) -Recurse -File -Force |
        Where-Object { $_.FullName.Substring($root.Length) -notmatch '\\(bin|obj|\.git|\.vs|node_modules)\\' }
}
foreach ($name in @('build.ps1', 'package.ps1', 'global.json', 'README.md', 'KULLANIM.md', 'LICENSE', '.gitignore')) {
    $files += Get-Item -LiteralPath (Join-Path $root $name) -Force
}
# Re-runnable UI checks only: no session tokens, screenshots or personal hardware data.
$files += Get-Item -LiteralPath (Join-Path $root 'verification\v211-browser.cjs')
$files += Get-Item -LiteralPath (Join-Path $root 'verification\v212-smoke.cjs')
$zipStream = [IO.File]::Open($sourceZip, [IO.FileMode]::Create)
$archive = [IO.Compression.ZipArchive]::new($zipStream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in ($files | Sort-Object FullName)) {
        $relative = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose(); $zipStream.Dispose() }
Copy-Item -LiteralPath (Join-Path $root 'KULLANIM.md') -Destination (Join-Path $publish 'KULLANIM.md') -Force

& $compiler ('/DPublishDir=' + $publish) ('/DOutputDir=' + $output) (Join-Path $root 'installer\RiseMonitor.iss')
if ($LASTEXITCODE -ne 0) { throw 'Kurulum paketi derlenemedi.' }
$portable = Join-Path $output 'Diviia_Monitor_Portable_x64.zip'
$portableStream = [IO.File]::Open($portable, [IO.FileMode]::Create)
$portableZip = [IO.Compression.ZipArchive]::new($portableStream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in (Get-ChildItem -LiteralPath $publish -Recurse -File | Sort-Object FullName)) {
        $relative = 'Diviia Monitor/' + $file.FullName.Substring($publish.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($portableZip, $file.FullName, $relative, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $portableZip.Dispose(); $portableStream.Dispose() }
$setup = Join-Path $output 'Diviia_Monitor_Setup_x64.exe'
$hashes = foreach ($file in @($setup, $portable)) { (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash + '  ' + [IO.Path]::GetFileName($file) }
[IO.File]::WriteAllLines((Join-Path $output 'SHA256SUMS.txt'), $hashes, [Text.Encoding]::UTF8)
Write-Host ('Dağıtıma hazır: ' + $output)
