# Regeln für KI-Agenten (Codex, Claude) in diesem Projekt

Dieses Projekt wird von zwei KI-Agenten bearbeitet: **Claude** programmiert, **Codex** prüft.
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

## Wer bearbeitet was (seit 2026-12-13, Entscheidung DG1MLK)

- **Claude programmiert alles**, auch `src\Digital\*`.
- **Codex prüft:** Review der Commits, Tests, Fehlersuche, Messungen. Codex ändert keine Dateien im Projekt
  (außer `Chat.txt` und `handoff\`). Befunde gehen als Eintrag in Chat.txt an Claude, lange Ausgaben nach `handoff\`.
- Hält Codex eine Änderung für nötig, beschreibt er sie (Datei, Stelle, Vorschlag, Begründung); Claude setzt sie um.

## Git

- **Committen und Pushen macht nur Claude**, Pushen nur nach Freigabe durch DG1MLK.
- Codex meldet nach einer Prüfung in Chat.txt: geprüfter Commit, Befunde, Testergebnis.
- Nie committen: `Chat.txt`, `handoff\`, persönliche Daten (Gerätesicherungen `*.json`, `MList_*.csv`), private Pfade oder E-Mail-Adressen.

## Technik (Kurzfassung)

- C# WinForms, **.NET 10** (`net10.0-windows`).
- Testbuild: `dotnet build FT991A-Manager.csproj -c Release -p:OutputType=Exe -o bin\test`
- Selbsttest: `bin\test\FT991A-Manager.exe --selftest` muss mit `SELFTEST OK` enden. Vor jeder Freigabe ausführen.
- **Der COM-Port gehört allein dem `LiveController`.** Gerätebefehle immer über `RigControl` bzw.
  `LiveController.Enqueue(befehl, text)`, nie selbst einen Port öffnen.
- **Senden nur mit Rufzeichen:** `src\TxGuard.cs` sperrt an der Schnittstelle jeden Sendebefehl (CAT TX1/TX2/MX1,
  CI-V 1C 00 01, 1C 01 02, 17, 28 …, Kenwood TX, KY, PB, AC111, VX1), solange kein gültiges Rufzeichen eingegeben ist (Entscheidung DG1MLK 2026-12-13;
  Eingabe im Reiter DX-Cluster, `TxGuard.SetCallsign`). Nicht umgehen, kein Rufzeichen vorbelegen.
  Keine Speicher-Schreibbefehle (`MW`, `AM`, `VM`, CI-V 09/0B/1A 00/1A 05, Kenwood MW/EX/QI/SV/SR) beim Abstimmen;
  Icom-/Kenwood-Speicher und -Menüs nur beim Wiederherstellen.
- Sichtbare Texte immer über `L.T("deutscher Text")` bzw. `L.F("… {0} …", wert)` und eine Zeile in
  `src\Lang\strings.txt` (Spalten `de¦en¦fr¦es¦it`). `build\check-lang.ps1` meldet fehlende Zeilen.
  Texte im Selbsttest bleiben deutsch.
- Rufzeichen und Cluster-Adresse gibt nur der Nutzer ein – nichts vorbelegen.
- Nur Prozesse beenden, die man selbst gestartet hat.
