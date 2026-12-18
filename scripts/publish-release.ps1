param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "artifacts\publish"
$releasesDir = Join-Path $repoRoot "artifacts\releases"

Write-Host "1/3 Publishing Juice v$Version..."
dotnet publish (Join-Path $repoRoot "Juice.UI.Wpf\Juice.UI.Wpf.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -o $publishDir

Write-Host "2/3 Packing Velopack installer & delta packages..."
# Install CLI once if missing: dotnet tool install -g vpk
$iconPath = Join-Path $repoRoot "Juice.UI.Wpf\Assets\Juice.ico"
vpk pack `
    --packId Juice `
    --packTitle "Juice" `
    --packVersion $Version `
    --packDir $publishDir `
    --mainExe Juice.exe `
    --runtime win-x64 `
    --icon $iconPath `
    --outputDir $releasesDir

Write-Host "3/3 Building NSIS installer wrapper (with folder picker)..."
$makensis = (Get-Command makensis -ErrorAction SilentlyContinue)?.Source
if (-not $makensis) {
    $makensis = @("C:\Program Files (x86)\NSIS\makensis.exe", "C:\Program Files\NSIS\makensis.exe") |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1
}
if (-not $makensis) {
    throw "NSIS (makensis.exe) not found. Install NSIS or add makensis.exe to PATH."
}

$velopackSetup = Join-Path $releasesDir "Juice-win-Setup.exe"
$nsisOut = Join-Path $releasesDir "Juice-Installer.exe"
$nsisScript = Join-Path $repoRoot "installer\Juice-Installer.nsi"
& $makensis `
    "/DAPP_VERSION=$Version" `
    "/DVELOPACK_SETUP=$velopackSetup" `
    "/DOUT_FILE=$nsisOut" `
    "/DAPP_ICON=$iconPath" `
    $nsisScript
if ($LASTEXITCODE -ne 0) {
    throw "makensis failed with exit code $LASTEXITCODE"
}

Write-Host ""
Write-Host "Done! Upload everything from $releasesDir to GitHub Releases (tag v$Version):"
Get-ChildItem $releasesDir | Select-Object Name, Length
