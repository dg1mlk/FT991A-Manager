using System;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Gemeinsame Gerätesteuerung für DX-Cluster, Digital-Reiter usw.
    /// Alle Befehle laufen über den LiveController (er besitzt den COM-Port) – niemals selbst den Port öffnen.
    /// </summary>
    public sealed class RigControl
    {
        private readonly Func<LiveController> live;
        private RadioStatus last;

        /// <summary>Laufender Gerätestatus (Frequenz, Mode, S-Meter); wird im UI-Thread ausgelöst.</summary>
        public event Action<RadioStatus> StatusChanged;

        /// <summary>Meldungen für das Protokoll bzw. die Statuszeile.</summary>
        public event Action<string> Info;

        public RigControl(Func<LiveController> liveController)
        {
            live = liveController;
        }

        /// <summary>true, wenn der Live-Betrieb läuft und Befehle ans Gerät gehen.</summary>
        public bool Connected { get { var l = live(); return l != null && l.Running; } }

        public RadioStatus LastStatus { get { return last; } }
        public long CurrentFrequencyHz { get { return last != null && last.Valid ? last.FrequencyHz : 0; } }

        /// <summary>Vom Hauptfenster aufgerufen, sobald ein neuer Status vorliegt (UI-Thread).</summary>
        public void OnStatus(RadioStatus st)
        {
            last = st;
            if (pendingHz > 0 && st != null && st.Valid && (st.FrequencyHz == pendingHz || (DateTime.Now - pendingAt).TotalSeconds >= 1.5)) pendingHz = 0;
            var h = StatusChanged; if (h != null) h(st);
        }

        /// <summary>
        /// Stellt Frequenz und Betriebsart ein. Ist ein Speicherkanal aktiv, wird zuerst mit „MA“
        /// (Speicher → VFO-A) auf VFO umgeschaltet – dabei wird nichts gespeichert.
        /// mode: "LSB", "USB", "CW", "CW-U", "CW-L", "FM", "FM-N", "AM", "RTTY", "RTTY-LSB", "RTTY-USB",
        /// "DATA", "DATA-USB", "DATA-LSB", "DATA-FM", "C4FM" oder null/"" (Betriebsart unverändert).
        /// </summary>
        public bool Tune(long hz, string mode, string reason = null)
        {
            var l = live();
            if (l == null || !l.Running)
            {
                Say(L.T("Gerät nicht verbunden – bitte im Reiter Live-Betrieb „Live starten“."));
                return false;
            }
            if (!InRxRange(hz))
            {
                Say(L.T("Frequenz außerhalb des Bereichs des FT-991A: ") + FormatMHz(hz) + " MHz");
                return false;
            }
            char code = ModeCode(mode, hz);
            string what = FormatMHz(hz) + " MHz" + (code != '\0' ? " " + MemoryFields.ModeText(code) : "") + (string.IsNullOrEmpty(reason) ? "" : " (" + reason + ")");
            // Als eine Einheit senden: der CAT-Thread schickt MA/MD/FA direkt hintereinander und liest danach zurück.
            // Reihenfolge wichtig: erst Betriebsart, dann Frequenz. Der FT-991A verschiebt beim Moduswechsel
            // (z. B. CW-U -> USB) die VFO-Frequenz um die CW-Ablage (~700 Hz) – mit FA zuletzt bleibt die Frequenz exakt.
            bool fromMemory = last != null && last.Valid && last.State != '0';
            string cmd = (fromMemory ? "MA;" : "") + (code != '\0' ? "MD0" + code + ";" : "") + "FA" + hz.ToString("D9") + ";";
            l.Enqueue(cmd, (fromMemory ? L.F("Speicher → VFO-A (für {0})", what) : "QSY " + what));
            return true;
        }

        // ------------------------------------------------------------ Abstimmen (Kopfanzeige, Live-Reiter)

        private long pendingHz;
        private DateTime pendingAt;
        private System.Windows.Forms.Timer sendTimer;

        /// <summary>Neue Zielfrequenz zum sofortigen Anzeigen (vor der Rückmeldung des Geräts); 0 = keine.</summary>
        public event Action<long> FrequencyPreview;

        /// <summary>Angezeigte Frequenz: beim schnellen Abstimmen das Ziel, sonst der Gerätestand.</summary>
        public long DisplayFrequencyHz
        {
            get { return pendingHz > 0 && (DateTime.Now - pendingAt).TotalSeconds < 1.5 ? pendingHz : CurrentFrequencyHz; }
        }

        /// <summary>
        /// Schnelles Abstimmen (Mausrad, −/+): nur die Frequenz, ohne Protokollzeile und Rücklesen; mehrere Schritte kurz
        /// hintereinander werden zusammengefasst (es geht nur der letzte an das Gerät). Im Speicherbetrieb wie Tune (erst VFO).
        /// </summary>
        public bool SetFrequencyQuick(long hz)
        {
            var l = live();
            if (l == null || !l.Running) { Say(L.T("Gerät nicht verbunden – bitte im Reiter Live-Betrieb „Live starten“.")); return false; }
            if (!InRxRange(hz)) return false;
            if (last != null && last.Valid && last.State != '0') return Tune(hz, null, L.T("Abstimmen"));
            pendingHz = hz; pendingAt = DateTime.Now;
            if (sendTimer == null)
            {
                sendTimer = new System.Windows.Forms.Timer { Interval = 60 };
                sendTimer.Tick += (s, e) =>
                {
                    sendTimer.Stop();
                    var lc = live();
                    if (lc != null && lc.Running && pendingHz > 0) lc.Enqueue("FA" + pendingHz.ToString("D9") + ";", LiveController.Quiet + "QSY");
                };
            }
            sendTimer.Stop(); sendTimer.Start();
            var h = FrequencyPreview; if (h != null) h(pendingHz);
            return true;
        }

        /// <summary>Um delta Hz abstimmen, ausgehend von der angezeigten Frequenz.</summary>
        public bool StepFrequency(long deltaHz)
        {
            long f = DisplayFrequencyHz;
            return f > 0 && SetFrequencyQuick(f + deltaHz);
        }

        /// <summary>Nur die Betriebsart wechseln; die Frequenz bleibt exakt (FA wird nach MD0 erneut gesetzt).</summary>
        public bool SetMode(string mode)
        {
            long f = DisplayFrequencyHz;
            if (f <= 0) { Say(L.T("Gerät nicht verbunden – bitte im Reiter Live-Betrieb „Live starten“.")); return false; }
            return Tune(f, mode, L.T("Betriebsart"));
        }

        /// <summary>Empfangsbereiche des FT-991A: 30 kHz–56 MHz, 118–164 MHz, 420–470 MHz.</summary>
        public static bool InRxRange(long hz)
        {
            return (hz >= 30000 && hz <= 56000000) || (hz >= 118000000 && hz <= 164000000) || (hz >= 420000000 && hz <= 470000000);
        }

        /// <summary>
        /// Frequenzeingabe in Hz umrechnen, 0 = ungültig. Ohne Einheit gilt: bis 999 = MHz („7“, „145,5“, „7.074“),
        /// ab 1000 = kHz („7074“, „14230,5“, „14.230,5“), ab 1 000 000 = Hz. „145.600.00“ wie am Gerät angezeigt.
        /// Mit Einheit: „7074 kHz“, „7,074 MHz“, „7074000 Hz“.
        /// </summary>
        public static long ParseFrequency(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            string s = text.Trim().ToLowerInvariant().Replace(" ", "").Replace(" ", "");
            double unit = 0;
            if (s.EndsWith("mhz")) { unit = 1e6; s = s.Substring(0, s.Length - 3); }
            else if (s.EndsWith("khz")) { unit = 1e3; s = s.Substring(0, s.Length - 3); }
            else if (s.EndsWith("hz")) { unit = 1; s = s.Substring(0, s.Length - 2); }
            if (s.Length == 0 || s.Any(c => !char.IsDigit(c) && c != '.' && c != ',')) return 0;
            int dots = s.Count(c => c == '.'), commas = s.Count(c => c == ',');
            if (commas > 1) return 0;
            if (dots >= 2 && commas == 0 && unit == 0)
            {
                // Geräteformat MHz.kHz.10Hz, z. B. 145.600.00
                var p = s.Split('.');
                if (p.Length != 3 || p[1].Length != 3 || p[2].Length > 2 || p[0].Length == 0) return 0;
                return long.Parse(p[0]) * 1000000 + long.Parse(p[1]) * 1000 + long.Parse(p[2].PadRight(2, '0')) * 10;
            }
            if (commas == 1) s = s.Replace(".", "").Replace(',', '.'); // deutsch: Punkt = Tausender, Komma = Dezimal
            else if (dots > 1) return 0;
            double v;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) || v <= 0) return 0;
            if (unit == 0) unit = v < 1000 ? 1e6 : v < 1000000 ? 1e3 : 1;
            return (long)Math.Round(v * unit / 10) * 10; // Gerät stimmt in 10-Hz-Schritten ab
        }

        /// <summary>CAT-Modecode (MD0x) zur Betriebsart; '\0' = nicht ändern.</summary>
        public static char ModeCode(string mode, long hz)
        {
            if (string.IsNullOrEmpty(mode)) return '\0';
            switch (mode.Trim().ToUpperInvariant())
            {
                case "LSB": return '1';
                case "USB": return '2';
                case "SSB": return hz < 10000000 ? '1' : '2';
                case "CW": case "CW-U": return '3';
                case "CW-L": return '7';
                case "FM": return '4';
                case "FM-N": return 'B';
                case "AM": return '5';
                case "AM-N": return 'D';
                case "RTTY": case "RTTY-LSB": return '6';
                case "RTTY-USB": return '9';
                case "DATA": case "DATA-USB": case "DIGI": return 'C';
                case "DATA-LSB": return '8';
                case "DATA-FM": return 'A';
                case "C4FM": return 'E';
                default: return '\0';
            }
        }

        public static string FormatMHz(long hz)
        {
            return (hz / 1000000.0).ToString("0.000###", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        }

        private void Say(string s)
        {
            var h = Info; if (h != null) h(s);
        }
    }
}
