# Anleitung FT-991A Managernur seine festen Stufen. Neben den Knöpfen steht der Bereich, der gerade gilt.
- **SSB:** schmal (NAR an) 200 – 1800 Hz, breit 1800 – 3200 Hz.
- **CW, RTTY und DATA:** schmal 50 – 500 Hz, breit 500 – 3000 Hz.
## Überblick
Der FT-991A Manager bedient und sichert den Yaesu FT-991A über das USB-Kabel (CAT-Schnittstelle).

Was das Programm kann:
- **Live-Betrieb:** Speicherkanäle aufrufen und alle wichtigen Funktionen (Filter, DNR, ATT, Leistung, CW …) vom PC aus schalten.
- **DX-Cluster:** DX-Meldungen empfangen und per Klick die Frequenz einstellen.
- **Digital:** CW, RTTY, Wetterfax, SSTV und WSPR über die USB-Soundkarte des Geräts dekodieren.
- **KW-Hörplan:** deutschsprachige Kurzwellensendungen anzeigen und per Klick einstellen.
- **Speicherkanäle und Menü-Einstellungen:** aus dem Gerät lesen, bearbeiten, als Datei sichern und zurückschreiben.

Das Programm sendet nie selbst: MOX/PTT ist gesperrt. Mehr dazu im Kapitel „Sicherheit“.

Die Reiter oben wählen den Bereich. Rechts in der Reiterzeile stehen „Verbindung“, Sprache (🌐), „Hilfe“ und „Info“. Unten läuft das Protokoll mit allen Meldungen.

## Installation und Updates
**Installieren:** `FT991A-Manager-Setup-….exe` von dg1mlk.de ausführen. Administratorrechte sind nicht nötig. Das Programm braucht die kostenlose **.NET 10 Desktop Runtime** (x64); fehlt sie, öffnet das Setup die Download-Seite.

**USB-Treiber:** Für den FT-991A muss der Yaesu-USB-Treiber (Silicon Labs CP210x) installiert sein. Er legt zwei COM-Ports an; das Programm verwendet den „Enhanced COM Port“.

**Updates:**
- Das Programm sieht beim Start und danach alle 3 Stunden auf dg1mlk.de nach einer neuen Version.
- Gibt es eine, erscheint oben rechts ein Update-Knopf und einmal das Update-Fenster mit den Änderungen.
- „Jetzt installieren“ lädt das Setup, prüft die SHA-256-Prüfsumme und startet es.
- Läuft gerade ein Lese- oder Schreibvorgang am Gerät, wartet der Hinweis, bis er fertig ist.
- Nach dem Update zeigt das Programm einmal „Neu in Version …“.
- Abschalten lässt sich die automatische Suche unter **Info**. Dort gibt es auch „Jetzt nach Updates suchen“.

**Eigene Daten** liegen in `%APPDATA%\FT991A-Backup` (Einstellungen, DX-Cluster-Zugang, KW-Sendeplan mit Senderstandorten, eigener Locator, letzte Frequenz je Band). Sicherungen landen standardmäßig in `Dokumente\FT991A-Backup`. Eine Deinstallation lässt beides stehen.

## Verbindung zum Gerät
Normalerweise ist nichts einzustellen:
- Beim Start sucht das Programm den „Enhanced COM Port“ des FT-991A, prüft die Verbindung und startet den Live-Betrieb.
- Wird das USB-Kabel später eingesteckt, erkennt es das ebenfalls.
- Antwortet das Gerät nicht, probiert es die Baudraten 4800, 9600, 19200 und 38400 durch und übernimmt die passende.
- Der Punkt im Knopf **„Verbindung“** zeigt den Zustand: grün = verbunden.

**Manuell einstellen** (Knopf „Verbindung“), nur wenn die Automatik nicht klappt:
- **COM-Port:** im Windows-Geräte-Manager unter „Anschlüsse“ der „Enhanced COM Port“.
- **Baudrate:** muss zu Menü **031 CAT RATE** am Gerät passen (ab Werk 4800; 38400 empfohlen).
- **Stoppbits:** 1; wenn keine Antwort kommt, 2 ausprobieren.
- **Simulation:** alles ohne Funkgerät ausprobieren.

**Andere CAT-Programme** (WSJT-X, Logbuch, ADMS) können den COM-Port nicht gleichzeitig benutzen. Entweder diese vorher schließen oder im Reiter Live-Betrieb **„Live pausieren“** drücken; dann ist der Port frei.

## Kopfbereich
Oben im Fenster zeigt das Programm laufend den Zustand des Geräts:
- **Frequenzanzeige:** VFO, MEM oder MT (Memory Tune), Kanal, Frequenz und Betriebsart.
- **S-Meter:** vier Ansichten (klassisch beleuchtet, dunkel mit Zahlenwert, Doppelskala S/PO, Kantenzeiger) und „Balken“. Ein **Doppelklick** schaltet weiter, die Wahl bleibt gespeichert. Beim Senden zeigt es Ausgangsleistung und SWR.
- **PO, SWR und ALC** als Balken.
- **NF-Spektrum mit Wasserfall** (0–3 kHz aus dem USB-Audio). Ein Klick schaltet es ein oder aus.
- **Audio-Scope** rechts daneben: Oszilloskop, NF-Kurve, NF-Pegel mit Spitzenwert oder Equalizer (LED-Balken). In AM und FM reichen Spektrum, Kurve und Equalizer bis 5 kHz, sonst bis 3 kHz. Ein **Doppelklick** schaltet weiter, die Wahl bleibt gespeichert. Im Oszilloskop stellt das **Mausrad** die Zeitbasis ein (von wenigen bis über 100 ms, je nach Breite der Anzeige); die Zeitspanne steht in der Beschriftung.
- **Empfängerleiste** darunter: AF GAIN, Rauschsperre (SQL), **Stumm** (durchgestrichener Lautsprecher), ATT, IPO/AMP, NAR, Bandbreite (BW), NOTCH, DNF, DNR und NB mit ihren Stufen – in jedem Reiter erreichbar. Schalter sind blau, wenn sie eingeschaltet sind; IPO/AMP zeigt die aktive Stufe.

**Frequenz und Betriebsart direkt in der Anzeige:**
- **Klick auf die Frequenz** öffnet ein Eingabefeld. Eingabe z. B. `7074` (kHz), `7,074` oder `145.500` (MHz), `14.230,5` (kHz) oder mit Einheit (`7074 kHz`). **Enter** stellt ein, **Esc** bricht ab.
- **Mausrad über einer Ziffer** stimmt in deren Schritt ab – über der letzten Ziffer 10 Hz, über den kHz-Stellen 1, 10 oder 100 kHz usw. Neben den Ziffern gilt 1 kHz.
- **Klick auf die Betriebsart** (rechts, mit ▾) öffnet die Auswahl: LSB, USB, CW-U, CW-L, FM, FM-N, AM, AM-N, RTTY-LSB, RTTY-USB, DATA-LSB, DATA-USB, DATA-FM, C4FM.
- Steht das Gerät auf einem Speicherkanal, schaltet das Programm vorher in den VFO. Der Speicherkanal bleibt unverändert.
- Angenommen werden nur Frequenzen im Empfangsbereich des FT-991A (0,03–56 MHz, 118–164 MHz, 420–470 MHz).

Bei schmalem Fenster bleibt nur das S-Meter sichtbar. Die Farben folgen der Display-Farbe des Geräts (Menü 006 DISPLAY COLOR).

## Live-Betrieb
Im ersten Reiter bedienst du das Gerät während des Funkbetriebs vom PC aus.

**Frequenz und Betriebsart (oben rechts):**
- Frequenz eingeben (wie in der Kopfanzeige) und **Enter** oder **„Einstellen“**.
- **− / +** stimmt um die gewählte Schrittweite ab (10 Hz bis 100 kHz); im Eingabefeld gehen auch die **Pfeiltasten ↑ ↓**.
- Rechts daneben wählen zwei Auswahlfelder **Band** und **Betriebsart**. Die Frequenz bleibt beim Umschalten der Betriebsart exakt.
- **▾** blendet zusätzlich die Knopfreihen für alle Betriebsarten und Bänder ein, **▴** wieder aus.
- Ein Band (160 m bis 70 cm) springt – auf die dort zuletzt benutzte Frequenz und Betriebsart, beim ersten Mal auf einen üblichen Startwert (z. B. 40 m: 7,100 MHz LSB).
- Aktuelle Betriebsart und aktuelles Band sind blau hervorgehoben.

**Filter (zweite Spalte der Funktionen):**
- **Bandbreite:** **−** und **+** stellen die nächste Stufe des Geräts ein, **„Standard“** die Grundeinstellung der Betriebsart. Beliebige Werte nimmt das FT-991A nicht an, nur seine festen Stufen. Neben den Knöpfen steht der Bereich, der gerade gilt.
- **SSB:** schmal (NAR an) 200 – 1800 Hz, breit 1800 – 3200 Hz.
- **CW, RTTY und DATA:** schmal 50 – 500 Hz, breit 500 – 3000 Hz.
- **NAR** schaltet zwischen schmalen und breiten Stufen um. Am Ende einer Reihe wechselt **−** bzw. **+** von selbst ins andere Filter.
- **AM und FM** haben keine einstellbare Bandbreite, nur schmal (NAR, AM-N, FM-N) oder breit.
- **IF-Shift** verschiebt den Durchlassbereich um bis zu ±1200 Hz in 20-Hz-Schritten. **„0“** stellt ihn zurück.
- Feiner beschneiden lässt sich der Ton mit den Menüpunkten **LCUT/HCUT** (je Betriebsart, 50-Hz-Schritte) im Reiter Menü-Einstellungen.

**Speicher (links):**
- Ein Klick auf einen Kanal ruft ihn am Gerät auf.
- „▲ Kanal“ und „▼ Kanal“ schalten weiter.
- Über dem Kanal-Verzeichnis lässt sich nach Band filtern.
- Die Liste stammt aus der geöffneten Sicherung oder aus „Aus Gerät lesen“ (Reiter Speicherkanäle).

**Funktionen (rechts, vier Spalten):**
- **Empfang:** AF GAIN, DNR- und NB-Stufe; AGC, IPO/AMP, ATT, DNR, DNF, NB.
- **Filter:** Bandbreite, IF-Shift (siehe oben); NAR, NOTCH, CONT, APF.
- **Senden:** RF PWR, MIC GAIN, MONI-Pegel; PROC, MIC-EQ, VOX, MONI.
- **FM, CW und Anzeige:** SQL, SPEED, PITCH; Ton-Modus, Tonfrequenz, Ablage, METER, Tuner, KEYER, BK-IN.

Bedienung:
- Regler stehen oben in jeder Spalte, darunter die Schalter als Knöpfe. Ein blauer Knopf ist eingeschaltet. Knöpfe mit Wert (z. B. „AGC AUTO“) öffnen beim Klick eine Auswahl.
- Pegel per Schieberegler oder Mausrad. Der Wert ändert sich am Gerät schon beim Ziehen.
- Das Feld **„Funktion suchen“** filtert die Liste.
- **Rechtsklick** auf eine Funktion legt sie als große **Favoriten-Kachel** oben ab; ein weiterer Rechtsklick nimmt sie wieder heraus.

**„Live pausieren“** gibt den COM-Port frei, z. B. für WSJT-X. **„Live starten“** verbindet wieder. Beim Lesen und Schreiben einer Sicherung pausiert Live automatisch.

## DX-Cluster
Der Reiter zeigt DX-Meldungen eines Clusters (Telnet).

**Einrichten:**
1. **Cluster** als `host:port` eintragen, z. B. `dxc.ve7cc.net:23`.
2. **Eigenes Rufzeichen** eintragen – damit meldet sich das Programm an.
3. **„Verbinden“** drücken.

Beides wird sofort gespeichert. Das Programm belegt nichts vor.

**Meldungen:**
- Neueste stehen oben.
- Filter nach Band, Betriebsart (CW, SSB, FT8, FT4, RTTY, PSK, Digital, FM) und Rufzeichen; „nur letzte 30 min“ blendet ältere aus.
- Rechts die **Cluster-Konsole** für eigene Befehle, z. B. `sh/dx 50`.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

**Klick auf eine Meldung** stellt den FT-991A ein (Live-Betrieb muss laufen):
- FT8/FT4 auf die übliche Dial-Frequenz in DATA-USB.
- PSK 1 kHz tiefer, RTTY in RTTY-LSB, CW in CW-U.
- SSB unter 10 MHz in LSB, sonst USB.
- Steht das Gerät im Speicherbetrieb, wechselt das Programm vorher in den VFO. Es wird kein Speicherkanal überschrieben.
- Danach liest das Programm Frequenz und Betriebsart zurück und meldet im Protokoll „✓ Gerät bestätigt“ oder eine Abweichung.

## Digital
Der Reiter dekodiert digitale Betriebsarten aus dem Empfangston des FT-991A. Das Programm sendet dabei nicht.

**Betriebsart und Frequenz:**
- Oben die Knöpfe **Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, PSK31**. Darunter eine Liste mit üblichen Frequenzen für die gewählte Betriebsart, wahlweise für ein Band.
- **„Frequenzliste ausblenden“** klappt die Liste ein, damit Text, Bild und WSPR-Liste mehr Platz haben. Beim Start des Empfangs klappt sie von selbst ein, **„Frequenzliste zeigen“** holt sie zurück.
- **„Einstellen“** setzt Frequenz und Betriebsart am Gerät. Mit „Decoder beim Einstellen mitschalten“ wechselt auch der Decoder.

**Vorbereitung:**
1. **Audioeingang** wählen. Der FT-991A heißt in Windows meist „USB Audio CODEC“. „Aktualisieren“ liest die Liste neu.
2. **„Empfang starten“**.
3. In der Empfängerleiste oben lassen sich AF GAIN und Rauschsperre (SQL) einstellen, „Stumm“ schaltet den Lautsprecher ab.

**Anzeige:**
- **Spektrum und Wasserfall** des Empfangstons. Ein **Klick ins Spektrum** übernimmt die angeklickte Tonfrequenz für den Decoder (CW-Ton, RTTY-Mitte, PSK31-Ton, in der Automatik als Suchhilfe). Die gelbe Linie zeigt die Stelle.
- **Automatik:** Das Programm erkennt CW, RTTY, Wetterfax, SSTV und WSPR selbst. „Erkennung neu starten“ beginnt von vorn, z. B. nach einem Frequenzwechsel.
- **PSK31:** Signal im Spektrum anklicken. Der Decoder führt die Frequenz um bis zu ±80 Hz nach.
- **FT8:** Der Decoder wertet alle 15 Sekunden den ganzen Bereich 200–3000 Hz aus, kein Anklicken nötig. Die Meldungen stehen im Unterreiter **Meldungen** als Tabelle: Uhrzeit (UTC), Signal-Rausch-Abstand in dB (bezogen auf 2500 Hz wie bei WSJT-X), Zeitversatz DT in Sekunden, Tonfrequenz, Text und – mit eigenem Locator – Entfernung und Richtung zum Locator in der Meldung. CQ-Rufe sind grün. Geht die PC-Uhr mehr als eine halbe Sekunde falsch (Abfrage eines Zeitservers), erscheint über den Ergebnissen ein roter Hinweis mit dem Knopf **„Zeit korrigieren“**. Er stellt die Zeit nur für das Programm, die Windows-Uhr bleibt unverändert.
- **FT4:** wie FT8, aber im 7,5-Sekunden-Takt (Contest-Betriebsart).
- Es erscheinen nur die passenden Unterreiter: **Text** für CW, RTTY und PSK31, **Bild** für Wetterfax und SSTV, **WSPR** für WSPR, **Meldungen** für FT8 und FT4; bei Automatik alle.
- Unterreiter **WSPR**: jede empfangene Bake als Zeile mit Uhrzeit (UTC), Rufzeichen, Locator, Leistung (dBm und Watt), Tonfrequenz und Sync-Güte. Ist unter „Mein Locator“ (Reiter KW-Hörplan oder Baken) der eigene Locator eingetragen, stehen auch Entfernung und Richtung dabei. Die neueste Meldung steht oben. **„Bild speichern …“** legt das Bild als PNG ab.

**Tipps:**
- Lautstärke: Am FT-991A regelt AF GAIN nur den Lautsprecher, nicht den USB-Ton. Den USB-Pegel stellen die Menüpunkte für den Datenausgang (DATA OUT LEVEL bzw. USB OUT LEVEL, siehe Reiter Menü-Einstellungen) ein.
- WSPR braucht eine genau gehende PC-Uhr. Ausgewertet wird am Ende jedes 2-Minuten-Zyklus; die Statuszeile nennt die Uhrzeit. Beginnt der Empfang mitten in einem Zyklus, kommt die erste Auswertung erst nach dem nächsten vollen Zyklus.
- Wetterfax des Deutschen Wetterdienstes: in USB 1,9 kHz unter der angegebenen Trägerfrequenz einstellen.

## KW-Hörplan
Der Reiter listet Kurzwellensendungen aus dem EiBi-Sendeplan (eibispace.de) – wählbar nach Sprache.

**Liste:**
- Spalten: Sendezeit in UTC und Ortszeit, Frequenz, Band, Sender (mit weiteren Sprachen), Sendetage, Land und Zielgebiet.
- Ein grüner Punkt markiert Sendungen, die gerade laufen.
- Die Sendung, auf der das Gerät gerade steht, ist hervorgehoben.
- **Klick auf eine Sendung** stellt die Frequenz in AM am FT-991A ein.

**Filter:**
- **Sprache:** Deutsch, Englisch, Französisch, Spanisch, Italienisch und weitere 16 Sprachen oder „Alle Sprachen“. Vorgewählt ist die Sprache der Oberfläche. Sendungen mit mehreren Sprachen zeigen diese in Klammern hinter dem Sender.
- **Land:** das Land, von dem aus gesendet wird (Standort des Senders – viele Stationen senden auch über Relaissender in anderen Ländern). In Klammern steht, wie viele Sendungen in der gewählten Sprache von dort kommen.
- **Band.**
- **Suchen:** Sendername, Frequenz, Land (ITU-Kürzel wie `AUT`, `CHN`) oder Zielgebiet (z. B. `Eu`).
- **„nur jetzt auf Sendung“.**

**Angaben zur Sendung:** Unter der Liste stehen für die angeklickte Sendung Sendezeit und Tage, der **Senderstandort** (Ort und Land), die **Sendeleistung** (nur wenn EiBi sie nennt), Sprachen, Zielgebiet und die Gültigkeit. Dieselben Angaben erscheinen als Tooltip, wenn die Maus über einer Zeile steht. Die Spalten „Land“ und „Ziel“ zeigen Klartext statt Kürzel.

**Entfernung und Richtung:** Trägst du rechts unten unter **„Mein Locator“** deinen QTH-Locator ein (4 oder 6 Zeichen, z. B. `JO31` oder `JO31NE`), zeigt die Zeile zusätzlich die Entfernung zum Sender und die Richtung in Grad. Der Locator wird nur auf deinem PC gespeichert.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

**Empfang:** Die Balken schätzen, wie gut die Sendung gerade ankommt (grün = gut, gelb = mäßig, rot = schwach, grau = kaum möglich). Grundlage sind Sonnenfluss und K-Index (NOAA, stündlich), Tageszeit über der Strecke, Entfernung und Frequenz. Ohne eigenen Locator bleibt die Spalte leer.

**WebSDR:** Ein Klick auf „Twente ↗“ in der letzten Spalte öffnet den WebSDR der Universität Twente im Browser, gleich auf der Frequenz der Sendung – praktisch zum Vergleichen mit dem eigenen Empfang.

**Aktuell halten:**
- Ein Sendeplan liegt dem Programm bei.
- Ist der gespeicherte Plan älter als 7 Tage oder aus einer anderen Saison, lädt das Programm beim ersten Öffnen den aktuellen Plan.
- **„Aktualisieren“** lädt ihn sofort.
- Die Sendepläne wechseln Ende März und Ende Oktober (Sommer- und Winterplan).

## Baken

Der Reiter zeigt die 18 Kurzwellenbaken des internationalen Bakenprojekts von NCDXF und IARU. Mit ihnen prüfst du schnell, in welche Richtungen ein Band gerade offen ist.

**So senden die Baken:**
- Frequenzen: 14,100 · 18,110 · 21,150 · 24,930 · 28,200 MHz (CW).
- Jede Bake sendet 10 Sekunden lang: ihr Rufzeichen und einen Strich mit 100 W, danach Striche mit 10 W, 1 W und 0,1 W.
- Danach wechselt sie auf das nächsthöhere Band. Auf ihrer Frequenz beginnt die nächste Bake der Liste.
- Jede Bake ist alle 3 Minuten auf jedem Band zu hören.

**Oben:** Fünf Felder zeigen, welche Bake gerade auf welcher Frequenz sendet. Der grüne Balken zeigt, wie weit die 10 Sekunden schon gelaufen sind. Ein **Klick auf ein Feld** oder auf einen der Bandknöpfe wählt das Band und stellt die Frequenz in CW am FT-991A ein.

**Liste:** Alle 18 Baken mit Land, Standort und Locator. Die letzte Spalte zeigt für das gewählte Band, ob die Bake gerade sendet oder in wie vielen Minuten sie dran ist. Ein Klick auf eine Zeile stellt die Frequenz des gewählten Bands ein.

**Entfernung und Richtung:** Trägst du oben rechts unter **„Mein Locator“** deinen QTH-Locator ein, zeigt die Liste Entfernung und Richtung zu jeder Bake. Es ist derselbe Locator wie im KW-Hörplan.

**Tipp:** Hörst du von einer Bake nur den ersten Strich (100 W), ist das Band in diese Richtung schwach offen. Hörst du auch den 0,1-W-Strich, sind die Bedingungen sehr gut.

**Gehört:** Steht der FT-991A auf einer der fünf Bakenfrequenzen und ist der Reiter offen, wertet das Programm das USB-Audio aus. Nach jeder 10-Sekunden-Sendung steht in der Spalte das dekodierte Rufzeichen (grün, wenn es zum Plan passt) und vier Kästchen für die Striche 100 W, 10 W, 1 W und 0,1 W. Oben auf der Karte des Bands steht dann „hört mit“.

**Dauerbaken 10 m · 2 m · 70 cm:** Die Knöpfe rechts neben den Bändern zeigen Baken, die ohne Zeitplan auf eigener Frequenz senden: auf 10 m 47 Baken zwischen 28,188 und 28,300 MHz, etwa DL0IGI am Hohenpeißenberg (28 205 kHz, RSGB-Bakenliste, Stand 25.10.2026), auf 2 m und 70 cm Baken aus Süddeutschland und den Nachbarländern (DL8WX-Bakenliste, Stand 08.12.2026). Auf 2 m und 70 cm ist „Empfang“ eine Schätzung für Normalbedingungen nach der Entfernung; Höhe und Gelände sind nicht berücksichtigt. Ein Klick stellt die Frequenz in CW ein.

**Sortieren:** Ein Klick auf einen Spaltenkopf sortiert die Liste, ein zweiter Klick dreht die Reihenfolge um; ▲ oder ▼ zeigt die Spalte.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

## Speicherkanäle
Der Reiter zeigt alle 117 Speicherkanäle des FT-991A in einer Tabelle.

**Bearbeiten**, direkt in der Tabelle:
- Frequenz (z. B. `145,500`), Mode, Name (höchstens 12 Zeichen), Relais-Ablage, Ton-Modus, Clarifier.
- In einen leeren Kanal genügt eine Frequenz; Mode und Ablage werden sinnvoll vorbelegt.
- **Rechtsklick:** Kanäle kopieren, in markierte Kanäle einfügen, leeren oder auf den Ausgangszustand zurücksetzen.

**Farben:** **Gelb** = geändert, **Rot** = ungültig (der Tooltip nennt den Grund).

**Filter:** „Suchen“, „Nur belegte“, „Nur geänderte“.

**Kanalliste als CSV** exportiert die Kanäle zum Ansehen in Excel.

## Menü-Einstellungen
Der Reiter zeigt alle 153 Menüpunkte des FT-991A.

- Spalten: Nummer, Bezeichnung, Wert, **Bedeutung** (Klartext, z. B. `3 → ELEKEY-B`) und der ursprüngliche Wert.
- Werte stehen im CAT-Format (Befehl `EX` im CAT-Handbuch). Die Länge des Werts muss gleich bleiben.
- Gelb = geändert, Rot = ungültig, wie bei den Speicherkanälen.

**Eigene Bezeichnungen:** Weichen einzelne Bezeichnungen von deinem Gerät ab (Firmware), kannst du sie mit einer Datei `menu_names.txt` neben der Programmdatei korrigieren, eine Zeile je Punkt: `154=PRT/WIRES FREQ`.

## Sichern und zurückschreiben
Der Ablauf für Speicherkanäle und Menü-Einstellungen:

1. **Aus Gerät lesen** (⬇). Holt Menüs und/oder Kanäle (etwa 1–2 Minuten). Das Protokoll zeigt jeden Punkt einzeln.
2. **Ansehen und bearbeiten** in den Tabellen.
3. **Speichern** (💾, Strg+S) als `.json`-Datei. **Öffnen** mit Strg+O oder die Datei einfach auf das Fenster ziehen.
4. **Ins Gerät schreiben** (⬆):
   - Vorher sichert das Programm automatisch den aktuellen Gerätezustand nach `Dokumente\FT991A-Backup\Automatisch`.
   - Geschrieben werden nur Werte, die im Gerät anders sind.
   - Jeder Wert wird zur Kontrolle zurückgelesen; das Protokoll zeigt „alt → neu ✓“.
   - Die Menüs **031–033** (CAT RATE, CAT TOT, CAT RTS) werden nie geschrieben, damit die Verbindung nicht abreißt.

Tipp: Vor größeren Änderungen am Gerät zusätzlich die SD-Karten-Sicherung des FT-991A nutzen (MENU → SD CARD). Sie ist ein vollständiges 1:1-Abbild.

## Sprache und Darstellung
- **Sprache:** Knopf 🌐 oben rechts – Deutsch, English, Français, Español, Italiano. Wirksam nach einem Neustart. Ohne eigene Wahl gilt die Sprache des Setups bzw. von Windows.
- **Design:** Das Programm verwendet die Farben des FT-991A; der Akzent folgt der Display-Farbe aus Menü 006.

## Sicherheit
Das Programm ist so gebaut, dass es am Gerät nichts Unerwartetes auslöst:
- **Es sendet nie.** MOX/PTT ist gesperrt. Der Tuner wird nur ein- und ausgeschaltet, nicht abgestimmt (das würde senden).
- **Beim Abstimmen** (DX-Cluster, KW-Hörplan, Digital) werden nur Frequenz und Betriebsart gesetzt. Aus dem Speicherbetrieb wechselt es vorher in den VFO, damit kein Speicherkanal überschrieben wird.
- **Ins Gerät geschrieben** wird nur über „Ins Gerät schreiben“, mit automatischer Sicherung vorher und Kontrolllesen danach.
- **Updates** werden vor dem Start per SHA-256 geprüft.

## Grenzen der CAT-Schnittstelle
Manches lässt sich über CAT nicht übertragen:
- **CTCSS-Tonfrequenz und DCS-Code je Kanal** – nur der Ton-Modus wird übertragen.
- **Kanäle löschen** – ein geleerter Kanal wird beim Schreiben gemeldet und muss am Gerät gelöscht werden.
- QMB, Sprachspeicher und CW-Speichertexte.

Für ein vollständiges Abbild gibt es die SD-Karten-Sicherung am Gerät.

## Fehlerbehebung
**Keine Verbindung (Punkt bleibt grau oder rot):**
- USB-Kabel und Gerät eingeschaltet?
- Läuft ein anderes CAT-Programm (WSJT-X, Logbuch, ADMS)? Schließen oder dort den Port freigeben.
- Im Geräte-Manager prüfen, ob der Yaesu-Treiber zwei COM-Ports anlegt; im Dialog „Verbindung“ den „Enhanced COM Port“ wählen.
- Baudrate muss zu Menü 031 passen. Stoppbits 2 ausprobieren.

**WSJT-X oder fldigi findet den COM-Port nicht:** Im Live-Betrieb „Live pausieren“ drücken.

**Digital bleibt stumm:** Audioeingang „USB Audio CODEC“ gewählt? „Empfang starten“ gedrückt? USB-Pegel am Gerät (DATA OUT LEVEL bzw. USB OUT LEVEL) zu niedrig?

**Klick auf DX-Meldung oder Sendung tut nichts:** Der Live-Betrieb muss laufen.

**KW-Hörplan lädt nicht:** Ohne Internet bleibt der beiliegende oder zuletzt geladene Plan aktiv. Später „Aktualisieren“.

**Für Rückfragen:** Das Protokoll unten enthält alle Meldungen; bei Problemen hilft ein Auszug davon.

## Tastenkürzel und Maus
- **F1** – diese Hilfe, passend zum gerade offenen Reiter.
- **Klick auf die Frequenz** (Kopfanzeige) – Frequenz eingeben, **Enter** stellt ein.
- **Mausrad über einer Ziffer** (Kopfanzeige) – abstimmen.
- **Pfeiltasten ↑ ↓** im Frequenzfeld des Live-Reiters – um die Schrittweite abstimmen.
- **Strg+S** – Sicherung speichern.
- **Strg+O** – Sicherung öffnen.
- **Datei auf das Fenster ziehen** – Sicherung öffnen.
- **Doppelklick aufs S-Meter** – Ansicht wechseln.
- **Klick aufs NF-Spektrum** – ein/aus.
- **Rechtsklick auf eine Funktion** (Live-Betrieb) – als Favorit oben anzeigen bzw. entfernen.
- **Mausrad auf einem Regler** – Wert ändern.
