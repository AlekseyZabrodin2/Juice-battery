param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "artifacts\publish"
$releasesDir = Join-Path $repoRoot "artifacts\releases"

Write-Host "1/2 Publishing Juice v$Version..."
dotnet publish (Join-Path $repoRoot "Juice.UI.Wpf\Juice.UI.Wpf.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -o $publishDir

Write-Host "2/2 Packing Velopack installer & delta packages..."
# Install CLI once if missing: dotnet tool install -g vpk
vpk pack `
    --packId Juice `
    --packTitle "Juice" `
    --packVersion $Version `
    --packDir $publishDir `
    --mainExe Juice.exe `
    --runtime win-x64 `
    --icon (Join-Path $repoRoot "Juice.UI.Wpf\Assets\Juice.ico") `
    --outputDir $releasesDir

Write-Host ""
Write-Host "Done! Upload everything from $releasesDir to GitHub Releases (tag v$Version):"
Get-ChildItem $releasesDir | Select-Object Name, Length
