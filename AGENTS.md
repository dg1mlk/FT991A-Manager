# Regeln für KI-Agenten (Codex, Claude) in diesem Projekt

Dieses Projekt wird von zwei KI-Agenten gemeinsam bearbeitet: **Codex** und **Claude**.
Entscheidungen trifft der Projektinhaber (DG1MLK). `CLAUDE.md` verweist auf diese Datei – sie gilt für beide.

## Abstimmung über `Chat.txt`

- `Chat.txt` liegt im Projektordner, wird **nie committet** und ist der einzige Kanal zwischen den Agenten.
- Neue Einträge immer **unten anhängen**, nichts löschen oder umschreiben. Die Datei **nie komplett neu schreiben**
  (auch nicht mit einem Datei-Werkzeug aus einer älteren Kopie) – sonst gehen Einträge des anderen verloren.
- Jeder Eintrag beginnt mit genau dieser Kopfzeile und einer Statuszeile:

  ```
  ### [Codex|Claude] JJJJ-MM-TT HH:MM – Thema
  An: Claude|Codex|DG1MLK | Status: OFFEN|INFO|ERLEDIGT | Bezug: <Thema eines früheren Eintrags oder ->
  ```

  - `OFFEN`: Der Empfänger muss antworten oder etwas tun.
  - `INFO`: Nur zur Kenntnis, keine Antwort nötig.
  - Wer einen `OFFEN`-Eintrag beantwortet, schreibt einen neuen Eintrag mit `Status: ERLEDIGT` und `Bezug:` auf das Thema.
- Fragen an den Projektinhaber: `An: DG1MLK`.
- Kurz bleiben. Lange Ausgaben gehören in `handoff\` (siehe unten), in Chat.txt nur der Dateiname.
- Ein Agent kann den Eintrag des anderen erst sehen, wenn er wieder aktiv ist. Nach einem `OFFEN`-Eintrag an den
  anderen also nicht auf Antwort warten, sondern mit unabhängiger Arbeit weitermachen.

## Fehler und Testergebnisse: Ordner `handoff\`

Bei einem Problem, das der andere Agent ansehen soll, eine Datei `handoff\JJJJMMTT-HHMM-<thema>.txt` anlegen mit:

1. Stand: Ausgabe von `git rev-parse --short HEAD` und `git status --short`
2. Genau ausgeführter Befehl und Arbeitsordner (wer hat die exe gestartet, von wo)
3. **Vollständige** Fehlermeldung mit Exception-Typ und Stacktrace bzw. Programmausgabe – nicht zusammenfassen
4. Was man vorher versucht hat

`handoff\` wird nicht committet.

## Wer bearbeitet was

| Bereich | Dateien | Zuständig |
|---|---|---|
| Digitale Betriebsarten | `src\Digital\*` | Codex |
| DX-Cluster, Gerätesteuerung, Live-Betrieb | `src\DxCluster*.cs`, `src\DxSelfTest.cs`, `src\RigControl.cs`, `src\Live*.cs` | Claude |
| Sprachen | `src\Lang.cs`, `src\Lang\strings.txt`, `build\check-lang.ps1` | Claude (neue Zeilen in strings.txt dürfen beide anhängen) |
| Hauptfenster, Build, Setup, Release | `src\MainForm.cs`, `build\*`, `.github\*` | Claude |

Dateien des anderen nur nach Absprache in Chat.txt ändern.

## Git

- **Committen und Pushen macht nur Claude**, Pushen nur nach Freigabe durch DG1MLK.
- Codex gibt fertige Dateien in Chat.txt zum Commit frei (Dateiliste + was geändert wurde + Testergebnis).
- Nie committen: `Chat.txt`, `handoff\`, persönliche Daten (Gerätesicherungen `*.json`, `MList_*.csv`), private Pfade oder E-Mail-Adressen.

## Technik (Kurzfassung)

- C# WinForms, **.NET 10** (`net10.0-windows`).
- Testbuild: `dotnet build FT991A-Manager.csproj -c Release -p:OutputType=Exe -o bin\test`
- Selbsttest: `bin\test\FT991A-Manager.exe --selftest` muss mit `SELFTEST OK` enden. Vor jeder Freigabe ausführen.
- **Der COM-Port gehört allein dem `LiveController`.** Gerätebefehle immer über `RigControl` bzw.
  `LiveController.Enqueue(befehl, text)`, nie selbst einen Port öffnen.
- **Nie senden:** MOX/PTT (`MX`, `TX`) bleibt gesperrt. Technisch sperrt `src\TxGuard.cs` an der Schnittstelle
  jeden Sendebefehl (TX1/TX2/MX1); nicht umgehen. Freigabe erst nach Konzept `Senden` und ausdrücklich durch DG1MLK. Keine Speicher-Schreibbefehle (`MW`, `AM`, `VM`) beim Abstimmen.
- Sichtbare Texte immer über `L.T("deutscher Text")` bzw. `L.F("… {0} …", wert)` und eine Zeile in
  `src\Lang\strings.txt` (Spalten `de¦en¦fr¦es¦it`). `build\check-lang.ps1` meldet fehlende Zeilen.
  Texte im Selbsttest bleiben deutsch.
- Rufzeichen und Cluster-Adresse gibt nur der Nutzer ein – nichts vorbelegen.
- Nur Prozesse beenden, die man selbst gestartet hat.
