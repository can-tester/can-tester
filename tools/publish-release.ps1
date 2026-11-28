<#
.SYNOPSIS
  Buduje (i opcjonalnie publikuje na GitHub) wydanie CAN-Tester przez Velopack.

.EXAMPLE
  # tylko lokalnie:
  .\tools\publish-release.ps1 -Version 0.1.2

  # z wysylka na GitHub (feed aktualizacji):
  .\tools\publish-release.ps1 -Version 0.1.2 -RepoUrl https://github.com/USER/can-tester -Token $env:GITHUB_TOKEN -Publish
#>
param(
  [Parameter(Mandatory)] [string] $Version,
  [string] $RepoUrl = "",
  [string] $Token = $env:GITHUB_TOKEN,
  [switch] $Publish
)

$ErrorActionPreference = "Stop"
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Wersja musi byc X.Y.Z (np. 0.1.2)." }

$root       = Split-Path $PSScriptRoot -Parent
$appCsproj  = Join-Path $root "src\CanReaderFD.App\CanReaderFD.App.csproj"
$publishDir = Join-Path $root "publish"
$releasesDir= Join-Path $root "releases"
$vpk        = Join-Path $env:USERPROFILE ".dotnet\tools\vpk.exe"
if (-not (Test-Path $vpk)) { $vpk = "vpk" }

Write-Host "== Wydanie $Version ==" -ForegroundColor Cyan

# 1. wersja w csproj
(Get-Content $appCsproj -Raw) -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>" |
  Set-Content $appCsproj -Encoding utf8
Write-Host "[1] <Version>$Version</Version>"

# 2. (publish) pobierz poprzednie wydania dla delt
if ($Publish) {
  if (-not $RepoUrl) { throw "Do -Publish podaj -RepoUrl." }
  if (-not $Token)   { throw "Do -Publish podaj -Token (PAT) lub ustaw GITHUB_TOKEN." }
  Write-Host "[2] vpk download github (delty)..."
  & $vpk download github --repoUrl $RepoUrl --token $Token -o $releasesDir
  if ($LASTEXITCODE -ne 0) { Write-Host "   (brak poprzednich wydan - OK przy pierwszym)" -ForegroundColor Yellow }
}

# 3. publish self-contained
Write-Host "[3] dotnet publish..."
dotnet publish $appCsproj -c Release -r win-x64 --self-contained true -o $publishDir -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish nie powiodlo sie." }

# 4. pack
Write-Host "[4] vpk pack..."
$icon = Join-Path $root "src\CanReaderFD.App\Assets\app.ico"
$iconArg = @()
if (Test-Path $icon) { $iconArg = @("--icon", $icon) }
& $vpk pack --packId CAN-Tester --packVersion $Version --packDir $publishDir --mainExe CanReaderFD.exe `
  --packTitle "CAN_Tester_tomoff" --packAuthors tomoff --runtime win-x64 @iconArg -o $releasesDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack nie powiodlo sie." }

# 5. (publish) upload
if ($Publish) {
  Write-Host "[5] vpk upload github..."
  & $vpk upload github --repoUrl $RepoUrl --token $Token --publish `
    --releaseName "CAN-Tester by tomoff $Version" --tag "v$Version" -o $releasesDir
  if ($LASTEXITCODE -ne 0) { throw "vpk upload github nie powiodlo sie." }
  Write-Host "GOTOWE: opublikowano $Version na $RepoUrl" -ForegroundColor Green
} else {
  Write-Host "GOTOWE: instalator w $releasesDir\CAN-Tester-win-Setup.exe" -ForegroundColor Green
}
