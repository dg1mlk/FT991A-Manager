using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Simulierter Kenwood TS-590S für Selbsttest und Simulation ohne Funkgerät: antwortet auf die Befehle der
    /// PC Control Command Reference (Formate wie dort), meldet „?;“ bei unbekannten oder ungültigen Befehlen.
    /// Gesperrte Befehle (TxGuard.AllowKenwood) kommen hier wie beim echten Port nie an.
    /// </summary>
    public sealed class SimulatedKenwoodRadio : IKenwoodPort
    {
        private readonly Queue<string> output = new Queue<string>();
        private readonly Random rnd = new Random();

        /// <summary>Alle angenommenen Befehle (ohne ';') und davon die Set-Befehle.</summary>
        public readonly List<string> Received = new List<string>();
        public readonly List<string> Written = new List<string>();

        public long FrequencyHz = 14074000;
        public char Mode = '2';
        public bool Data = true;
        public int Function;            // FR: 0 = VFO A, 1 = VFO B, 2 = Speicher
        public int Channel = 1;
        public bool Transmitting;
        public bool Ai;
        public int Fw = 500, Sh = 7, Sl = 3, Is = 800;
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>
        {
            { "AG0", "080" }, { "RG", "255" }, { "SQ0", "000" }, { "PC", "050" }, { "GC", "2" }, { "NB", "0" }, { "NL", "005" },
            { "NR", "0" }, { "RL", "05" }, { "BC", "0" }, { "NT", "00" }, { "BP", "064" }, { "FL", "1" }, { "PA", "0" }, { "RA", "00" },
        };
        /// <summary>Speicherkanäle 0–109: Kanalnummer → [Datensatz P1=0 (43 Zeichen ab P4), Datensatz P1=1].</summary>
        public readonly SortedDictionary<int, string[]> Memories = new SortedDictionary<int, string[]>();
        /// <summary>Menüs 000–087 → Wert (P5).</summary>
        public readonly SortedDictionary<int, string> Menus = new SortedDictionary<int, string>();

        public SimulatedKenwoodRadio()
        {
            for (int i = 0; i <= 87; i++) Menus[i] = i == 87 ? "TS-590S " : i >= 79 && i <= 86 ? (i % 100).ToString("00") : (i % 4).ToString(CultureInfo.InvariantCulture);
            Menus[61] = "1"; Menus[62] = "5"; Menus[69] = "0";
            Memories[0] = new[] { MakeMemory(7074000, '1', true, "FT8 40"), null };
            Memories[5] = new[] { MakeMemory(14074000, '2', true, "FT8 20"), null };
            Memories[12] = new[] { MakeMemory(145500000 / 100, '4', false, ""), null };          // 1,455 MHz (Rundfunk) – beliebiger Wert
            Memories[20] = new[] { MakeMemory(29600000, '4', false, "FM 10m"), MakeMemory(29500000, '4', false, "FM 10m") }; // Split
            Memories[100] = new[] { MakeMemory(14000000, '3', false, "P0 CW"), MakeMemory(14070000, '3', false, "P0 CW") };   // Programmkanal Anfang/Ende
        }

        /// <summary>Datensatz ab P4 (43 Zeichen): Frequenz(11) Mode Data Tonmodus Ton(2) CTCSS(2) 000 0 0 000000000 FM-N(2) Sperre Name(8).</summary>
        public static string MakeMemory(long hz, char md, bool data, string name)
        {
            return hz.ToString("D11") + md + (data ? "1" : "0") + "0" + "08" + "08" + "000" + "0" + "0" + "000000000" + "00" + "0" + (name ?? "").PadRight(8).Substring(0, 8);
        }

        public static string EmptyMemory { get { return new string('0', 35) + new string(' ', 8); } }

        public bool IsSimulation { get { return true; } }

        /// <summary>Ausgeschaltet (PS0): keine Antworten bis Weckzeichen und PS1.</summary>
        public bool PoweredOff;
        private bool woken;

        public bool Write(string command)
        {
            if (!TxGuard.AllowKenwood(command)) return false;
            if (PoweredOff)
            {
                // ausgeschaltet: das erste Zeichen weckt, erst danach schaltet PS1 ein
                if (!woken) { woken = true; return true; }
                if (command == "PS1;") { PoweredOff = false; woken = false; }
                return true;
            }
            foreach (var p in command.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Received.Add(p);
                string a = Handle(p);
                if (a == null) continue;
                foreach (var one in a.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) output.Enqueue(one + ";"); // RM; liefert drei Antworten
            }
            return true;
        }

        public string Read(int timeoutMs) { return output.Count > 0 ? output.Dequeue() : null; }
        public void DiscardInput() { output.Clear(); }
        public void Dispose() { }

        private static int Num(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        private string Set(string c, Action apply)
        {
            Written.Add(c);
            apply();
            return null;
        }

        private string Handle(string c)
        {
            if (c.Length < 2) return "?;";
            string cmd = c.Substring(0, 2), arg = c.Substring(2);
            switch (cmd)
            {
                case "ID": return arg.Length == 0 ? "ID" + KenwoodProfile.Ts590sId + ";" : "?;";
                case "FV": return "FV1.04;";
                case "AI": if (arg.Length == 0) return "AI" + (Ai ? "2" : "0") + ";"; if (arg == "0" || arg == "2") return Set(c, () => Ai = arg == "2"); return "?;";
                case "PS": if (arg.Length == 0) return "PS1;"; if (arg == "0") return Set(c, () => { PoweredOff = true; woken = false; }); return arg == "1" ? null : "?;";
                case "FA":
                    if (arg.Length == 0) return "FA" + FrequencyHz.ToString("D11") + ";";
                    if (arg.Length == 11 && Num(arg) >= 0) return Set(c, () => { FrequencyHz = Num(arg); if (Function == 2) Function = 0; });
                    return "?;";
                case "FB": return arg.Length == 0 ? "FB" + FrequencyHz.ToString("D11") + ";" : "?;";
                case "FR": if (arg.Length == 0) return "FR" + Function + ";"; if (arg == "0" || arg == "1" || arg == "2") return Set(c, () => { Function = arg[0] - '0'; if (Function == 2) LoadChannel(); }); return "?;";
                case "FT": return arg.Length == 0 ? "FT" + Math.Min(Function, 1) + ";" : "?;";
                case "MD": if (arg.Length == 0) return "MD" + Mode + ";"; if (arg.Length == 1 && "1234579".IndexOf(arg[0]) >= 0 || arg == "6") return Set(c, () => { Mode = arg[0]; if (!KenwoodMode.HasDataMode(Mode)) Data = false; }); return "?;";
                case "DA":
                    if (!KenwoodMode.HasDataMode(Mode)) return "?;"; // nur LSB/USB/FM
                    if (arg.Length == 0) return "DA" + (Data ? "1" : "0") + ";";
                    if (arg == "0" || arg == "1") return Set(c, () => Data = arg == "1");
                    return "?;";
                case "IF":
                    if (arg.Length != 0) return "?;";
                    return "IF" + FrequencyHz.ToString("D11") + "     " + "+0000" + "0" + "0" + (Function == 2 ? Channel.ToString("000") : "000").Substring(0, 3)
                           + (Transmitting ? "1" : "0") + Mode + Function + "0" + "0" + "0" + "00" + "0;";
                case "SM": return arg == "0" ? "SM0" + (Transmitting ? 18 : rnd.Next(0, 31)).ToString("0000") + ";" : "?;";
                case "RM":
                    if (arg.Length == 0) return "RM1" + (Transmitting ? 4 : 0).ToString("0000") + ";RM2" + "0000;RM3" + (Transmitting ? 9 : 0).ToString("0000") + ";";
                    return arg == "1" || arg == "2" || arg == "3" ? Set(c, () => { }) : "?;";
                case "TX": return Set(c, () => Transmitting = true);
                case "RX": return Set(c, () => Transmitting = false);
                case "SH": return Filter(c, arg, ref Sh, 13);
                case "SL": return Filter(c, arg, ref Sl, 12);
                case "FW":
                    if (Mode != '3' && Mode != '7' && Mode != '6' && Mode != '9') return "?;";
                    if (arg.Length == 0) return "FW" + Fw.ToString("0000") + ";";
                    if (arg.Length == 4 && Num(arg) >= 0) { int v = Num(arg); return Set(c, () => Fw = v); }
                    return "?;";
                case "IS":
                    if (Mode != '3' && Mode != '7') return "?;";
                    if (arg.Length == 0) return "IS " + Is.ToString("0000") + ";";
                    if (arg.Length == 5 && arg[0] == ' ' && Num(arg.Substring(1)) >= 0) { int v = Math.Max(300, Math.Min(1000, Num(arg.Substring(1)) / 50 * 50)); return Set(c, () => Is = v); }
                    return "?;";
                case "PA": if (arg.Length == 0) return "PA" + Values["PA"] + "0;"; break;
                case "RA": if (arg.Length == 0) return "RA" + Values["RA"] + "00;"; if (arg == "00" || arg == "01") return Set(c, () => Values["RA"] = arg); return "?;";
                case "MC":
                    if (arg.Length == 0) return "MC" + (Channel < 100 ? " " + Channel.ToString("00") : Channel.ToString("000")) + ";";
                    if (arg.Length == 3 && Num(arg.Replace(' ', '0')) >= 0 && Num(arg.Replace(' ', '0')) <= 109) return Set(c, () => { Channel = Num(arg.Replace(' ', '0')); if (Function == 2) LoadChannel(); });
                    return "?;";
                case "MR":
                    if (arg.Length == 4 && (arg[0] == '0' || arg[0] == '1'))
                    {
                        int ch = Num(arg.Substring(1).Replace(' ', '0'));
                        if (ch < 0 || ch > 109) return "?;";
                        return "MR" + arg[0] + (ch < 100 ? " " + ch.ToString("00") : ch.ToString("000")) + MemoryRecord(ch, arg[0] == '1') + ";";
                    }
                    return "?;";
                case "MW":
                    if (arg.Length == 47 && (arg[0] == '0' || arg[0] == '1'))
                    {
                        int ch = Num(arg.Substring(1, 3).Replace(' ', '0'));
                        if (ch < 0 || ch > 109) return "?;";
                        string body = arg.Substring(4);
                        return Set(c, () =>
                        {
                            string[] m;
                            if (!Memories.TryGetValue(ch, out m)) Memories[ch] = m = new string[2];
                            if (arg[0] == '0') { m[0] = body; m[1] = null; } // P1 = 0: Simplex, Split wird aufgehoben
                            else { if (m[0] == null) m[0] = body; m[1] = body; }
                        });
                    }
                    return "?;";
                case "EX":
                    if (arg.Length < 7 || arg.Substring(3, 4) != "0000") return "?;";
                    {
                        int n = Num(arg.Substring(0, 3));
                        if (n < 0 || !Menus.ContainsKey(n)) return "?;";
                        if (arg.Length == 7) return "EX" + arg + Menus[n] + ";";
                        string v = arg.Substring(7);
                        return Set(c, () => Menus[n] = v);
                    }
                case "KY": return arg.Length == 0 ? "KY0;" : Set(c, () => Transmitting = true);
                case "PB": return arg.Length == 0 ? "PB0000;" : Set(c, () => Transmitting = arg != "0");
                case "VX": return arg.Length == 0 ? "VX0;" : Set(c, () => { });
                case "AC": return arg.Length == 0 ? "AC110;" : Set(c, () => Transmitting = arg.Length == 3 && arg[2] == '1');
            }
            string key = Values.Keys.FirstOrDefault(k => c.StartsWith(k, StringComparison.Ordinal));
            if (key == null) return "?;";
            string rest = c.Substring(key.Length);
            if (rest.Length == 0) return key + Values[key] + (key == "PA" ? "0" : "") + ";";
            if (key == "GC" && rest == "3") return Set(c, () => Values["GC"] = "1");
            if (rest.Length != Values[key].Length) return "?;";
            return Set(c, () => Values[key] = rest);
        }

        private string Filter(string c, string arg, ref int value, int max)
        {
            if (Mode == '3' || Mode == '7' || Mode == '6' || Mode == '9') return "?;"; // CW/FSK: FW statt SH/SL
            if (arg.Length == 0) return c + value.ToString("00") + ";";
            int v = Num(arg);
            if (arg.Length != 2 || v < 0) return "?;";
            if (Mode == '5') max = 3;
            value = Math.Min(max, v);
            Written.Add(c);
            return null;
        }

        private string MemoryRecord(int ch, bool second)
        {
            string[] m;
            if (!Memories.TryGetValue(ch, out m) || m[0] == null) return EmptyMemory;
            return second ? (m[1] ?? m[0]) : m[0];
        }

        private void LoadChannel()
        {
            string[] m;
            if (!Memories.TryGetValue(Channel, out m) || m[0] == null) return;
            long hz;
            if (long.TryParse(m[0].Substring(0, 11), out hz)) FrequencyHz = hz;
            Mode = m[0][11]; Data = m[0][12] == '1';
        }
    }
}
