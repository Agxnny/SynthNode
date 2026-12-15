# Builds the self-contained SynthNode desktop application and the Windows installer.
# Requirements: .NET 10 SDK and Inno Setup 6 (iscc.exe on PATH or in its default folder).
# Usage (repository root):  pwsh packaging/windows/build-installer.ps1 [-Version 0.1.0]
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\..\.."
$publish = Join-Path $root "artifacts\publish\win-x64"
$out = Join-Path $root "artifacts\installer"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish (Join-Path $root "src\desktop\SynthNode.Desktop\SynthNode.Desktop.csproj") `
  -c Release -r win-x64 --self-contained true -o $publish `
  -p:Version=$Version -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) { $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
if (-not (Test-Path $iscc)) { throw "Inno Setup 6 (ISCC.exe) not found. Install it from https://jrsoftware.org/isinfo.php" }
& $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" "/DOutputDir=$out" (Join-Path $PSScriptRoot "SynthNode.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
Get-ChildItem $out -Filter *.exe | ForEach-Object {
  $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  "$hash  $($_.Name)" | Tee-Object -FilePath "$($_.FullName).sha256"
}
