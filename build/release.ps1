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

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll', '/r:System.Management.dll'
New-Item -ItemType Directory -Force bin, dist, 'bin\test' | Out-Null

# 1. Selbsttest (Konsolen-Build, nicht im Temp-Ordner)
& $csc /nologo /target:exe /codepage:65001 /out:bin\test\FT991A-Manager-Test.exe @refs src\*.cs
if ($LASTEXITCODE -ne 0) { throw 'Build (Test) fehlgeschlagen.' }
$test = & .\bin\test\FT991A-Manager-Test.exe --selftest
$test | Select-Object -Last 3 | ForEach-Object { Write-Host "   $_" }
if (-not ($test -contains 'SELFTEST OK')) { throw 'Selbsttest fehlgeschlagen.' }

# 2. Programm
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /out:bin\FT991A-Manager.exe `
    /win32icon:assets\app.ico /win32manifest:src\app.manifest @refs src\*.cs
if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }
Copy-Item LICENSE bin\LICENSE.txt -Force
Copy-Item NOTICE bin\NOTICE.txt -Force
Copy-Item README.md bin\README.md -Force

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
Compress-Archive -Path bin\FT991A-Manager.exe, bin\LICENSE.txt, bin\NOTICE.txt, bin\README.md -DestinationPath $zip

# 5. Prüfsummen (vom Update-Mechanismus geprüft)
$files = Get-ChildItem dist -File | Where-Object { $_.Name -like "*$version*" }
$files | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } |
    Set-Content dist\SHA256SUMS.txt -Encoding ascii
Write-Host "== Fertig:"
Get-ChildItem dist -File | ForEach-Object { Write-Host ("   {0,-45} {1,10:N0} Bytes" -f $_.Name, $_.Length) }
