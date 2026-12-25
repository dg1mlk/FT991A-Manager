using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Übertragungsweg für CAT-Befehle (echte serielle Schnittstelle oder Simulation).</summary>
    /// <summary>Übertragungsweg mit eigenem Ablauf zum Ein- und Ausschalten (Icom CI-V 18, Kenwood PS); sonst gilt der des FT-991A.</summary>
    public interface ICatPower
    {
        void PowerOn();
        void PowerOff();
    }

    public interface ICatTransport : IDisposable
    {
        void Send(string command);
        /// <summary>Liest eine Antwort bis einschließlich ';'. Liefert null bei Zeitüberschreitung.</summary>
        string ReadAnswer(int timeoutMs);
        void DiscardInput();
        bool IsSimulation { get; }
    }

    public sealed class SerialCatTransport : ICatTransport
    {
        private readonly SerialPort port;

        public SerialCatTransport(string portName, int baud, StopBits stopBits)
        {
            port = new SerialPort(portName, baud, Parity.None, 8, stopBits);
            port.Handshake = Handshake.None;
            // Menü 033 "CAT RTS" steht ab Werk auf ON: das Gerät antwortet nur bei gesetztem RTS.
            port.RtsEnable = true;
            port.DtrEnable = true;
            port.Encoding = Encoding.ASCII;
            port.ReadTimeout = 1500;
            port.WriteTimeout = 1500;
            port.Open();
            Thread.Sleep(100);
            port.DiscardInBuffer();
        }

        public bool IsSimulation { get { return false; } }

        public void Send(string command)
        {
            command = TxGuard.Filter(command); // zentrale Sendesperre
            if (command.Length == 0) return;
            port.Write(command);
        }

        public string ReadAnswer(int timeoutMs)
        {
            port.ReadTimeout = timeoutMs;
            try
            {
                return port.ReadTo(";") + ";";
            }
            catch (TimeoutException)
            {
                return null;
            }
        }

        public void DiscardInput()
        {
            port.DiscardInBuffer();
        }

        public void Dispose()
        {
            try { if (port.IsOpen) port.Close(); } catch { }
            port.Dispose();
        }
    }

    /// <summary>Einfaches simuliertes FT-991A zum Ausprobieren ohne Funkgerät und für Selbsttests.</summary>
    public sealed class SimulatedRadio : ICatTransport
    {
        public readonly SortedDictionary<string, string> Menus = new SortedDictionary<string, string>();
        public readonly SortedDictionary<string, string> Memories = new SortedDictionary<string, string>();
        public readonly List<string> WrittenCommands = new List<string>();

        /// <summary>Ablage der Anzeige im CW-Betrieb (CW-U +700 Hz, CW-L −700 Hz), sonst 0.</summary>
        private static long CwShift(char mode) { return mode == '3' ? 700 : mode == '7' ? -700 : 0; }
        private readonly Queue<string> answers = new Queue<string>();
        /// <summary>Simuliertes Gerät ausgeschaltet (nach PS0;).</summary>
        public bool PoweredOff;
        private bool woken;
        private string ai = "1";
        private string simChannel = "001";
        private readonly Dictionary<string, string> liveValues = new Dictionary<string, string>();
        private readonly Random rnd = new Random();
        /// <summary>Simulierter VFO-A (nach MA/FA aktiv, nach MC wieder Speicherbetrieb).</summary>
        public bool SimVfo;
        public long SimFrequencyHz = 14074000;
        public char SimMode = 'C';

        public SimulatedRadio()
        {
            for (int i = 1; i <= 154; i++)
            {
                int len = 1 + (i % 4);
                int mod = (int)Math.Pow(10, len);
                Menus[i.ToString("D3")] = ((i * 7) % mod).ToString().PadLeft(len, '0');
            }
            AddMem(1, "145500000", "4", "0", "S20 FM");
            AddMem(2, "439100000", "4", "2", "DB0XYZ");
            AddMem(3, "014074000", "C", "0", "FT8 20m");
            AddMem(4, "007100000", "1", "0", "");
            AddMem(5, "028500000", "2", "0", "10m SSB");
            AddMem(100, "014000000", "3", "0", "P1L");
            AddMem(101, "014350000", "3", "0", "P1U");
        }

        private void AddMem(int ch, string freq, string mode, string shift, string tag)
        {
            string c = ch.ToString("D3");
            Memories[c] = "MT" + c + freq + "+0000" + "0" + "0" + mode + "1" + "0" + "00" + shift + "0" + tag.PadRight(12) + ";";
        }

        public bool IsSimulation { get { return true; } }

        public void Send(string command)
        {
            command = TxGuard.Filter(command); // zentrale Sendesperre wie an der echten Schnittstelle
            if (command.Length == 0) return;
            string c = command.TrimEnd(';');
            // Ein/Aus wie das echte Gerät: ausgeschaltet keine Antworten; das erste Zeichen weckt, das folgende PS1 schaltet ein
            if (PoweredOff)
            {
                if (!woken) { woken = true; return; }
                if (c == "PS1") { PoweredOff = false; woken = false; WrittenCommands.Add(command); }
                return;
            }
            if (c == "PS") { answers.Enqueue("PS1;"); return; }
            if (c == "PS0") { PoweredOff = true; woken = false; WrittenCommands.Add(command); return; }
            if (c == "PS1") return;
            if (c == "ID") { answers.Enqueue("ID0670;"); return; }
            if (c == "AI") { answers.Enqueue("AI" + ai + ";"); return; }
            if (c == "AI0" || c == "AI1") { ai = c.Substring(2); return; }
            if (c == "IF")
            {
                if (SimVfo)
                {
                    answers.Enqueue("IF" + simChannel + SimFrequencyHz.ToString("D9") + "+000000" + SimMode + "00000;");
                    return;
                }
                string v;
                string mem = Memories.TryGetValue(simChannel, out v) ? v : null;
                answers.Enqueue(mem != null ? "IF" + simChannel + mem.Substring(5, 9) + "+000000" + mem[21] + "10000;" : "IF010145600000+000000410000;");
                return;
            }
            if (c.StartsWith("MC") && c.Length == 5) { simChannel = c.Substring(2); SimVfo = false; return; }
            // VFO-Betrieb: MA = Speicher -> VFO-A, FA = Frequenz VFO-A, MD0 = Betriebsart
            if (c == "MA")
            {
                string v;
                if (Memories.TryGetValue(simChannel, out v)) { SimFrequencyHz = long.Parse(v.Substring(5, 9)); SimMode = v[21]; }
                SimVfo = true; WrittenCommands.Add(command); return;
            }
            if (c == "FA") { answers.Enqueue("FA" + SimFrequencyHz.ToString("D9") + ";"); return; }
            if (c.StartsWith("FA") && c.Length == 11)
            {
                long hz;
                if (!long.TryParse(c.Substring(2), out hz) || hz < 30000 || hz > 470000000) { answers.Enqueue("?;"); return; }
                SimFrequencyHz = hz; SimVfo = true; WrittenCommands.Add(command); return;
            }
            if (c == "MD0") { answers.Enqueue("MD0" + SimMode + ";"); return; }
            if (c.StartsWith("MD0") && c.Length == 4)
            {
                // wie das echte Gerät: Wechsel von/zu CW verschiebt die VFO-Frequenz um die CW-Ablage (700 Hz)
                char nm = c[3];
                SimFrequencyHz += CwShift(nm) - CwShift(SimMode);
                SimMode = nm; WrittenCommands.Add(command); return;
            }
            if (c == "SM0") { answers.Enqueue("SM0" + rnd.Next(20, 140).ToString("000") + ";"); return; }
            if (c == "RM4" || c == "RM5" || c == "RM6") { answers.Enqueue(c + "000;"); return; } // Simulation sendet nie
            foreach (var f in LiveFuncs.Ft991a) // die Simulation ist immer ein FT-991A
            {
                if (f.Kind == LiveKind.Fixed) continue;
                if (c == f.ReadCmd)
                {
                    string v;
                    if (!liveValues.TryGetValue(f.Key, out v)) v = f.SimDefault;
                    answers.Enqueue(f.Prefix + v + ";");
                    return;
                }
                if (c.StartsWith(f.Prefix) && c.Length > f.Prefix.Length && !c.StartsWith("EX") && !c.StartsWith("MT"))
                {
                    liveValues[f.Key] = c.Substring(f.Prefix.Length);
                    WrittenCommands.Add(command);
                    return;
                }
            }
            if (c.StartsWith("EX") && c.Length >= 5)
            {
                string key = c.Substring(2, 3);
                string val = c.Substring(5);
                if (!Menus.ContainsKey(key)) { answers.Enqueue("?;"); return; }
                if (val.Length == 0) { answers.Enqueue("EX" + key + Menus[key] + ";"); return; }
                if (val.Length != Menus[key].Length) { answers.Enqueue("?;"); return; }
                Menus[key] = val;
                WrittenCommands.Add(command);
                return;
            }
            if (c.StartsWith("MT") && c.Length >= 5)
            {
                string key = c.Substring(2, 3);
                int n;
                if (!int.TryParse(key, out n) || n < 1 || n > 117) { answers.Enqueue("?;"); return; }
                if (c.Length == 5)
                {
                    // wie das echte Gerät: in der Antwort steht die aktuell eingestellte Kanalnummer (hier 010)
                    string v;
                    answers.Enqueue(Memories.TryGetValue(key, out v) ? "MT010" + v.Substring(5) : "?;");
                    return;
                }
                if (c.Length != 5 + MemoryFields.FixedLength + 12) { answers.Enqueue("?;"); return; }
                if (c[22] != '0') { answers.Enqueue("?;"); return; } // P7 muss beim Setzen 0 sein
                Memories[key] = command.Substring(0, 22) + "1" + command.Substring(23); // gelesen: 1 = Speicher
                WrittenCommands.Add(command);
                return;
            }
            answers.Enqueue("?;");
        }

        public string ReadAnswer(int timeoutMs)
        {
            return answers.Count > 0 ? answers.Dequeue() : null;
        }

        public void DiscardInput()
        {
            answers.Clear();
        }

        public void Dispose() { }
    }
}
