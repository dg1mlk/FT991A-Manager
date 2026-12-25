# Prüft, ob alle übersetzbaren Texte (L.T("…") / L.F("…")) in src\Lang\strings.txt stehen.
# Aufruf: powershell -File build\check-lang.ps1   (Exit-Code 1 bei fehlenden Übersetzungen)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$table = @{}
foreach ($line in [IO.File]::ReadAllLines((Join-Path $root 'src\Lang\strings.txt'), [Text.Encoding]::UTF8)) {
    if ($line.Length -eq 0 -or $line.StartsWith('#')) { continue }
    $cols = $line.Split([char]0x00A6)
    if ($cols.Length -ne 5) { Write-Host "Zeile hat $($cols.Length) statt 5 Spalten: $line"; $bad = $true; continue }
    $ph = ([regex]::Matches($cols[0], '\{\d(:[^}]*)?\}') | ForEach-Object Value | Sort-Object) -join ','
    for ($i = 1; $i -lt 5; $i++) {
        if (([regex]::Matches($cols[$i], '\{\d(:[^}]*)?\}') | ForEach-Object Value | Sort-Object) -join ',' -ne $ph) { Write-Host "Platzhalter passen nicht (Spalte $($i+1)): $line"; $bad = $true }
    }
    $table[$cols[0]] = $true
}
# Texte, die über Variablen übersetzt werden (L.T(variable))
$indirect = 'Senden','Empfang und Filter','FM, Relais und Anzeige','Lesen','Schreiben','Verbindungsprüfung','keine Antwort','Gerät aus','Port belegt','getrennt','Alle','KW','Alle Modi','Frequenz','Kommentar'
$missing = New-Object System.Collections.Generic.List[string]
Get-ChildItem (Join-Path $root 'src') -Recurse -Filter *.cs | ForEach-Object {
    $c = [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8)
    foreach ($m in [regex]::Matches($c, 'L\.[TF]\("((?:[^"\\]|\\.)*)"')) {
        $k = $m.Groups[1].Value
        if ($k -match '[A-Za-zÄÖÜäöüß]{2,}' -and -not $table.ContainsKey($k)) { $missing.Add("$($_.Name): $k") }
    }
}
foreach ($k in $indirect) { if (-not $table.ContainsKey($k)) { $missing.Add("(indirekt): $k") } }
$missing | Sort-Object -Unique | ForEach-Object { Write-Host "Ohne Übersetzung: $_" }
if ($bad -or $missing.Count -gt 0) { exit 1 }
Write-Host "Übersetzungen vollständig ($($table.Count) Texte, 5 Sprachen)."
