param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Message = "Velo update"
)

$ErrorActionPreference = "Stop"
$cleanVer = $Version.TrimStart("v")
$tag = "v$cleanVer"

Write-Host "[*] Updating Velo.csproj version to $cleanVer..." -ForegroundColor Cyan
$csprojPath = Join-Path $PSScriptRoot "shell\Velo.csproj"
$csproj = Get-Content $csprojPath -Raw
$csproj = $csproj -replace "<Version>.*?</Version>", "<Version>$cleanVer</Version>"
Set-Content $csprojPath $csproj -Encoding UTF8

Write-Host "[*] Staging and committing changes..." -ForegroundColor Cyan
git add -A
git commit -m "$tag - $Message"

Write-Host "[*] Tagging $tag and pushing to GitHub (iansitooas/Velo)..." -ForegroundColor Cyan
git tag -f $tag
git push origin main --tags

Write-Host "[+] Pushed $tag! GitHub Actions will build and publish Velo-win-x64.zip automatically." -ForegroundColor Green
