using System;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Textschnittstelle zum Kenwood-Gerät (Befehle mit ';' am Ende). Jeder Befehl läuft vor dem Senden durch
    /// TxGuard.AllowKenwood – gesperrte Befehle gehen nicht hinaus (Write liefert dann false).
    /// </summary>
    public interface IKenwoodPort : IDisposable
    {
        bool Write(string command);
        /// <summary>Eine Antwort bis einschließlich ';' oder null bei Zeitüberschreitung.</summary>
        string Read(int timeoutMs);
        void DiscardInput();
        bool IsSimulation { get; }
    }

    /// <summary>
    /// Serieller Port für den TS-590S (USB: virtueller COM-Port, Menü 062, ab Werk 115200 Bd; COM: Menü 061, ab Werk 9600 Bd).
    /// RTS an (Datenfluss laut PC Control Command Reference über RTS/CTS), DTR aus. Der TS-590S kennt laut
    /// Befehlsreferenz (2010) keine Sendetastung über RTS/DTR am USB-Port. // ungeprüft am Gerät
    /// </summary>
    public sealed class SerialKenwoodPort : IKenwoodPort
    {
        private readonly SerialPort port;

        public SerialKenwoodPort(string portName, int baud, StopBits stopBits)
        {
            // 4800 Bd: laut Befehlsreferenz mit 2 Stoppbits
            port = new SerialPort(portName, baud, Parity.None, 8, baud == 4800 ? StopBits.Two : stopBits);
            port.Handshake = Handshake.None;
            port.RtsEnable = true;
            port.DtrEnable = false;
            port.Encoding = Encoding.ASCII;
            port.ReadTimeout = 500;
            port.WriteTimeout = 1500;
            port.Open();
            Thread.Sleep(100);
            port.DiscardInBuffer();
        }

        public bool IsSimulation { get { return false; } }

        public bool Write(string command)
        {
            if (!TxGuard.AllowKenwood(command)) return false; // zentrale Sendesperre
            port.Write(command);
            return true;
        }

        public string Read(int timeoutMs)
        {
            port.ReadTimeout = Math.Max(1, timeoutMs);
            try { return port.ReadTo(";") + ";"; }
            catch (TimeoutException) { return null; }
        }

        public void DiscardInput() { port.DiscardInBuffer(); }

        public void Dispose()
        {
            try { if (port.IsOpen) port.Close(); } catch { }
            port.Dispose();
        }
    }

    /// <summary>
    /// Betriebsarten: interner Code (FT-991A-Zwischensprache) ↔ Kenwood MD + DA (Datenmodus).
    /// Kenwood MD: 1 LSB, 2 USB, 3 CW, 4 FM, 5 AM, 6 FSK, 7 CW-R, 9 FSK-R; DA 0/1 nur in LSB/USB/FM.
    /// </summary>
    public static class KenwoodMode
    {
        /// <summary>Intern → Kenwood; false = gibt es beim TS-590S nicht (C4FM).</summary>
        public static bool ToKenwood(char code, out char md, out bool data)
        {
            data = false; md = '\0';
            switch (code)
            {
                case '1': md = '1'; return true;
                case '2': md = '2'; return true;
                case '3': md = '3'; return true;
                case '4': case 'B': md = '4'; return true;   // FM-N: Kenwood schaltet FM schmal über FW0001, nicht über die Betriebsart
                case '5': case 'D': md = '5'; return true;
                case '6': md = '6'; return true;               // RTTY-LSB = FSK
                case '7': md = '7'; return true;
                case '9': md = '9'; return true;               // RTTY-USB = FSK-R
                case '8': md = '1'; data = true; return true;  // DATA-LSB
                case 'C': md = '2'; data = true; return true;  // DATA-USB
                case 'A': md = '4'; data = true; return true;  // DATA-FM
                default: return false;
            }
        }

        /// <summary>Kenwood → intern; '\0' = unbekannt.</summary>
        public static char FromKenwood(char md, bool data)
        {
            switch (md)
            {
                case '1': return data ? '8' : '1';
                case '2': return data ? 'C' : '2';
                case '4': return data ? 'A' : '4';
                case '3': case '5': case '6': case '7': case '9': return md;
                default: return '\0';
            }
        }

        /// <summary>Datenmodus (DA) gibt es nur in LSB, USB und FM.</summary>
        public static bool HasDataMode(char md) { return md == '1' || md == '2' || md == '4'; }
    }

    /// <summary>
    /// Messwerte des TS-590S (0–30 Punkte) in die Skala des Programms (FT-991A-Rohwerte 0–255, S9 = 130) umrechnen.
    /// S-Meter wie in Hamlib (ts590.c): 15 Punkte = S9, je Punkt 4 dB. SWR: 0 = 1,0, 6 = 1,5, 12 = 2,0, 18 = 3,0, 30 = 10.
    /// Po: SM beim Senden, linear 30 Punkte = Höchstleistung. ALC: 30 Punkte = Vollausschlag.
    /// // ungeprüft am Gerät (Hamlib nennt die Tabellen selbst Näherungswerte)
    /// </summary>
    public static class KenwoodMeter
    {
        public static int SRaw(int dots) { return MeterCal.RawFromSDb((Clamp(dots) - 15) * 4.0); }

        public static int PoRaw(int dots, double maxW) { return MeterCal.RawFromWatts(Clamp(dots) * maxW / 30.0); }

        private static readonly double[,] SwrTab = { { 0, 1.0 }, { 6, 1.5 }, { 12, 2.0 }, { 18, 3.0 }, { 30, 10.0 } };

        public static double Swr(int dots)
        {
            int d = Clamp(dots);
            for (int i = 1; i < SwrTab.GetLength(0); i++)
                if (d <= SwrTab[i, 0])
                    return SwrTab[i - 1, 1] + (SwrTab[i, 1] - SwrTab[i - 1, 1]) * (d - SwrTab[i - 1, 0]) / (SwrTab[i, 0] - SwrTab[i - 1, 0]);
            return 10.0;
        }

        public static int SwrRaw(int dots) { return MeterCal.RawFromSwr(Swr(dots)); }

        public static int AlcRaw(int dots) { return (int)Math.Round(Clamp(dots) * 255.0 / 30.0); }

        private static int Clamp(int d) { return Math.Max(0, Math.Min(30, d)); }

        /// <summary>„0012“ → 12; -1 bei Fehler.</summary>
        public static int ParseDots(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : -1;
        }
    }
}
