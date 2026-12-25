using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Übersetzt die CAT-Zwischensprache (FT-991A-Befehle wie FA, MD0, IF, SM0, AG0 …) in CI-V-Rahmen und die Antworten zurück.
    /// Für das übrige Programm (Ft991a-Sitzung, LiveController, RigControl) sieht ein Icom-Gerät dadurch aus wie ein CAT-Gerät.
    /// Jeder Befehl wird synchron ausgeführt: senden, Echo überspringen, auf Antwort oder OK (FB) / NG (FA) warten.
    /// NG, Zeitüberschreitung, gesperrte und nicht unterstützte Befehle ergeben die Antwort „?;“ (wie beim FT-991A).
    /// </summary>
    public sealed class CivCatBridge : ICatTransport, ICatPower
    {
        /// <summary>Wartezeit je CI-V-Abfrage. Bei 19200 Bd und mehr antwortet das Gerät in wenigen Millisekunden.</summary>
        public int TimeoutMs = 300;

        private readonly ICivPort port;
        private readonly IcomProfile profile;
        private readonly CivParser parser = new CivParser();
        private readonly Queue<string> answers = new Queue<string>();
        private readonly byte[] rx = new byte[256];
        /// <summary>Speicherbetrieb, nachdem das Programm einen Kanal aufgerufen hat (MCnnn → 08); IF meldet dann P7 = 1.</summary>
        private bool memoryMode;
        private string memoryChannel = "001";
        /// <summary>Zuletzt gelesene oder gesetzte Frequenz (für bandabhängige Werte wie Leistung und Abschwächer); -1 = unbekannt.</summary>
        private long lastHz = -1;

        /// <summary>Letzter gesendeter und empfangener Rahmen (für Selbsttest und Fehlersuche).</summary>
        public byte[] LastSent { get; private set; }
        public CivFrame LastReply { get; private set; }

        public CivCatBridge(ICivPort port, IcomProfile profile)
        {
            this.port = port;
            this.profile = profile;
        }

        public bool IsSimulation { get { return port.IsSimulation; } }
        public ICivPort Port { get { return port; } }

        public void Send(string command)
        {
            command = TxGuard.Filter(command); // Sendesperre schon in der Zwischensprache (TX1, MX1 …)
            if (string.IsNullOrEmpty(command)) return;
            foreach (var part in command.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string a;
                try { a = Handle(part.Trim()); }
                catch (ArgumentOutOfRangeException) { a = "?;"; }
                if (a != null) answers.Enqueue(a);
            }
        }

        public string ReadAnswer(int timeoutMs) { return answers.Count > 0 ? answers.Dequeue() : null; }

        public void DiscardInput()
        {
            answers.Clear();
            parser.Clear();
            port.DiscardInput();
        }

        public void Dispose() { port.Dispose(); }

        // ------------------------------------------------------------ Gerät ein/aus

        /// <summary>Einschalten: Weckzeichen FE und 18 01. Keine Antwort abwarten, das Gerät startet erst. // ungeprüft am Gerät</summary>
        public void PowerOn()
        {
            DiscardInput();
            memoryMode = false; lastHz = -1;
            var frame = CivFrame.Build(profile.Address, CivFrame.Controller, 0x18, 0x01);
            LastSent = frame;
            port.WriteWake(frame);
        }

        /// <summary>Ausschalten: 18 00. // ungeprüft am Gerät</summary>
        public void PowerOff() { memoryMode = false; Set(0x18, 0x00); }

        // ------------------------------------------------------------ CI-V-Austausch

        private enum Result { Data, Ok, Ng, NoAnswer, Blocked }

        /// <summary>Rahmen senden und auf die Antwort warten. Bei Abfragen enthält data die Bytes nach dem Befehl.</summary>
        private Result Exchange(byte[] payload, bool query, out byte[] data)
        {
            data = null;
            parser.Clear();
            port.DiscardInput();
            var frame = CivFrame.Build(profile.Address, CivFrame.Controller, payload);
            LastSent = frame;
            if (!port.Write(frame)) return Result.Blocked;
            DateTime end = DateTime.Now.AddMilliseconds(TimeoutMs);
            while (true)
            {
                int left = (int)(end - DateTime.Now).TotalMilliseconds;
                if (left <= 0) return Result.NoAnswer;
                int n = port.Read(rx, left);
                if (n <= 0) { if (port.IsSimulation) return Result.NoAnswer; continue; }
                foreach (var f in parser.Feed(rx, n))
                {
                    // Echo des eigenen Befehls (CI-V-Bus bzw. „CI-V USB Echo Back“ ON) und Meldungen an andere überspringen
                    if (f.To != CivFrame.Controller || f.From != profile.Address) continue;
                    LastReply = f;
                    if (f.IsOk) { if (!query) return Result.Ok; continue; }
                    if (f.IsNg) return Result.Ng;
                    if (query && f.StartsWith(payload))
                    {
                        data = f.Payload.Skip(payload.Length).ToArray();
                        return Result.Data;
                    }
                    // sonstige Antworten (z. B. Transceive-Meldungen 00/01) ignorieren
                }
            }
        }

        private byte[] Query(params byte[] payload)
        {
            byte[] data;
            return Exchange(payload, true, out data) == Result.Data ? data : null;
        }

        private bool Set(params byte[] payload)
        {
            byte[] data;
            return Exchange(payload, false, out data) == Result.Ok;
        }

        private static byte[] Cat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0); b.CopyTo(r, a.Length);
            return r;
        }

        // ------------------------------------------------------------ Zwischensprache → CI-V

        /// <summary>Ein Befehl ohne ';'. Liefert die Antwort in der Zwischensprache oder null (Set-Befehl ohne Antwort).</summary>
        private string Handle(string c)
        {
            if (c == "ID")
            {
                var d = Query(0x19, 0x00); // Geräte-ID = CI-V-Adresse
                return d != null && d.Length >= 1 ? "ID" + d[0].ToString("X2") + ";" : null;
            }
            if (c == "AI") return "AI0;";            // Auto-Information gibt es so nicht (CI-V Transceive bleibt wie am Gerät eingestellt)
            if (c == "AI0" || c == "AI1") return null;
            if (c == "IF") return ReadIf();
            if (c == "FA") { long hz = ReadFrequency(); return hz >= 0 ? "FA" + hz.ToString("D9") + ";" : null; }
            if (c.StartsWith("FA") && c.Length == 11)
            {
                long hz;
                if (!long.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out hz)) return "?;";
                if (!Set(Cat(new byte[] { 0x05 }, Bcd.FrequencyToBcd(hz)))) return "?;";
                lastHz = hz;
                return null;
            }
            if (c == "MD0") { char m = ReadMode(); return m != '\0' ? "MD0" + m + ";" : null; }
            if (c.StartsWith("MD0") && c.Length == 4) return SetMode(c[3]) ? null : "?;";
            // Messwerte in die Skala des Programms umrechnen (S9 = 130 wie beim FT-991A, Po in Watt, SWR)
            if (c == "SM0") return Meter("SM0", 0x02, IcomMeter.SRaw);
            if (c == "RM4") return Meter("RM4", 0x13, IcomMeter.AlcRaw); // ALC
            if (c == "RM5") return Meter("RM5", 0x11, v => IcomMeter.PoRaw(v, MaxPower(false))); // Po
            if (c == "RM6") return Meter("RM6", 0x12, IcomMeter.SwrRaw); // SWR
            if (c == "MA")
            {
                // Speicher → VFO: bei Icom einfach VFO-Betrieb wählen (07); dabei wird nichts gespeichert
                if (!Set(0x07)) return "?;";
                memoryMode = false;
                return null;
            }
            if (c.StartsWith("MC") && c.Length == 5)
            {
                int ch;
                if (!int.TryParse(c.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out ch) || ch < 1 || ch > 99) return "?;";
                return SelectMemory(ch) ? null : "?;";
            }
            // Kanal ▲ / ▼ (FT-991A CH0/CH1): bei Icom den nächsten Kanal direkt aufrufen
            if (c == "CH0" || c == "CH1")
            {
                int ch = int.Parse(memoryChannel, CultureInfo.InvariantCulture);
                if (memoryMode) ch += c == "CH0" ? 1 : -1;
                if (ch > 99) ch = 1; else if (ch < 1) ch = 99;
                return SelectMemory(ch) ? null : "?;";
            }
            // Menü- und Speichersicherung für Icom gibt es noch nicht: ohne Busverkehr ablehnen
            if (c.StartsWith("EX") || c.StartsWith("MT")) return "?;";

            var map = FuncMap.FirstOrDefault(m => c.StartsWith(m.Prefix, StringComparison.Ordinal));
            if (map != null)
            {
                if (c.Length == map.Prefix.Length) return map.Read(this);
                return map.Write(this, c.Substring(map.Prefix.Length)) ? null : "?;";
            }
            return "?;"; // in der Zwischensprache unbekannt bzw. bei Icom nicht vorhanden (z. B. PC, VX, CH0)
        }

        private long ReadFrequency()
        {
            var d = Query(0x03);
            long hz = d != null && d.Length >= 5 ? Bcd.BcdToFrequency(d, 0, 5) : -1;
            if (hz >= 0) lastHz = hz;
            return hz;
        }

        /// <summary>
        /// Höchstleistung auf dem aktuellen Band. fresh: Frequenz vorher am Gerät abfragen (Lesen/Setzen der Leistung, wenn das
        /// Gerät bandabhängige Werte hat), sonst genügt die zuletzt gelesene (Messwerte im laufenden Betrieb).
        /// </summary>
        private double MaxPower(bool fresh) { return profile.MaxPowerWattsAt(CurrentHz(fresh)); }

        private long CurrentHz(bool fresh)
        {
            if (profile.IsIc7110 && (fresh || lastHz < 0)) ReadFrequency();
            return lastHz;
        }

        /// <summary>04 lesen: (Mode, Filter 1–3) oder null.</summary>
        private byte[] ReadModeRaw()
        {
            var d = Query(0x04);
            return d != null && d.Length >= 1 ? d : null;
        }

        /// <summary>1A 06 lesen: Datenmodus ein? null = unbekannt. // ungeprüft am Gerät (Datenformat IC-705)</summary>
        private bool? ReadDataMode()
        {
            var d = Query(0x1A, 0x06);
            return d != null && d.Length >= 1 ? d[0] != 0x00 : (bool?)null;
        }

        private char ReadMode()
        {
            var m = ReadModeRaw();
            if (m == null) return '\0';
            bool data = CivMode.HasDataMode(m[0]) && ReadDataMode() == true;
            return CivMode.FromCiv(m[0], data);
        }

        /// <summary>
        /// Betriebsart setzen: 06 &lt;Mode&gt; &lt;Filter&gt; (der eingestellte Filter FIL1–3 bleibt), danach in SSB/AM/FM
        /// den Datenmodus mit 1A 06 &lt;00|01&gt; &lt;Filter&gt; (aus: 00 00). // ungeprüft am Gerät (1A 06 mit Filterbyte)
        /// </summary>
        private bool SetMode(char code)
        {
            byte mode; bool data;
            if (!CivMode.ToCiv(code, out mode, out data)) return false;
            var cur = ReadModeRaw();
            byte fil = cur != null && cur.Length >= 2 && cur[1] >= 1 && cur[1] <= 3 ? cur[1] : (byte)0x01;
            if (!Set(0x06, mode, fil)) return false;
            if (!CivMode.HasDataMode(mode)) return true;
            return Set(0x1A, 0x06, data ? (byte)0x01 : (byte)0x00, data ? fil : (byte)0x00);
        }

        private string ReadIf()
        {
            long hz = ReadFrequency();
            if (hz < 0) return null;
            char mode = ReadMode();
            if (mode == '\0') mode = '0';
            // Aufbau wie beim FT-991A: IF + Kanal(3) + Frequenz(9) + Clarifier(+0000) + RX/TX-Clar(00) + Mode + P7 + P8 + P9(2) + P10
            return "IF" + memoryChannel + hz.ToString("D9") + "+000000" + mode + (memoryMode ? "1" : "0") + "0000;";
        }

        /// <summary>15 xx: Messwert 0000–0255 (2 Byte BCD), umgerechnet → Antwort prefix + 3 Ziffern.</summary>
        private string Meter(string prefix, byte sub, Func<int, int> convert)
        {
            var d = Query(0x15, sub);
            int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1;
            if (v < 0) return null;
            v = Math.Max(0, Math.Min(255, convert(v)));
            return prefix + v.ToString("000", CultureInfo.InvariantCulture) + ";";
        }

        /// <summary>
        /// Speicherkanal aufrufen: 08 (Speicherbetrieb) und 08 &lt;Kanal 2 Byte BCD&gt;. Es wird nichts gespeichert.
        /// IC-705/IC-7110: Kanal innerhalb der eingestellten Speichergruppe. // ungeprüft am Gerät
        /// </summary>
        private bool SelectMemory(int ch)
        {
            if (!Set(0x08)) return false;
            if (!Set(Cat(new byte[] { 0x08 }, Bcd.ToBcd(ch, 2)))) return false;
            memoryMode = true; memoryChannel = ch.ToString("D3");
            lastHz = -1; // der Kanal kann auf einem anderen Band liegen
            return true;
        }

        // ------------------------------------------------------------ Rohzugriff für Sicherung/Wiederherstellung (IcomBackup)

        /// <summary>Abfrage mit beliebiger Payload: Daten nach der Payload, oder null (NG/keine Antwort). ng = Gerät meldet NG.</summary>
        public byte[] RawQuery(byte[] payload, out bool ng)
        {
            byte[] data;
            var r = Exchange(payload, true, out data);
            ng = r == Result.Ng;
            return r == Result.Data ? data : null;
        }

        /// <summary>Set-Befehl mit beliebiger Payload; true bei OK (FB). Läuft wie alles durch TxGuard.</summary>
        public bool RawSet(byte[] payload)
        {
            byte[] data;
            return Exchange(payload, false, out data) == Result.Ok;
        }

        // ------------------------------------------------------------ Live-Funktionen

        private sealed class CivFunc
        {
            public string Prefix;
            public Func<CivCatBridge, string> Read;
            public Func<CivCatBridge, string, bool> Write;
        }

        /// <summary>Pegel 14 xx: 0000–0255 (2 Byte BCD), Zwischensprache 3 Ziffern.</summary>
        private static CivFunc Level(string prefix, byte sub)
        {
            return new CivFunc
            {
                Prefix = prefix,
                Read = b => { var d = b.Query(0x14, sub); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; return v >= 0 ? prefix + v.ToString("000", CultureInfo.InvariantCulture) + ";" : null; },
                Write = (b, s) => { int v; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v <= 255 && b.Set(Cat(new byte[] { 0x14, sub }, Bcd.ToBcd(v, 2))); }
            };
        }

        /// <summary>Ein Byte mit fester Wertetabelle (Zwischensprache ↔ CI-V), z. B. 16 22 00/01.</summary>
        private static CivFunc ByteFunc(string prefix, byte[] cmd, params object[] pairs)
        {
            var toCiv = new Dictionary<string, byte>();
            var fromCiv = new Dictionary<byte, string>();
            for (int i = 0; i < pairs.Length; i += 2) { toCiv[(string)pairs[i]] = (byte)(int)pairs[i + 1]; fromCiv[(byte)(int)pairs[i + 1]] = (string)pairs[i]; }
            return new CivFunc
            {
                Prefix = prefix,
                Read = b => { var d = b.Query(cmd); string v; return d != null && d.Length >= 1 && fromCiv.TryGetValue(d[0], out v) ? prefix + v + ";" : d != null ? "?;" : null; },
                Write = (b, s) => { byte x; return toCiv.TryGetValue(s, out x) && b.Set(Cat(cmd, new[] { x })); }
            };
        }

        private static readonly CivFunc[] FuncMap =
        {
            Level("AG0", 0x01),   // AF-Pegel 14 01
            Level("RG0", 0x02),   // RF-Pegel 14 02
            Level("SQ0", 0x03),   // Squelch 14 03
            Level("RL0", 0x06),   // NR-Stufe 14 06
            Level("NL0", 0x12),   // NB-Stufe 14 12 // ungeprüft am Gerät
            ByteFunc("NB0", new byte[] { 0x16, 0x22 }, "0", 0x00, "1", 0x01),               // NB
            ByteFunc("NR0", new byte[] { 0x16, 0x40 }, "0", 0x00, "1", 0x01),               // NR
            ByteFunc("BC0", new byte[] { 0x16, 0x41 }, "0", 0x00, "1", 0x01),               // Auto-Notch
            ByteFunc("BP00", new byte[] { 0x16, 0x48 }, "000", 0x00, "001", 0x01),          // manueller Notch
            ByteFunc("PA0", new byte[] { 0x16, 0x02 }, "0", 0x00, "1", 0x01, "2", 0x02),    // Vorverstärker OFF/P.AMP1/P.AMP2
            ByteFunc("GT0", new byte[] { 0x16, 0x12 }, "1", 0x01, "2", 0x02, "3", 0x03),    // AGC FAST/MID/SLOW
            new CivFunc // Abschwächer 11: aus / 20 dB (IC-7110 auf VHF/UHF 10 dB) // ungeprüft am Gerät (IC-705, IC-7110)
            {
                Prefix = "RA0",
                Read = b => { var d = b.Query(0x11); return d == null ? null : d.Length < 1 ? "?;" : d[0] == 0x00 ? "RA00;" : "RA01;"; },
                Write = (b, s) => s == "0" ? b.Set(0x11, 0x00) : s == "1" && b.Set(0x11, b.profile.AttenuatorOn(b.CurrentHz(true)))
            },
            new CivFunc // Sendeleistung 14 0A (0000–0255 = 0–100 % der Höchstleistung) → Watt
            {
                Prefix = "PC",
                Read = b => { var d = b.Query(0x14, 0x0A); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; return v >= 0 ? "PC" + ((int)Math.Round(v * b.MaxPower(true) / 255.0)).ToString("000", CultureInfo.InvariantCulture) + ";" : null; },
                Write = (b, s) =>
                {
                    int w; if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out w) || w > b.profile.MaxPowerWatts) return false;
                    int raw = (int)Math.Round(w * 255.0 / b.MaxPower(true)); // mehr als das Band hergibt → Höchstleistung des Bands
                    return b.Set(Cat(new byte[] { 0x14, 0x0A }, Bcd.ToBcd(Math.Min(255, raw), 2)));
                }
            },
            new CivFunc // IF-Shift = PBT innen (14 07) und außen (14 08) gemeinsam verschoben; 0128 = Mitte, 25 Hz je Schritt (wie Hamlib) // ungeprüft am Gerät
            {
                Prefix = "IS0",
                Read = b => { var d = b.Query(0x14, 0x07); int v = d != null && d.Length >= 2 ? Bcd.FromBcd(d, 0, 2) : -1; if (v < 0) return null; int hz = (v - 128) * 25; return "IS0" + (hz < 0 ? "-" : "+") + Math.Abs(hz).ToString("0000", CultureInfo.InvariantCulture) + ";"; },
                Write = (b, s) =>
                {
                    int hz; if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out hz)) return false;
                    var v = Bcd.ToBcd(Math.Max(0, Math.Min(255, 128 + (int)Math.Round(hz / 25.0))), 2);
                    return b.Set(Cat(new byte[] { 0x14, 0x07 }, v)) && b.Set(Cat(new byte[] { 0x14, 0x08 }, v));
                }
            },
            new CivFunc // ZF-Filterbreite 1A 03 (1 Byte BCD; SSB/CW 00–40, RTTY 00–31, AM 00–49) // ungeprüft am Gerät
            {
                Prefix = "SH0",
                Read = b => { var d = b.Query(0x1A, 0x03); int v = d != null && d.Length >= 1 ? Bcd.FromBcd(d, 0, 1) : -1; return v >= 0 ? "SH0" + v.ToString("00", CultureInfo.InvariantCulture) + ";" : d != null ? "?;" : null; },
                Write = (b, s) => { int v; return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) && v <= 49 && b.Set(0x1A, 0x03, Bcd.ToBcd(v, 1)[0]); }
            },
            new CivFunc // Filter FIL1–3: steht in 04 (Mode, Filter); gesetzt mit 06 <aktueller Mode> <Filter>
            {
                Prefix = "FL0",
                Read = b => { var m = b.ReadModeRaw(); return m != null && m.Length >= 2 && m[1] >= 1 && m[1] <= 3 ? "FL0" + m[1] + ";" : m != null ? "?;" : null; },
                Write = (b, s) =>
                {
                    int fil; var m = b.ReadModeRaw();
                    if (m == null || !int.TryParse(s, out fil) || fil < 1 || fil > 3) return false;
                    if (!b.Set(0x06, m[0], (byte)fil)) return false;
                    // Datenmodus behält den Filter nur, wenn er mitgesetzt wird // ungeprüft am Gerät
                    if (CivMode.HasDataMode(m[0]) && b.ReadDataMode() == true) return b.Set(0x1A, 0x06, 0x01, (byte)fil);
                    return true;
                }
            },
        };
    }
}
