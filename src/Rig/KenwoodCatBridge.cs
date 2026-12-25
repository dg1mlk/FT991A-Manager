using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Übersetzt die CAT-Zwischensprache (FT-991A-Befehle wie FA, MD0, IF, SM0, AG0 …) in Kenwood-Befehle (TS-590S) und die
    /// Antworten zurück. Für das übrige Programm sieht der TS-590S dadurch aus wie ein FT-991A.
    /// Grundlage: Kenwood „PC Control Command Reference for the TS-590S“ (2010). Kenwood bestätigt Set-Befehle nicht;
    /// damit ein Fehler („?;“) dem richtigen Befehl zugeordnet wird, folgt jedem Set-Befehl ein „ID;“ als Abschluss.
    /// Nicht unterstützte, gesperrte und fehlerhafte Befehle ergeben „?;“ (wie beim FT-991A).
    /// </summary>
    public sealed class KenwoodCatBridge : ICatTransport, ICatPower
    {
        /// <summary>Wartezeit je Abfrage. Bei 115200 Bd (USB) antwortet das Gerät in wenigen Millisekunden. // ungeprüft am Gerät</summary>
        public int TimeoutMs = 400;

        private readonly IKenwoodPort port;
        private readonly KenwoodProfile profile;
        private readonly Queue<string> answers = new Queue<string>();
        private bool memoryMode, transmitting;
        private int memoryChannel;
        private char mode = '\0';
        private DateTime modeTime = DateTime.MinValue;

        /// <summary>Letzter gesendeter Befehl und letzte Antwort (für Selbsttest und Fehlersuche).</summary>
        public string LastSent { get; private set; }
        public string LastReply { get; private set; }

        public KenwoodCatBridge(IKenwoodPort port, KenwoodProfile profile)
        {
            this.port = port;
            this.profile = profile;
        }

        public bool IsSimulation { get { return port.IsSimulation; } }
        public IKenwoodPort Port { get { return port; } }

        public void Send(string command)
        {
            command = TxGuard.Filter(command); // Sendesperre schon in der Zwischensprache (TX1, MX1 …)
            if (string.IsNullOrEmpty(command)) return;
            foreach (var part in command.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string a;
                try { a = Handle(part.Trim()); }
                catch (ArgumentOutOfRangeException) { a = "?;"; }
                catch (FormatException) { a = "?;"; }
                if (a != null) answers.Enqueue(a);
            }
        }

        public string ReadAnswer(int timeoutMs) { return answers.Count > 0 ? answers.Dequeue() : null; }

        public void DiscardInput()
        {
            answers.Clear();
            port.DiscardInput();
        }

        public void Dispose() { port.Dispose(); }

        // ------------------------------------------------------------ Gerät ein/aus

        /// <summary>
        /// Einschalten laut Befehlsreferenz (PS): Leerbefehl „;“ zum Wecken, mehr als 200 ms warten, innerhalb von 2 s „PS1;“.
        /// // ungeprüft am Gerät
        /// </summary>
        public void PowerOn()
        {
            DiscardInput(); ResetState();
            port.Write(";");
            if (!port.IsSimulation) System.Threading.Thread.Sleep(400);
            LastSent = "PS1;";
            port.Write("PS1;");
        }

        /// <summary>Ausschalten mit PS0 (nicht PS9: Stromsparmodus). Ohne ID-Abschluss, das Gerät antwortet danach nicht mehr. // ungeprüft am Gerät</summary>
        public void PowerOff()
        {
            DiscardInput(); ResetState();
            LastSent = "PS0;";
            port.Write("PS0;");
        }

        private void ResetState() { mode = '\0'; memoryMode = false; transmitting = false; }

        // ------------------------------------------------------------ Austausch mit dem Gerät

        /// <summary>Abfrage: Antwort mit diesem Präfix (inkl. ';'), null bei Fehler („?;“, „E;“, „O;“), Sperre oder Zeitüberschreitung.</summary>
        private string Query(string cmd, string prefix)
        {
            port.DiscardInput();
            LastSent = cmd + ";";
            if (!port.Write(cmd + ";")) return null;
            DateTime end = DateTime.Now.AddMilliseconds(TimeoutMs);
            while (true)
            {
                int left = (int)(end - DateTime.Now).TotalMilliseconds;
                if (left <= 0) return null;
                string a = port.Read(left);
                if (a == null) { if (port.IsSimulation) return null; continue; }
                a = a.TrimStart('\r', '\n');
                LastReply = a;
                if (a == "?;" || a == "E;" || a == "O;") return null;
                if (a.StartsWith(prefix, StringComparison.Ordinal)) return a;
                // sonstige Meldungen (z. B. Auto-Information) überspringen
            }
        }

        /// <summary>
        /// Set-Befehl mit „ID;“ als Abschluss: true, wenn das Gerät die ID ohne vorheriges „?;“ meldet.
        /// // ungeprüft am Gerät (Reihenfolge der Antworten bei zwei Befehlen in einer Zeile)
        /// </summary>
        private bool Set(string cmd)
        {
            port.DiscardInput();
            LastSent = cmd + ";";
            if (!port.Write(cmd + ";")) return false;
            if (!port.Write("ID;")) return false;
            DateTime end = DateTime.Now.AddMilliseconds(TimeoutMs);
            while (true)
            {
                int left = (int)(end - DateTime.Now).TotalMilliseconds;
                if (left <= 0) return false;
                string a = port.Read(left);
                if (a == null) { if (port.IsSimulation) return false; continue; }
                a = a.TrimStart('\r', '\n');
                LastReply = a;
                if (a == "?;" || a == "E;" || a == "O;") return false;
                if (a.StartsWith("ID", StringComparison.Ordinal)) return true;
            }
        }

        private static int Num(string s)
        {
            int v;
            return int.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        // ------------------------------------------------------------ Zwischensprache → Kenwood

        /// <summary>Ein Befehl ohne ';'. Liefert die Antwort in der Zwischensprache oder null (Set-Befehl ohne Antwort).</summary>
        private string Handle(string c)
        {
            if (c == "ID") { var a = Query("ID", "ID"); return a; }
            if (c == "AI") return "AI0;"; // Auto-Information bleibt aus (wird beim Verbinden abgeschaltet)
            if (c == "AI0" || c == "AI1") { Set("AI0"); return null; }
            if (c == "IF") return ReadIf();
            if (c == "FA") { long hz = ReadFrequency(); return hz >= 0 ? "FA" + hz.ToString("D9") + ";" : null; }
            if (c.StartsWith("FA") && c.Length == 11)
            {
                long hz;
                if (!long.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) return "?;";
                return Set("FA" + hz.ToString("D11")) ? null : "?;";
            }
            if (c == "MD0") { char m = ReadMode(); return m != '\0' ? "MD0" + m + ";" : null; }
            if (c.StartsWith("MD0") && c.Length == 4) return SetMode(c[3]) ? null : "?;";

            // Messwerte in die Skala des Programms umrechnen (S9 = 130 wie beim FT-991A, Po in Watt, SWR)
            if (c == "SM0")
            {
                if (transmitting) return "SM0000;"; // beim Senden zeigt SM die Leistung
                int d = Dots(Query("SM0", "SM0"), 3);
                return d >= 0 ? "SM0" + KenwoodMeter.SRaw(d).ToString("000", CultureInfo.InvariantCulture) + ";" : null;
            }
            if (c == "RM5")
            {
                if (!transmitting) return "RM5000;";
                int d = Dots(Query("SM0", "SM0"), 3);
                return d >= 0 ? "RM5" + KenwoodMeter.PoRaw(d, profile.MaxPowerWatts).ToString("000", CultureInfo.InvariantCulture) + ";" : null;
            }
            if (c == "RM6" || c == "RM4")
            {
                if (!transmitting) return c + "000;";
                // RM1 = SWR, RM3 = ALC; „RM;“ liefert alle drei Messwerte nacheinander
                int d = ReadMeterOf(c == "RM6" ? '1' : '3');
                if (d < 0) return null;
                int raw = c == "RM6" ? KenwoodMeter.SwrRaw(d) : KenwoodMeter.AlcRaw(d);
                return c + raw.ToString("000", CultureInfo.InvariantCulture) + ";";
            }

            if (c == "MA")
            {
                // Speicher → VFO: VFO A wählen (FR0); dabei wird nichts gespeichert
                if (!Set("FR0")) return "?;";
                memoryMode = false;
                return null;
            }
            if (c.StartsWith("MC") && c.Length == 5)
            {
                int ch;
                if (!int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out ch) || ch > KenwoodBackup.LastChannel) return "?;";
                return SelectMemory(ch) ? null : "?;";
            }
            // Kanal ▲ / ▼: nächsten Kanal direkt aufrufen (CH0/CH1 würden beim Kenwood im VFO-Betrieb die Frequenz drehen)
            if (c == "CH0" || c == "CH1")
            {
                int ch = memoryChannel;
                if (memoryMode) ch += c == "CH0" ? 1 : -1;
                if (ch > 99) ch = 0; else if (ch < 0) ch = 99;
                return SelectMemory(ch) ? null : "?;";
            }
            // Menü- und Speicherbefehle des FT-991A gibt es beim Kenwood nicht (Sicherung über KenwoodBackup)
            if (c.StartsWith("EX") || c.StartsWith("MT")) return "?;";

            var map = FuncMap.FirstOrDefault(m => c.StartsWith(m.Prefix, StringComparison.Ordinal));
            if (map != null)
            {
                if (c.Length == map.Prefix.Length) return map.Read(this);
                return map.Write(this, c.Substring(map.Prefix.Length)) ? null : "?;";
            }
            return "?;";
        }

        /// <summary>Messwert aus einer Antwort wie „SM00012;“ oder „RM10003;“ (Punkte 0–30), ab Position start; -1 = keiner.</summary>
        private static int Dots(string a, int start)
        {
            if (a == null || a.Length < start + 5) return -1;
            return KenwoodMeter.ParseDots(a.Substring(start, 4));
        }

        /// <summary>„RM;“ lesen (drei Antworten RM1/RM2/RM3) und den gewünschten Messwert herausnehmen.</summary>
        private int ReadMeterOf(char which)
        {
            port.DiscardInput();
            if (!port.Write("RM;")) return -1;
            DateTime end = DateTime.Now.AddMilliseconds(TimeoutMs);
            for (int n = 0; n < 3; )
            {
                int left = (int)(end - DateTime.Now).TotalMilliseconds;
                if (left <= 0) return -1;
                string a = port.Read(left);
                if (a == null) { if (port.IsSimulation) return -1; continue; }
                if (!a.StartsWith("RM")) continue;
                n++;
                if (a.Length >= 8 && a[2] == which) return Dots(a, 3);
            }
            return -1;
        }

        private long ReadFrequency()
        {
            string a = Query("FA", "FA");
            long hz;
            return a != null && a.Length >= 14 && long.TryParse(a.Substring(2, 11), NumberStyles.None, CultureInfo.InvariantCulture, out hz) ? hz : -1;
        }

        /// <summary>Betriebsart aus MD und DA (Datenmodus); '\0' = keine Antwort.</summary>
        private char ReadMode()
        {
            string a = Query("MD", "MD");
            if (a == null || a.Length < 4) return '\0';
            char md = a[2];
            bool data = false;
            if (KenwoodMode.HasDataMode(md))
            {
                string d = Query("DA", "DA");
                data = d != null && d.Length >= 4 && d[2] == '1';
            }
            mode = KenwoodMode.FromKenwood(md, data);
            modeTime = DateTime.Now;
            return mode;
        }

        /// <summary>Aktuelle Betriebsart für Filterbefehle (höchstens 1 s alt, sonst neu lesen).</summary>
        private char CurrentMode()
        {
            if (mode != '\0' && (DateTime.Now - modeTime).TotalMilliseconds < 1000) return mode;
            return ReadMode();
        }

        /// <summary>Betriebsart setzen: MD, danach in LSB/USB/FM den Datenmodus mit DA0/DA1.</summary>
        private bool SetMode(char code)
        {
            char md; bool data;
            if (!KenwoodMode.ToKenwood(code, out md, out data)) return false;
            if (!Set("MD" + md)) return false;
            if (KenwoodMode.HasDataMode(md) && !Set(data ? "DA1" : "DA0")) return false;
            mode = KenwoodMode.FromKenwood(md, data);
            modeTime = DateTime.Now;
            return true;
        }

        /// <summary>
        /// Status wie beim FT-991A: IF + Kanal(3) + Frequenz(9) + Clarifier(+0000) + RX/TX-Clar(00) + Mode + P7 + P8 + P9(2) + P10.
        /// Aus Kenwood-IF (38 Zeichen): Frequenz 3–13, Kanal 26–28, TX 29, Mode 30, Funktion 31 (2 = Speicher).
        /// Laut Befehlsreferenz liefert IF im Datenmodus keinen Status – dann aus FA, MD/DA und FR zusammensetzen.
        /// </summary>
        private string ReadIf()
        {
            string a = Query("IF", "IF");
            long hz = -1; char md = '\0';
            if (a != null && a.Length >= 38 && long.TryParse(a.Substring(2, 11), NumberStyles.None, CultureInfo.InvariantCulture, out hz))
            {
                int ch = Num(a.Substring(25, 3));
                if (ch >= 0) memoryChannel = ch;
                transmitting = a[28] == '1';
                md = a[29];
                memoryMode = a[30] == '2';
            }
            else
            {
                hz = ReadFrequency();
                if (hz < 0) return null;
                string fr = Query("FR", "FR");
                if (fr != null && fr.Length >= 4) memoryMode = fr[2] == '2';
                transmitting = false;
            }
            char m;
            if (md != '\0' && !KenwoodMode.HasDataMode(md)) { m = KenwoodMode.FromKenwood(md, false); mode = m; modeTime = DateTime.Now; }
            else m = ReadMode(); // LSB/USB/FM: Datenmodus steht nicht im IF
            if (m == '\0') m = '0';
            return "IF" + memoryChannel.ToString("D3") + hz.ToString("D9") + "+000000" + m + (memoryMode ? "1" : "0") + "0000;";
        }

        /// <summary>Speicherkanal aufrufen: FR2 (Speicherbetrieb) und MCnnn. Es wird nichts gespeichert.</summary>
        private bool SelectMemory(int ch)
        {
            if (!Set("FR2")) return false;
            if (!Set("MC" + ch.ToString("000"))) return false;
            memoryMode = true; memoryChannel = ch;
            return true;
        }

        // ------------------------------------------------------------ Rohzugriff für Sicherung/Wiederherstellung (KenwoodBackup)

        /// <summary>Abfrage mit beliebigem Kenwood-Befehl (ohne ';'): Antwort mit diesem Präfix oder null.</summary>
        public string RawQuery(string cmd, string prefix) { return Query(cmd, prefix); }

        /// <summary>Set-Befehl (ohne ';'); true, wenn das Gerät ihn ohne Fehler angenommen hat. Läuft wie alles durch TxGuard.</summary>
        public bool RawSet(string cmd) { return Set(cmd); }

        // ------------------------------------------------------------ Live-Funktionen

        private sealed class KwFunc
        {
            public string Prefix;
            public Func<KenwoodCatBridge, string> Read;
            public Func<KenwoodCatBridge, string, bool> Write;
        }

        /// <summary>Zahl mit fester Stellenzahl: Zwischensprache prefix+Wert ↔ Kenwood kw+Wert.</summary>
        private static KwFunc Number(string prefix, string kw, int digits, int min, int max)
        {
            return new KwFunc
            {
                Prefix = prefix,
                Read = b => { string a = b.Query(kw, kw); if (a == null) return "?;"; int v = Num(a.Substring(kw.Length, a.Length - kw.Length - 1)); return v >= 0 ? prefix + v.ToString(new string('0', digits), CultureInfo.InvariantCulture) + ";" : "?;"; },
                Write = (b, s) => { int v = Num(s); return v >= min && v <= max && b.Set(kw + v.ToString(new string('0', digits), CultureInfo.InvariantCulture)); }
            };
        }

        /// <summary>Eine Ziffer (Auswahl): Zwischensprache prefix+Wert ↔ Kenwood kw+Wert (+ suffix beim Setzen), z. B. NR0 1 ↔ NR1.</summary>
        private static KwFunc Digit(string prefix, string kw, string values, string suffix = "")
        {
            return new KwFunc
            {
                Prefix = prefix,
                Read = b => { string a = b.Query(kw, kw); return a != null && a.Length > kw.Length + 1 && values.IndexOf(a[kw.Length]) >= 0 ? prefix + a[kw.Length] + ";" : "?;"; },
                Write = (b, s) => s.Length == 1 && values.IndexOf(s[0]) >= 0 && b.Set(kw + s + suffix)
            };
        }

        /// <summary>Hz-Tabelle der DSP-Bandbreite FW für CW und FSK (Index der Zwischensprache → Hz).</summary>
        private bool UsesFw(char m) { string g = KenwoodFilters.Instance.Group(m); return g == "CW" || g == "FSK"; }

        private static readonly KwFunc[] FuncMap =
        {
            Number("AG0", "AG0", 3, 0, 255),            // AF-Pegel
            Number("RG0", "RG", 3, 0, 255),             // RF-Pegel
            Number("SQ0", "SQ0", 3, 0, 255),            // Squelch
            Number("PC", "PC", 3, 5, 100),              // Sendeleistung in Watt (AM 5–25 W, das Gerät begrenzt selbst)
            Number("RL0", "RL", 2, 0, 10),              // NR-Stufe (NR1 01–10, NR2 00–09) // ungeprüft am Gerät
            Number("NL0", "NL", 3, 1, 10),              // NB-Stufe 001–010
            Number("BP0", "BP", 3, 0, 127),             // Frequenz des manuellen Notch
            Digit("GT0", "GC", "012"),                  // AGC 0 = aus, 1 = SLOW, 2 = FAST
            Digit("NR0", "NR", "012"),                  // NR aus/NR1/NR2
            Digit("NB0", "NB", "012"),                  // NB aus/NB1/NB2
            Digit("BC0", "BC", "012"),                  // Beat Cancel aus/BC1/BC2
            Digit("NT0", "NT", "012", "0"),             // Notch aus/Auto/Manuell (Breite normal)
            Digit("FL0", "FL", "12"),                   // ZF-Filter A/B
            Digit("PA0", "PA", "01"),                   // Vorverstärker (Antwort PAn0)
            new KwFunc // Abschwächer: RA00/RA01, Antwort RAnn00
            {
                Prefix = "RA0",
                Read = b => { string a = b.Query("RA", "RA"); return a != null && a.Length >= 5 ? "RA0" + (Num(a.Substring(2, 2)) > 0 ? "1" : "0") + ";" : "?;"; },
                Write = (b, s) => (s == "0" || s == "1") && b.Set("RA0" + s)
            },
            new KwFunc // Bandbreite: SSB/FM Hochpass-Grenze SH, SSB-DATA Breite SH, AM SH, CW/FSK DSP-Bandbreite FW (Hz)
            {
                Prefix = "SH0",
                Read = b =>
                {
                    char m = b.CurrentMode();
                    if (KenwoodFilters.Instance.Group(m) == null) return "?;";
                    if (b.UsesFw(m))
                    {
                        string a = b.Query("FW", "FW"); if (a == null) return "?;";
                        int idx = KenwoodFilters.Instance.IndexOfHz(m, Num(a.Substring(2, 4)));
                        return idx >= 0 ? "SH0" + idx.ToString("00", CultureInfo.InvariantCulture) + ";" : "?;";
                    }
                    string s = b.Query("SH", "SH"); if (s == null) return "?;";
                    int v = Num(s.Substring(2, 2));
                    return v >= 0 ? "SH0" + v.ToString("00", CultureInfo.InvariantCulture) + ";" : "?;";
                },
                Write = (b, s) =>
                {
                    char m = b.CurrentMode(); int idx = Num(s);
                    int hz = KenwoodFilters.Instance.Hz(m, false, idx);
                    if (hz < 0) return false;
                    return b.UsesFw(m) ? b.Set("FW" + hz.ToString("0000", CultureInfo.InvariantCulture)) : b.Set("SH" + idx.ToString("00", CultureInfo.InvariantCulture));
                }
            },
            new KwFunc // Untere Grenzfrequenz SL (SSB/FM/AM); in SSB-DATA ist SL die Verschiebung (siehe IS0), in CW/FSK gibt es sie nicht
            {
                Prefix = "SL0",
                Read = b =>
                {
                    char m = b.CurrentMode();
                    if (KenwoodFilters.LowCutHz(m, 0) < 0) return "?;";
                    string a = b.Query("SL", "SL"); int v = a != null ? Num(a.Substring(2, 2)) : -1;
                    return v >= 0 ? "SL0" + v.ToString("00", CultureInfo.InvariantCulture) + ";" : "?;";
                },
                Write = (b, s) => { char m = b.CurrentMode(); int v = Num(s); return KenwoodFilters.LowCutHz(m, v) >= 0 && b.Set("SL" + v.ToString("00", CultureInfo.InvariantCulture)); }
            },
            new KwFunc // Filter verschieben: SSB-DATA über SL (Mitte 1000–2210 Hz, Bezug 1500 Hz), CW über IS (300–1000 Hz, Bezug 800 Hz) // ungeprüft am Gerät
            {
                Prefix = "IS0",
                Read = b =>
                {
                    char m = b.CurrentMode(); string g = KenwoodFilters.Instance.Group(m); int shift;
                    if (g == "DATA") { string a = b.Query("SL", "SL"); int idx = a != null ? Num(a.Substring(2, 2)) : -1; if (idx < 0) return "?;"; shift = KenwoodFilters.DataShiftHz(idx) - KenwoodFilters.DataShiftCenter; }
                    else if (g == "CW") { string a = b.Query("IS", "IS"); int hz = a != null && a.Length >= 8 ? Num(a.Substring(3, 4)) : -1; if (hz < 0) return "?;"; shift = hz - KenwoodFilters.CwShiftCenter; }
                    else return "?;";
                    return "IS0" + (shift < 0 ? "-" : "+") + Math.Abs(shift).ToString("0000", CultureInfo.InvariantCulture) + ";";
                },
                Write = (b, s) =>
                {
                    int shift; if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out shift)) return false;
                    char m = b.CurrentMode(); string g = KenwoodFilters.Instance.Group(m);
                    if (g == "DATA") return b.Set("SL" + KenwoodFilters.DataShiftIndex(KenwoodFilters.DataShiftCenter + shift).ToString("00", CultureInfo.InvariantCulture));
                    if (g == "CW")
                    {
                        int hz = Math.Max(300, Math.Min(1000, (int)Math.Round((KenwoodFilters.CwShiftCenter + shift) / 50.0) * 50));
                        return b.Set("IS " + hz.ToString("0000", CultureInfo.InvariantCulture));
                    }
                    return false;
                }
            },
        };
    }
}
