# Änderungen

Format nach [Keep a Changelog](https://keepachangelog.com/de/1.1.0/). Versionen: 0.0.01 … 0.0.06, danach 0.0.7, 0.0.8, … aufsteigend.

## [0.0.11] – unveröffentlicht

### Neu
- Ein Programm für alle Geräte: neben dem FT-991A jetzt auch Icom IC-7300, IC-705, IC-7110 (CI-V über USB) und Kenwood TS-590S, wählbar über „Gerät“ neben dem COM-Port (gilt nach einem Neustart). Live-Betrieb, Sicherung und Wiederherstellung je Gerät; Voreinstellung bleibt der FT-991A. Icom und Kenwood sind noch nicht am echten Gerät geprüft.
- Icom (IC-7300, IC-705, IC-7110) und Kenwood (TS-590S): Knopf ⏻ schaltet auch diese Geräte aus und ein (CI-V 18 00/18 01 mit Weckzeichen, Kenwood PS0/PS1). Verschwindet dabei der USB-COM-Port, verbindet sich der Live-Betrieb neu, sobald er wieder da ist. Am echten Gerät noch nicht geprüft.
- Icom und Kenwood: S-Meter mit ungefährem Empfangspegel in dBm. Eingerechnet werden bei Icom P.AMP1 12 dB, P.AMP2 20 dB und ATT 20 dB (IC-7110 auf VHF/UHF 10 dB), beim TS-590S PRE 12 dB und ATT 12 dB (Näherungswerte).
- Gerät ein/aus: Knopf ⏻ oben rechts neben der Verbindungsanzeige schaltet den FT-991A über CAT aus (mit Rückfrage) und wieder ein (Weckzeichen, nach 1,2 s PS1). Antwortet das Gerät beim Start nicht, bleibt der Port im Live-Betrieb offen, damit es sich einschalten lässt; die Anzeige zeigt dann „Gerät aus“.
- Reiter Menü: Beim Darüberfahren mit der Maus erklärt ein Tooltip jeden Menüpunkt (Zweck, Bereich, Werkseinstellung) – eigene Kurzfassung nach dem Handbuch, auf Deutsch und Englisch (andere Sprachen zeigen Englisch).
- S-Meter: zusätzlich ungefährer Empfangspegel in dBm („S7 · ≈ −95 dBm“, Bezug S9 = −73 dBm bis 30 MHz, −93 dBm darüber). Vorverstärker (AMP1 10 dB, AMP2 20 dB) und Abschwächer (12 dB) werden eingerechnet und oben rechts angezeigt. Näherungswerte, das S-Meter ist nicht kalibriert.
- KW-Hörplan: neue Spalten „Standort“ (Sendestandort laut EiBi, z. B. Nauen) und „Restzeit“ („noch 2:15 h“ bei laufenden Sendungen, „in 40 min“ bzw. „in 3 Tagen“ bis zum nächsten Beginn). Die Suche findet jetzt auch Standorte.

### Geändert
- Audio-Scope: Equalizer-Ansicht reagiert ruhiger (gedämpfter Anstieg, langsameres Abfallen).

## [0.0.10] – 2026-12-13

### Neu
- Baken: Dauerbaken jetzt für 10 m, 2 m und 70 cm (Knöpfe „Dauerbaken 10 m · 2 m · 70 cm“). 2 m/70 cm nach DL8WX-Bakenliste (Stand 08.12.2026); Empfang dort als Schätzung für Normalbedingungen nach Entfernung.
- Baken: Klick auf einen Spaltenkopf sortiert die Liste, zweiter Klick dreht die Richtung um (▲/▼ im Kopf).
- Oszilloskop: Zeitbasis per Mausrad in 7 Stufen (von wenigen bis über 100 ms, je nach Breite), Zeitspanne in der Beschriftung, Einstellung wird gespeichert.

### Behoben
- Baken-Reiter zeichnet ruhiger: Karten doppelt gepuffert, Liste nur noch beim Bakenwechsel ganz neu; ohne USB-Audio keine Gerätesuche mehr jede Sekunde.
- Empfängerleiste springt nicht mehr: jede Wertanzeige hat die feste Breite ihres längsten Werts (z. B. Stumm: 32 % → 0 %).
- BW zeigt die Filterbreite in Hz, sobald Betriebsart und NAR bekannt sind (statt „Stufe 11“); in AM/FM „fest“.
- Oszilloskop: Mausrad ändert die Zeitbasis jetzt immer, wenn der Mauszeiger über dem Scope steht (auch wenn ein anderes Feld den Fokus hat).
- KW-Hörplan: DRM-Sendungen werden ausgeblendet (das FT-991A kann DRM nicht hören); analoge Sendungen derselben Sender bleiben.

## [0.0.9] – 2026-12-13

### Neu
- Baken: Spalten „Betriebsart“ und „Gehört“ – steht der FT-991A auf einer Bakenfrequenz, dekodiert das Programm das CW-Rufzeichen aus dem USB-Audio und zeigt, welche Striche (100 W, 10 W, 1 W, 0,1 W) hörbar waren.
- Baken: Liste „10 m Dauerbaken“ mit 47 aktiven Baken (RSGB-Liste, Stand 25.10.2026), u. a. DL0IGI Hohenpeißenberg; Klick stellt die Frequenz in CW ein.
- Digital: FT8 und FT4 als Tabelle (UTC, dB, DT, Hz, Nachricht, Entfernung, Richtung); CQ-Rufe grün.

### Geändert
- Digital: Es erscheinen nur die Ergebnis-Reiter, die zur Betriebsart passen.
- WSPR: Die Statuszeile nennt die Uhrzeit der Auswertung; ein angebrochener Zyklus wird angekündigt statt stillschweigend übersprungen.
- Oszilloskop mit automatischer Verstärkung (leises USB-Audio war eine flache Linie).

### Behoben
- FT8/FT4: Signal-Rausch-Abstand wird örtlich um das Signal geschätzt; bei schmalem Empfangsfilter zeigte er zuvor bis zu +30 dB.

## [0.0.8] – 2026-12-13

### Neu
- Empfängerleiste erweitert um NAR, Bandbreite (BW), NOTCH, DNF, NB und NB-Stufe – alles aus jedem Reiter erreichbar.
- Audio-Scope: vierte Ansicht „Equalizer“ im Stil grafischer Equalizer der 80er/90er (12 Bänder, LED-Segmente, fallende Spitzen).
- NF-Spektrum, NF-Kurve und Equalizer zeigen in AM und FM 0–5 kHz (sonst 0–3 kHz).
- Stumm als Knopf mit durchgestrichenem Lautsprecher (blau = stumm).
- KW-Hörplan und Baken: Spalte „Empfang“ mit geschätzter Empfangsqualität als farbige Balken (Ausbreitungsmodell aus Sonnenfluss und K-Index von NOAA, Tageszeit über der Strecke, Entfernung und Frequenz; braucht den eigenen Locator).

### Geändert
- Empfängerleiste so schmal wie möglich: Knöpfe nur so breit wie ihr Text, kurze Regler und Beschriftungen; bei schmalem Fenster bricht sie in eine zweite Zeile um.
- Verbindungsstatus oben rechts dreizeilig (Gerät, Port, Baudrate) und dadurch deutlich schmaler.

## [0.0.7] – 2026-12-13

### Neu
- Digital: Bei WSPR, FT8 und FT4 prüft das Programm die PC-Uhr über einen Zeitserver (PTB bzw. pool.ntp.org). Nur bei mehr als 0,5 s Abweichung erscheint ein Hinweis mit „Zeit korrigieren“; die Korrektur gilt für das Programm, die Windows-Uhr bleibt unverändert.
- Digital: CW-Encoder als Audiosignal (Tempo, Tonhöhe, Farnsworth, Betriebszeichen wie <SK>, weiche Flanken), vorerst nur im Selbsttest. Normales CW tastet weiterhin der FT-991A selbst.
- Digital: RTTY-Encoder (Baudot mit Buchstaben-/Ziffernumschaltung, weiche Tonübergänge), vorerst nur im Selbsttest.
- Digital: FT4-Decoder im 7,5-Sekunden-Takt und FT4-Encoder (nur Selbsttest).
- Digital: FT8-Decoder im 15-Sekunden-Takt (200–3000 Hz, mehrere Signale gleichzeitig, bis etwa -18 dB) mit Hinweis bei falsch gehender PC-Uhr. Verfahren nach ft8_lib (MIT-Lizenz).
- Digital: Sende-Encoder für FT8 (GFSK) und WSPR, vorerst nur im Selbsttest – das Programm sendet weiterhin nicht.
- Digital: Frequenzliste einklappbar; beim Empfang klappt sie von selbst ein, Text, Bild und WSPR-Liste bekommen den Platz.
- Digital: WSPR-Meldungen als Liste (Unterreiter „WSPR“) mit Rufzeichen, Locator, Leistung, Entfernung und Richtung vom eigenen Locator.
- Digital: PSK31-Decoder mit Frequenznachführung und Takterkennung – Signal im Spektrum anklicken, der Text erscheint im Unterreiter „Text“.
- Zentrale Sendesperre an der Schnittstelle: Befehle, die das Gerät auf Senden schalten würden, kommen nie beim FT-991A an (Vorbereitung für späteres Senden in den Digital-Betriebsarten).
- Kopfbereich: neue Empfängerleiste unter Display und S-Meter mit AF GAIN, Rauschsperre, Stumm, ATT, IPO/AMP, DNR und DNR-Stufe – in jedem Reiter erreichbar. Die einzelnen Leisten in DX-Cluster, Digital, KW-Hörplan und Baken entfallen.
- Kopfbereich: Audio-Scope neben dem NF-Spektrum (Aufteilung 3 : 1). Doppelklick wechselt zwischen Oszilloskop, NF-Kurve und NF-Pegel mit Spitzenwert; die Ansicht wird gespeichert.
- Kopfbereich: Programmname zweizeilig und schmaler – „FT-991A“ groß, darunter „Manager by dg1mlk.de“ in gleicher Breite.
- KW-Hörplan: Spalte „WebSDR“ – ein Klick öffnet den WebSDR der Universität Twente auf der Frequenz der Sendung.

### Geändert
- Ein/Aus-Schalter (ATT, DNR usw.) zeigen nur ihren Namen, blau = ein. IPO/AMP zeigt nur die aktive Stufe (IPO, AMP1, AMP2).
- Frequenzanzeige: der kleine Signalbalken unter der Betriebsart entfällt, das S-Meter zeigt die Signalstärke.
- Versionsnummern ab jetzt ohne führende Null: auf 0.0.06 folgt 0.0.7.

### Behoben
- Verbindungsdialog: „Verbindung prüfen“ war je nach Bildschirmskalierung abgeschnitten.

## [0.0.06] – 2026-12-13

### Neu
- Regler wirken beim Ziehen sofort am Gerät (nicht erst beim Loslassen); ins Protokoll kommt nur der Endwert.
- Live-Betrieb: Block „Filter“ mit Bandbreite in den Stufen des Geräts (je nach Betriebsart und NAR), Schmalfilter und IF-Shift (±1200 Hz). WIDTH und IF SHIFT auch in der Funktionsliste.
- Kopfbereich: „by dg1mlk.de“ unter dem Programmnamen, ein Klick öffnet die Programmseite.
- Kopfbereich: Frequenzanzeige 70 px schmaler, das NF-Spektrum bekommt den Platz.
- Speicherkanäle: Frequenzen einheitlich mit vier Nachkommastellen, Kommas stehen untereinander.
- Live: neu angeordnet – Frequenzzeile kompakt (Band und Betriebsart als Auswahl, Knopfreihen mit ▾), vier Spalten Empfang / Filter / Senden / FM, CW und Anzeige; Schalter als Knopf-Raster, nur Regler als eigene Zeilen. Deutlich weniger Scrollen.
- Digital: Betriebsart wählbar (Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, PSK31) mit Frequenzvorschlägen je Band, Decoder schaltet beim Einstellen mit; AF GAIN, Rauschsperre und Stumm direkt im Reiter; CW-Ton wird nachgeführt.
- Digital: übersichtlichere Anordnung (vier Frequenzzeilen, Spektrum neben der Ausgabe, scrollbar in kleinen Fenstern); CW-Decoder robuster bei schwachen, verrauschten Signalen (Glättung, getrennte Schaltschwellen, Störimpulse ausgeblendet, Tempo wird nachgeführt).
- Digital: Klick in Spektrum oder Wasserfall übernimmt die Tonfrequenz für den Decoder (CW-Ton, RTTY-Mitte, Suchhilfe in der Automatik).
- Live: PROC und MIC-EQ zeigen den Zustand richtig an (das Gerät meldet 0/1, nicht 1/2 wie im CAT-Handbuch).
- Kopfanzeige: Betriebsarten-Menü mit gut lesbarer Schrift, aktuelle Betriebsart hervorgehoben.
- Neuer Reiter „Baken“: die 18 Baken des NCDXF/IARU-Bakenprojekts (14,100 bis 28,200 MHz). Er zeigt live, welche Bake gerade auf welcher Frequenz sendet und wann jede Bake auf dem gewählten Band dran ist; mit eigenem Locator auch Entfernung und Richtung. Ein Klick stellt die Frequenz in CW ein.
- KW-Hörplan: Filter „Land“ nach dem Senderstandort, mit Anzahl der Sendungen je Land.
- KW-Hörplan: Angaben zur Sendung – Senderstandort, Sendeleistung (wo bekannt), Sprachen, Zielgebiet und Gültigkeit unter der Liste und als Tooltip; mit eigenem Locator auch Entfernung und Richtung. Land und Zielgebiet im Klartext; die Suche findet auch Ländernamen.
- DX-Cluster: Empfangseinstellungen direkt im Reiter – ATT, IPO/AMP, DNR und DNR-Stufe (wie im KW-Hörplan).

## [0.0.05] – 2026-12-13

### Neu
- **Hilfe im Programm** (Knopf „Hilfe“ oben rechts oder Taste F1): ausführliche Anleitung zu allen Reitern mit Kapitelliste und Suche; F1 öffnet direkt das Kapitel zum offenen Reiter. Unter „Versionen und Änderungen“ stehen alle Änderungen seit der ersten Version. Die Anleitung ist vorerst deutsch, Übersetzungen folgen.
- **Frequenz und Betriebsart einstellen:** In der Kopfanzeige Frequenz anklicken und eingeben, mit dem Mausrad über einer Ziffer abstimmen, Betriebsart per Klick wählen. Im Live-Reiter neuer Block „Frequenz und Betriebsart“ mit Eingabefeld, − / + mit Schrittweite, Knöpfen für alle Betriebsarten und Bandknöpfen 160 m bis 70 cm (merken sich je Band die letzte Frequenz und Betriebsart). Es werden nur Frequenz und Betriebsart gesetzt; aus dem Speicherbetrieb geht es vorher in den VFO, kein Speicherkanal wird verändert.
- **KW-Hörplan in allen Sprachen:** Auswahl „Sprache“ mit Deutsch, Englisch, Französisch, Spanisch, Italienisch und 16 weiteren Sprachen oder alle; vorgewählt ist die Sprache der Oberfläche. Die Suche findet jetzt auch Land und Zielgebiet. Der beiliegende Plan enthält rund 7.000 Sendungen; ein älterer, nur deutscher Stand wird automatisch neu geladen.

## [0.0.04] – 2026-12-13

### Neu
- KW-Hörplan: Empfangseinstellungen direkt im Reiter – ATT, IPO/AMP, DNR und DNR-Stufe (gleicher Stand wie im Live-Betrieb).
- Update-Hinweis auch bei laufendem Programm: Es sieht alle 3 Stunden nach einer neuen Version und öffnet dann einmal das Update-Fenster mit den Änderungen (während eines Gerätevorgangs erst danach). Abschaltbar unter „Info“.

### Behoben
- KW-Hörplan: Nach „Aktualisieren“ blieb „Sendeplan wird geladen …“ stehen, obwohl der Plan geladen war.
- Kopfbereich: S-Meter, Balken, NF-Spektrum und Frequenzanzeige sind gleich hoch und auf einer Linie ausgerichtet.
- KW-Hörplan: Die Liste flimmert nicht mehr, während das Gerät verbunden ist (sie wird nur noch bei einem Frequenzwechsel neu gezeichnet).

## [0.0.03] – 2026-12-13

### Neu
- Reiter **DX-Cluster**: Verbindung zu einem DX-Cluster (Telnet, Adresse und Rufzeichen selbst eingeben), Meldungen nach Band, Betriebsart und Rufzeichen filtern. Ein Klick auf eine Meldung stellt Frequenz und Betriebsart am FT-991A ein (FT8/FT4 auf die übliche Dial-Frequenz, PSK 1 kHz tiefer, SSB unter 10 MHz in LSB). Aus dem Speicherbetrieb wird dafür zuerst in den VFO gewechselt; es wird kein Speicherkanal überschrieben.
- Reiter **Digital** (übernommen aus dem Shortwave Decoder): Empfang über die USB-Soundkarte des FT-991A mit Spektrum, automatischer Erkennung und Decodern für CW, RTTY, Wetterfax, SSTV und WSPR.
- **Oberfläche in 5 Sprachen**: Deutsch, English, Français, Español, Italiano. Umschalten über den Knopf 🌐 oben rechts (wirksam nach Neustart); ohne eigene Wahl gilt die Sprache des Setups bzw. von Windows. Auch das Setup gibt es in diesen 5 Sprachen.
- Lizenz: ab dieser Version wie beim Shortwave Decoder – kostenlos nutzbar, alle Rechte vorbehalten (bisherige Versionen bleiben Apache-2.0). Updates und Downloads nur noch über dg1mlk.de (Manifest mit SHA-256).
- Neuer Reiter KW-Hörplan: deutschsprachige Kurzwellensendungen mit Zeit (UTC und Ortszeit), Frequenz, Band, Sendetagen und Zielgebiet; laufende Sendungen sind markiert, ein Klick stellt die Frequenz in AM am FT-991A ein. Daten aus dem EiBi-Sendeplan (eibispace.de), ein Stand liegt bei, „Aktualisieren“ lädt den Plan der laufenden Saison.
- Update-Hinweise: Das Update-Fenster zeigt übersichtlich, was die neue Version bringt; nach einem Update erscheint einmalig „Neu in Version …“ mit allen Änderungen.
- Einheitliches Design: Auswahlfelder, Bildlaufleisten und Unterreiter (z. B. im Reiter Digital) passen jetzt zum dunklen Programmdesign.
- DX-Cluster: Adresse und Rufzeichen werden sofort gespeichert, nicht erst beim Verbinden.
- Kopfbereich mit Messinstrumenten: PO, SWR und ALC als Balken sowie NF-Spektrum mit Wasserfall (0–3 kHz aus dem USB-Audio, Farben wie bei üblichen Bandskopen; Klick schaltet ein/aus). Bei schmalem Fenster bleibt nur das S-Meter. Zusätzliche S-Meter-Ansicht „Balken“.
- Analoges S-Meter im Kopfbereich mit vier Ansichten (klassisch beleuchtet, dunkel mit Zahlenwert, Doppelskala S/PO, Kantenzeiger) – Doppelklick schaltet um, die Wahl wird gespeichert. Beim Senden zeigt es Ausgangsleistung und SWR (nur Lesebefehle SM0, RM5, RM6; das Programm sendet weiterhin nie).
- Aufgeräumtes Fenster: Die Knöpfe Öffnen, Speichern, Aus Gerät lesen, Ins Gerät schreiben und CSV-Export stehen jetzt nur noch in den Reitern Speicherkanäle und Menü-Einstellungen. Verbindung, Sprache und Info sitzen rechts in der Reiterzeile – eine Zeile weniger, mehr Platz für Live-Betrieb, DX-Cluster und Digital.
- Live-Betrieb: Lautstärkeregler **AF GAIN** (Schieberegler, Anzeige in Prozent) unter „Empfang und Filter“; bei neuer Installation auch als Favorit oben.
- DX-Meldung anklicken stellt die Frequenz jetzt exakt ein, auch beim Wechsel von CW nach SSB (vorher 700 Hz daneben, weil das Gerät beim Moduswechsel die CW-Ablage verrechnet).
- DX-Liste flimmert nicht mehr: sie wird nur noch bei echten Änderungen neu aufgebaut, neue Spots werden gesammelt übernommen.
- Nach dem Einstellen per DX-Meldung liest das Programm Frequenz und Betriebsart vom Gerät zurück und meldet im Protokoll „✓ Gerät bestätigt“ oder eine Abweichung.
- Selbsttest prüft zusätzlich DX-Cluster-Auswertung, Gerätesteuerung, die digitalen Decoder und die Übersetzungen.

### Geändert
- Umstellung auf .NET 10 (benötigt die kostenlose „.NET 10 Desktop Runtime“; das Setup prüft das und öffnet bei Bedarf die Download-Seite).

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
