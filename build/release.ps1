<#
.SYNOPSIS
  Baut ein komplettes Release des FT-991A Managers:
  Programm + Selbsttest, Windows-Setup (Inno Setup), portable ZIP und SHA256SUMS.txt.
  Ergebnis liegt in dist\. Wird lokal und vom GitHub-Workflow (.github\workflows\release.yml) verwendet.
#>
param(
    [string]$Iscc = ""
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# Version aus src\AssemblyInfo.cs
$version = [regex]::Match((Get-Content src\AssemblyInfo.cs -Raw), 'Version = "([\d\.]+)"').Groups[1].Value
if (-not $version) { throw 'Version in src\AssemblyInfo.cs nicht gefunden.' }
Write-Host "== FT-991A Manager $version"

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw '.NET 10 SDK nicht gefunden – winget install Microsoft.DotNet.SDK.10' }
New-Item -ItemType Directory -Force dist | Out-Null
foreach ($d in 'bin\app', 'bin\test') { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }

# 0. Übersetzungen vollständig?
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'check-lang.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Übersetzungen unvollständig (src\Lang\strings.txt).' }

# 1. Selbsttest (Konsolen-Variante, damit die Ausgabe lesbar ist)
& $dotnet build FT991A-Manager.csproj -c Release -p:OutputType=Exe -o bin\test --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build (Test) fehlgeschlagen.' }
$test = & .\bin\test\FT991A-Manager.exe --selftest
$test | Where-Object { $_ -match 'FEHLER|False' } | ForEach-Object { Write-Host "   $_" }
$test | Select-Object -Last 4 | ForEach-Object { Write-Host "   $_" }
if (-not ($test -contains 'SELFTEST OK')) { throw 'Selbsttest fehlgeschlagen.' }

# 2. Programm (framework-abhängig: benötigt die .NET 10 Desktop Runtime, das Setup prüft das)
& $dotnet publish FT991A-Manager.csproj -c Release -r win-x64 --self-contained false -o bin\app --nologo -v q -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }
Copy-Item LICENSE bin\app\LICENSE.txt -Force
Copy-Item NOTICE bin\app\NOTICE.txt -Force
Copy-Item README.md bin\app\README.md -Force
# 3. Setup
if (-not $Iscc) {
    $Iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw 'Inno Setup 6 (ISCC.exe) nicht gefunden – winget install JRSoftware.InnoSetup' }
& $Iscc /Qp "/DAppVersion=$version" build\setup.iss
if ($LASTEXITCODE -ne 0) { throw 'Setup-Erstellung fehlgeschlagen.' }

# 4. Portable ZIP
$zip = "dist\FT991A-Manager-$version-portable.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path bin\app\* -DestinationPath $zip

# 5. Prüfsummen (vom Update-Mechanismus geprüft)
$files = Get-ChildItem dist -File | Where-Object { $_.Name -like "*$version*" }
$files | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } |
    Set-Content dist\SHA256SUMS.txt -Encoding ascii
Write-Host "== Fertig:"
Get-ChildItem dist -File | ForEach-Object { Write-Host ("   {0,-45} {1,10:N0} Bytes" -f $_.Name, $_.Length) }
