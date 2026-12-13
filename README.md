# FT-991A Manager

Windows-Programm (C#, .NET 10) für den Yaesu FT-991A. Es kann Menü-Einstellungen und Speicherkanäle über CAT (USB) **lesen, anzeigen, bearbeiten, als Datei speichern und zurück ins Gerät schreiben**.

## Start

**Installation:** `FT991A-Manager-Setup-x.y.zz.exe` von [dg1mlk.de](https://dg1mlk.de/software.html) ausführen (ohne Administratorrechte möglich). Alternativ die portable ZIP entpacken. Benötigt wird die kostenlose [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64); das Setup prüft das und öffnet bei Bedarf die Download-Seite. Eine Sicherungsdatei kann man auch einfach auf das Fenster ziehen.

**Updates:** Das Programm prüft beim Start (höchstens einmal am Tag) über dg1mlk.de auf eine neue Version und bietet sie oben rechts an. Das Setup wird vor dem Ausführen per SHA-256 geprüft. Abschaltbar unter **Info**.

**Selbst bauen** (.NET 10 SDK): `build.cmd` (nur Programm) oder `powershell -File build\release.ps1` (Selbsttest, Setup mit Inno Setup 6, ZIP, Prüfsummen → `dist\`). Ein Git-Tag `v0.0.02` erzeugt über GitHub Actions automatisch ein Release.

**Sprachen:** Deutsch, English, Français, Español, Italiano – Knopf 🌐 oben rechts (nach Neustart wirksam). Die Übersetzungen stehen in `src/Lang/strings.txt` (Spalten durch `¦` getrennt); `build\check-lang.ps1` meldet fehlende Texte.

**Lizenz:** ab Version 0.0.03 kostenlos nutzbar, alle Rechte vorbehalten (siehe `LICENSE`); Versionen bis 0.0.02 erschienen unter Apache-2.0. Yaesu und FT-991A sind Marken der Yaesu Musen Co., Ltd.; dies ist kein offizielles Yaesu-Produkt.

## Live-Betrieb (erster Reiter)

Während des Funkbetriebs lassen sich Speicher und Funktionen direkt vom PC aus bedienen – ohne am Gerät durch die Seiten des Funktionsmenüs (Taste **F (M-LIST)**) zu blättern.

* **Display oben:** VFO / MEM / MT (Memory Tune), Kanal, Frequenz, Mode, S-Meter und Sendeleistung – laufend vom Gerät gelesen.
* **Speicher (links):** Klick auf einen Kanal ruft ihn am Gerät auf (`MC`), ▲/▼ schaltet weiter (`CH`). Filter nach Band. Die Liste stammt aus der geöffneten Sicherung bzw. aus „Aus Gerät lesen“.
* **Funktionen (rechts), alle auf einer Seite:** Senden (RF PWR, MIC GAIN, PROC, MIC-EQ, VOX, MONI), Empfang und Filter (AGC, DNR, DNF, NB, NOTCH, CONT, APF, NAR, IPO/AMP, ATT), FM/Relais (SQL, Ton-Modus, Tonfrequenz, Ablage, METER, Tuner) und CW (KEYER, BK-IN, SPEED, PITCH). Schalter per Klick, Pegel per Schieberegler oder Mausrad. Suchfeld oben rechts.
* **Favoriten:** Rechtsklick auf eine Funktion legt sie als große Kachel oben ab (wie die vier Hauptbedientasten am Gerät).
* **MOX ist gesperrt** – das Programm sendet nie selbst. Der Tuner wird nur ein-/ausgeschaltet, nicht abgestimmt (das würde senden).
* Solange Live läuft, ist der COM-Port belegt. **„Live pausieren“** gibt ihn frei, z. B. für WSJT-X. Beim Lesen/Schreiben der Sicherung pausiert Live automatisch.

## DX-Cluster

* **Cluster** als `host:port` eintragen (z. B. `dxc.ve7cc.net:23`) und das **eigene Rufzeichen** – damit meldet sich das Programm an. Es ist nichts vorbelegt.
* Meldungen erscheinen laufend, neueste oben; Filter nach Band, Betriebsart (CW, SSB, FT8, FT4, RTTY, PSK, Digital, FM) und Rufzeichen. Rechts die Cluster-Konsole für eigene Befehle (z. B. `sh/dx 50`).
* **Klick auf eine Meldung** stellt den FT-991A ein (Live-Betrieb muss laufen): Frequenz (`FA`) und Betriebsart (`MD`). FT8/FT4 auf die übliche Dial-Frequenz in DATA-USB, PSK 1 kHz tiefer, RTTY in RTTY-LSB, CW in CW-U, SSB unter 10 MHz LSB, sonst USB. Steht das Gerät im Speicherbetrieb, wird vorher in den VFO gewechselt (`MA`) – es wird kein Speicherkanal überschrieben.

## Digital

Empfang digitaler Betriebsarten über die USB-Soundkarte des FT-991A („USB Audio CODEC“), übernommen aus dem Shortwave Decoder: Spektrum, automatische Erkennung der Betriebsart, Decoder für CW, RTTY, Wetterfax, SSTV und WSPR mit Text- und Bildanzeige. Das Programm sendet dabei nicht.

## Verbindung (Knopf „Verbindung“)

* Der **„Enhanced COM Port“** des FT-991A wird anhand des Windows-Gerätenamens automatisch erkannt und ausgewählt. Das gilt auch, wenn das USB-Kabel später eingesteckt wird. Beim Start wird die Verbindung automatisch geprüft und der Live-Betrieb gestartet (● grün = verbunden).
* Antwortet das Gerät nicht, probiert das Programm selbständig alle Baudraten (4800/9600/19200/38400) durch und übernimmt die passende.
* Port, Baudrate, Stoppbits und Simulation stehen im Dialog **„Verbindung“** – nötig nur, wenn die Automatik nicht klappt.
* Das Programm verwendet das Design des FT-991A (Akzent in der Display-Farbe aus Menü 006).

* **COM-Port:** Der USB-Treiber legt zwei Ports an. Für CAT ist der **„Enhanced COM Port“** zuständig (siehe Geräte-Manager).
* **Baud:** muss zu Menü **031 CAT RATE** passen (ab Werk 4800). Stoppbits: 1. Wenn keine Antwort kommt, 2 ausprobieren.
* Andere CAT-Programme (WSJT-X, Logprogramm, ADMS) vorher schließen.
* Mit **„Simulation“** lässt sich alles ohne Funkgerät ausprobieren.

## Arbeitsablauf

1. **⬇ Aus Gerät lesen.** Holt Menüs und/oder Kanäle in die Tabellen (dauert etwa 1–2 Minuten). Im Protokoll unten steht jeder gelesene Menüpunkt bzw. Kanal einzeln.
2. **Ansehen und bearbeiten**, direkt in den Tabellen:
   * **Speicherkanäle:** Frequenz (z. B. `145,500`), Mode, Name (max. 12 Zeichen), Relais-Ablage, Ton-Modus, Clarifier. In einen leeren Kanal genügt eine Frequenz; Mode und Ablage werden dann sinnvoll vorbelegt.
     Per Rechtsklick lassen sich Kanäle kopieren, in markierte Kanäle einfügen, leeren oder auf den Ausgangszustand zurücksetzen.
   * **Menü-Einstellungen:** Nummer, Bezeichnung, Wert, und daneben der ursprüngliche Wert. Die Werte stehen im CAT-Format (siehe CAT-Handbuch, Befehl `EX`). Die Länge des Werts muss gleich bleiben.
   * **Gelb** = geändert, **Rot** = ungültig (der Tooltip zeigt den Grund). Mit „Suchen“, „Nur belegte“ bzw. „Nur geänderte“ lässt sich filtern.
3. **💾 Speichern** (Strg+S) als `.json`. Standardordner: *Dokumente\FT991A-Backup*. **Kanalliste als CSV** exportiert die Kanäle zum Ansehen in Excel.
4. **⬆ Ins Gerät schreiben:**
   * Vorher wird automatisch der aktuelle Gerätezustand gesichert (*Dokumente\FT991A-Backup\Automatisch*).
   * Geschrieben werden nur Werte, die im Gerät anders sind. Jeder geschriebene Wert wird zur Kontrolle zurückgelesen, und das Protokoll zeigt „alt → neu ✓“.
   * Die Menüs **031–033** (CAT RATE/TOT/RTS) werden nie geschrieben, damit die Verbindung nicht abreißt.

## Grenzen der CAT-Schnittstelle

* **CTCSS-Tonfrequenz und DCS-Code je Kanal** sind über CAT nicht zugänglich. Nur der Ton-Modus wird übertragen.
* **Kanäle löschen** geht über CAT nicht. Ein geleerter Kanal wird beim Schreiben gemeldet und muss am Gerät gelöscht werden.
* QMB, Sprachspeicher und CW-Speichertexte werden nicht übertragen.

Für ein vollständiges 1:1-Abbild gibt es am Gerät zusätzlich die SD-Karten-Sicherung (MENU → SD CARD).

## Menü-Bezeichnungen

Die Bezeichnungen und Wertebereiche aller 153 Menüpunkte stammen aus dem offiziellen *FT-991A CAT Operation Reference Manual*. In der Spalte **Bedeutung** steht der Klartext des eingestellten Werts (z. B. `3 → ELEKEY-B`).

Die Bezeichnungen der Menüpunkte sind im Programm hinterlegt. Weichen einzelne Bezeichnungen von deinem Gerät ab (Firmware-Stand), kannst du sie mit einer Datei `menu_names.txt` neben der EXE korrigieren:

```
# Nummer=Bezeichnung
154=PRT/WIRES FREQ
```
