using System;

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
            if (hz < 30000 || hz > 470000000)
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
