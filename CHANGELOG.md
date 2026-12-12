# Änderungen

Format nach [Keep a Changelog](https://keepachangelog.com/de/1.1.0/). Versionen: 0.0.01, 0.0.02, … aufsteigend.

## [0.0.02] – 2026-12-12

### Behoben
- Setup öffnet nach der Installation nicht mehr die README (Windows fragte nach einem Programm für .md-Dateien).
- Update-Dialog zeigt die Version im Format 0.0.02.

## [0.0.01] – 2026-12-12

### Neu
- Menü-Einstellungen (001–153, offizielle Bezeichnungen und Wertebereiche) und alle Speicherkanäle über CAT lesen, bearbeiten, als JSON sichern und zurückschreiben, mit Prüfung und Vergleich.
- Reiter **Live-Betrieb**: Speicher direkt am Gerät aufrufen, Funktionen des F(M-LIST)-Menüs (RF PWR, MIC GAIN, PROC, MIC-EQ, VOX, MONI, AGC, DNR, DNF, NB, NOTCH, CONT, APF, SQL, Ton, METER …) auf einer Seite, Favoriten-Kacheln, S-Meter.
- Automatische Erkennung des „Enhanced COM Port“ und der Baudrate.
- Design im Stil des FT-991A (Display-Farbe aus Menü 006).
- Windows-Setup mit Lizenzdialog, Update-Prüfung über GitHub Releases (mit SHA-256-Prüfung).
