using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Vorgeschlagene Frequenz für eine digitale Betriebsart (Reiter Digital).</summary>
    public sealed class DigitalPreset
    {
        /// <summary>"AUTO", "CW", "RTTY", "FAX", "SSTV", "WSPR", "FT8", "FT4", "PSK31".</summary>
        public string Mode = "";
        public string Band = "";
        /// <summary>Dial-Frequenz, wie sie am Gerät eingestellt wird.</summary>
        public long DialHz;
        /// <summary>Betriebsart für RigControl.Tune ("CW", "LSB", "USB", "DATA-USB").</summary>
        public string RigMode = "";
        /// <summary>Hinweis (deutsch, Anzeige über L.T bzw. L.F mit NoteArg).</summary>
        public string Note = "";
        public string NoteArg;
        public string NoteText { get { return NoteArg == null ? L.T(Note) : L.F(Note, NoteArg); } }
        /// <summary>false = das Programm hat dafür keinen Decoder (nur Abstimmen).</summary>
        public bool Decodable;
        /// <summary>RTTY: Baudrate × 100 (4545 oder 5000), sonst 0.</summary>
        public int RttyBaudX100;
        /// <summary>RTTY: Shift in Hz (170 oder 450), sonst 0.</summary>
        public int RttyShiftHz;
        /// <summary>Wo das Signal im NF-Spektrum liegt (Hz).</summary>
        public int AudioCenterHz;

        public string Key { get { return Mode + "|" + DialHz; } }
    }

    /// <summary>Frequenzliste je Betriebsart (Quellen: WSJT-X-Standardfrequenzen, IARU-Region-1-Bandplan, DWD-Sendeplan).</summary>
    public static class DigitalPresets
    {
        /// <summary>Betriebsarten in der Reihenfolge der Leiste; Anzeige über L.T.</summary>
        public static readonly string[][] Modes =
        {
            new[] { "AUTO", "Automatik" }, new[] { "CW", "CW" }, new[] { "RTTY", "RTTY" }, new[] { "FAX", "Wetterfax" },
            new[] { "SSTV", "SSTV" }, new[] { "WSPR", "WSPR" }, new[] { "FT8", "FT8" }, new[] { "FT4", "FT4" }, new[] { "PSK31", "PSK31" }
        };

        public static bool IsDecodable(string mode) { return true; }

        /// <summary>Kurzer Hinweis zur Betriebsart (deutsch, Anzeige über L.T).</summary>
        public static string Info(string mode)
        {
            switch (mode)
            {
                case "AUTO": return "Der Decoder erkennt CW, RTTY, Wetterfax, SSTV und WSPR selbst. Die Liste zeigt eine Auswahl aus allen Betriebsarten.";
                case "CW": return "CW-Decoder mit automatischer Tonhöhe und Tempo. Vorschläge: QRP-Frequenzen bzw. Mitte der CW-Bereiche.";
                case "RTTY": return "Amateurfunk 45,45 Baud / 170 Hz, DWD-Wetter 50 Baud / 450 Hz – Baudrate und Shift werden mit eingestellt.";
                case "FAX": return "Deutscher Wetterdienst (Pinneberg). Die Dial-Frequenz liegt 1,9 kHz unter dem Träger, das Bild bei 1,5–2,3 kHz.";
                case "SSTV": return "Anruffrequenzen; unter 10 MHz LSB, darüber USB.";
                case "WSPR": return "Dial-Frequenzen in USB, Signale bei 1,4–1,6 kHz. Die PC-Uhr muss genau gehen.";
                case "FT8": return "FT8-Decoder im 15-Sekunden-Takt. Die PC-Uhr muss auf etwa eine Sekunde genau gehen; die Spalte DT zeigt die Abweichung.";
                case "FT4": return "FT4-Decoder im 7,5-Sekunden-Takt (Contest-Betriebsart). Die PC-Uhr muss auf etwa eine halbe Sekunde genau gehen; die Spalte DT zeigt die Abweichung.";
                case "PSK31": return "PSK31-Decoder mit Frequenznachführung. Signal im Spektrum anklicken; Signale meist bei 1 kHz ± 1 kHz.";
                default: return "";
            }
        }

        public static readonly List<DigitalPreset> All = Build();

        /// <summary>Vorschläge zur Betriebsart; bei "AUTO" eine Auswahl aus allen dekodierbaren Betriebsarten.</summary>
        public static List<DigitalPreset> For(string mode)
        {
            if (mode == "AUTO")
                return All.Where(p => p.Decodable && (p.DialHz == 7030000 || p.DialHz == 3590000 || p.DialHz == 7648000 || p.DialHz == 7878100
                                                    || p.DialHz == 14230000 || p.DialHz == 7038600 || p.DialHz == 14095600)).ToList();
            return All.Where(p => p.Mode == mode).ToList();
        }

        /// <summary>Amateurfunkband zur Frequenz (für den Bandfilter); Rundfunk-/Wetterfrequenzen ergeben "".</summary>
        public static string HamBand(long hz)
        {
            double k = hz / 1000.0;
            if (k >= 1810 && k <= 2000) return "160 m";
            if (k >= 3500 && k <= 3800) return "80 m";
            if (k >= 5351 && k <= 5367) return "60 m";
            if (k >= 7000 && k <= 7200) return "40 m";
            if (k >= 10100 && k <= 10150) return "30 m";
            if (k >= 14000 && k <= 14350) return "20 m";
            if (k >= 18068 && k <= 18168) return "17 m";
            if (k >= 21000 && k <= 21450) return "15 m";
            if (k >= 24890 && k <= 24990) return "12 m";
            if (k >= 28000 && k <= 29700) return "10 m";
            if (k >= 50000 && k <= 52000) return "6 m";
            return "";
        }

        private static List<DigitalPreset> Build()
        {
            var l = new List<DigitalPreset>();
            Action<string, double, string, string, int> add = (mode, khz, rig, note, center) =>
            {
                long hz = (long)Math.Round(khz * 1000);
                string band = HamBand(hz);
                l.Add(new DigitalPreset
                {
                    Mode = mode, DialHz = hz, RigMode = rig, Note = note, AudioCenterHz = center,
                    Band = band.Length > 0 ? band : "DWD", Decodable = IsDecodable(mode)
                });
            };
            foreach (var k in new[] { 3560, 7030, 10116, 14060, 18086, 21060, 28060 }) add("CW", k, "CW", "QRP / CW-Bereich", 700);
            foreach (var k in new[] { 3590, 7045, 14085, 21085 }) { add("RTTY", k, "LSB", "Amateurfunk 45,45 Bd, 170 Hz", 2000); Rtty(l, 4545, 170); }
            // DWD-RTTY: angegebene Frequenz = Mitte; in LSB 2,0 kHz darüber einstellen, dann liegt das Signal bei 2000 Hz
            foreach (var k in new[] { 4583.0, 7646.0, 10100.8, 11039.0, 14467.3 })
            {
                add("RTTY", k + 2.0, "LSB", "DWD-Wetter {0} kHz, 50 Bd, 450 Hz", 2000); Rtty(l, 5000, 450);
                l[l.Count - 1].NoteArg = Khz(k);
                l[l.Count - 1].Band = "DWD";
            }
            foreach (var k in new[] { 3855.0, 7880.0, 13882.5 }) { add("FAX", k - 1.9, "USB", "DWD-Wetterfax, Träger {0} kHz", 1900); l[l.Count - 1].Band = "DWD"; l[l.Count - 1].NoteArg = Khz(k); }
            add("SSTV", 3735, "LSB", "SSTV", 1900); add("SSTV", 7165, "LSB", "SSTV", 1900);
            add("SSTV", 14230, "USB", "SSTV-Hauptfrequenz", 1900); add("SSTV", 21340, "USB", "SSTV", 1900); add("SSTV", 28680, "USB", "SSTV", 1900);
            foreach (var k in new[] { 1836.6, 3568.6, 5364.7, 7038.6, 10138.7, 14095.6, 18104.6, 21094.6, 24924.6, 28124.6 }) add("WSPR", k, "USB", "WSPR", 1500);
            foreach (var k in new[] { 1840, 3573, 5357, 7074, 10136, 14074, 18100, 21074, 24915, 28074, 50313 }) add("FT8", k, "DATA-USB", "FT8 (WSJT-X)", 1500);
            foreach (var k in new[] { 3575, 7047.5, 10140, 14080, 18104, 21140, 24919, 28180 }) add("FT4", k, "DATA-USB", "FT4 (WSJT-X)", 1500);
            foreach (var k in new[] { 3580, 7040, 10142, 14070, 18100, 21070, 28120 }) add("PSK31", k, "DATA-USB", "PSK31 (z. B. fldigi)", 1000);
            return l;
        }

        private static void Rtty(List<DigitalPreset> l, int baudX100, int shift)
        {
            l[l.Count - 1].RttyBaudX100 = baudX100;
            l[l.Count - 1].RttyShiftHz = shift;
        }

        private static string Khz(double k) { return k.ToString(k % 1 == 0 ? "#,##0" : "#,##0.0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")); }
    }
}
