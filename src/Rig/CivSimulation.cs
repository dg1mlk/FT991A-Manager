using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Einfaches simuliertes Icom-Gerät (IC-7300/IC-705/IC-7110) auf CI-V-Ebene – zum Ausprobieren ohne Funkgerät und für Selbsttests.
    /// Arbeitet Byte für Byte wie am USB-Port: Rahmen rein, Echo (wenn eingeschaltet) und Antwortrahmen raus.
    /// </summary>
    public sealed class SimulatedCivRadio : ICivPort
    {
        public readonly byte Address;
        /// <summary>Echo des gesendeten Rahmens zurückgeben (wie „CI-V USB Echo Back“ ON bzw. am CI-V-Bus).</summary>
        public bool Echo = true;
        /// <summary>Alle Rahmen, die beim Gerät angekommen sind (nach TxGuard).</summary>
        public readonly List<byte[]> Received = new List<byte[]>();
        /// <summary>Gesendete Set-Befehle (Payload als Hex) – für den Selbsttest.</summary>
        public readonly List<string> Written = new List<string>();

        public long FrequencyHz = 14074000;
        public byte Mode = CivMode.Usb, Filter = 1;
        public bool Data = true;
        public int Width = 34;
        public bool Transmitting;
        public bool MemoryMode;

        private readonly Dictionary<string, byte[]> values = new Dictionary<string, byte[]>();
        /// <summary>Speicherkanäle (1A 00): Adresse hex → Datensatz nach der Adresse. Fehlt ein Eintrag, ist der Kanal leer (FF).</summary>
        public readonly Dictionary<string, byte[]> Memories = new Dictionary<string, byte[]>();
        /// <summary>Set-Menü (1A 05): Nummer → Wert.</summary>
        public readonly SortedDictionary<int, byte[]> Menus = new SortedDictionary<int, byte[]>();
        /// <summary>Länge der Kanaladresse: 2 (IC-7300) oder 4 Byte (IC-705/IC-7110: Gruppe + Kanal).</summary>
        public readonly int MemoryAddressBytes;
        /// <summary>Eigenheiten des IC-7110: ein Datenblock je Speichersatz, Abschwächer 20 dB bis 70 MHz, 10 dB auf VHF/UHF.</summary>
        public readonly bool Ic7110;

        /// <summary>Simulierter Speichersatz: Split/Select, Frequenz, Mode, Filter, Daten, Ton …, Name (wie IC-7300/IC-705 aufgebaut).</summary>
        public byte[] MakeMemory(long hz, byte mode, string name)
        {
            int nameLen = MemoryAddressBytes == 4 ? 16 : 10, block = MemoryAddressBytes == 4 ? 47 : 15;
            var one = new byte[block];
            Bcd.FrequencyToBcd(hz).CopyTo(one, 0);
            one[5] = mode; one[6] = 0x01;
            var d = new List<byte> { 0x00 };
            d.AddRange(one);
            if (!Ic7110) d.AddRange(one); // IC-7110: 64 Byte nach der Adresse (Byte 5–68 im Reference Guide)
            d.AddRange(Encoding.ASCII.GetBytes((name ?? "").PadRight(nameLen).Substring(0, nameLen)));
            return d.ToArray();
        }
        private readonly Queue<byte> output = new Queue<byte>();
        private readonly Random rnd = new Random();

        public SimulatedCivRadio(byte address, int memoryAddressBytes = 2, bool ic7110 = false)
        {
            Address = address;
            Ic7110 = ic7110;
            MemoryAddressBytes = memoryAddressBytes;
            var a1 = MemoryAddressBytes == 4 ? "00000001" : "0001";
            var a2 = MemoryAddressBytes == 4 ? "00020005" : "0005";
            var a3 = MemoryAddressBytes == 4 ? "00990099" : "0100";
            Memories[a1] = MakeMemory(7074000, CivMode.Usb, "FT8 40m");
            Memories[a2] = MakeMemory(145500000, CivMode.Fm, "S20");
            Memories[a3] = MakeMemory(14060000, CivMode.Cw, "QRP CW");
            for (int i = 1; i <= 140; i++) if (i % 7 != 0) Menus[i] = i % 5 == 0 ? Bcd.ToBcd(i * 3 % 256, 2) : new[] { (byte)(i % 3) };
            values["14 01"] = Bcd.ToBcd(80, 2);
            values["14 02"] = Bcd.ToBcd(255, 2);
            values["14 03"] = Bcd.ToBcd(0, 2);
            values["14 06"] = Bcd.ToBcd(128, 2);
            values["14 12"] = Bcd.ToBcd(128, 2);
            values["14 0A"] = Bcd.ToBcd(128, 2);
            values["14 07"] = Bcd.ToBcd(128, 2);
            values["14 08"] = Bcd.ToBcd(128, 2);
            values["16 02"] = new byte[] { 0x01 };
            values["16 12"] = new byte[] { 0x02 };
            values["16 22"] = new byte[] { 0x00 };
            values["16 40"] = new byte[] { 0x00 };
            values["16 41"] = new byte[] { 0x00 };
            values["16 46"] = new byte[] { 0x00 };
            values["16 48"] = new byte[] { 0x00 };
            values["11"] = new byte[] { 0x00 };
        }

        public bool IsSimulation { get { return true; } }

        /// <summary>Ausgeschaltet (18 00): keine Antworten, bis 18 01 mit Weckzeichen kommt.</summary>
        public bool PoweredOff;

        public bool WriteWake(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false;
            var f = CivFrame.Parse(frame);
            if (f != null && f.To == Address && f.Payload.Length == 2 && f.Payload[0] == 0x18 && f.Payload[1] == 0x01) PoweredOff = false;
            return true;
        }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre wie an der echten Schnittstelle
            if (PoweredOff) return true; // 18 01 ohne Weckzeichen reicht nicht
            Received.Add(frame);
            if (Echo) foreach (var b in frame) output.Enqueue(b);
            var f = CivFrame.Parse(frame);
            if (f == null || f.To != Address) return true;
            var reply = Process(f.Payload);
            if (reply != null) foreach (var b in CivFrame.Build(f.From, Address, reply)) output.Enqueue(b);
            return true;
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            int n = 0;
            while (n < buffer.Length && output.Count > 0) buffer[n++] = output.Dequeue();
            return n;
        }

        public void DiscardInput() { output.Clear(); }
        public void Dispose() { }

        private static readonly byte[] Ok = { CivFrame.Ok }, Ng = { CivFrame.Ng };

        private static byte[] Join(byte[] a, params byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0); b.CopyTo(r, a.Length);
            return r;
        }

        private byte[] Done(byte[] p) { Written.Add(CivFrame.Hex(p)); return Ok; }

        private byte[] Process(byte[] p)
        {
            byte cmd = p[0];
            int len = p.Length;
            switch (cmd)
            {
                case 0x03: return len == 1 ? Join(p, Bcd.FrequencyToBcd(FrequencyHz)) : Ng;
                case 0x04: return len == 1 ? Join(p, Mode, Filter) : Ng;
                case 0x05:
                    {
                        long hz = len == 6 ? Bcd.BcdToFrequency(p, 1, 5) : -1;
                        if (hz < 30000 || hz > 470000000) return Ng;
                        FrequencyHz = hz; MemoryMode = false;
                        return Done(p);
                    }
                case 0x06:
                    {
                        if (len < 2 || len > 3) return Ng;
                        byte m = p[1];
                        if (m > 0x08 && m != CivMode.Dv) return Ng;
                        Mode = m;
                        Filter = len == 3 ? p[2] : (byte)1; // ohne Filterbyte: FIL1
                        if (!CivMode.HasDataMode(m)) Data = false;
                        return Done(p);
                    }
                case 0x07: MemoryMode = false; return Done(p);
                case 0x08:
                    {
                        if (len == 1) { MemoryMode = true; return Done(p); }
                        int ch = len == 3 ? Bcd.FromBcd(p, 1, 2) : -1;
                        if (ch < 1 || ch > 99) return Ng;
                        MemoryMode = true; FrequencyHz = 7000000 + ch * 1000; Mode = CivMode.Lsb; Data = false;
                        return Done(p);
                    }
                case 0x15:
                    if (len != 2) return Ng;
                    if (p[1] == 0x02) return Join(p, Bcd.ToBcd(rnd.Next(0, 242), 2));
                    if (p[1] == 0x11 || p[1] == 0x12 || p[1] == 0x13) return Join(p, 0x00, 0x00); // Simulation sendet nie
                    return Ng;
                case 0x18: if (len != 2 || p[1] > 0x01) return Ng; if (p[1] == 0x00) PoweredOff = true; return Done(p);
                case 0x19: return len == 2 && p[1] == 0x00 ? Join(p, Address) : Ng;
                case 0x1A:
                    if (len >= 2 && p[1] == 0x00)
                    {
                        int al = MemoryAddressBytes;
                        if (len < 2 + al) return Ng;
                        string key = string.Concat(p.Skip(2).Take(al).Select(x => x.ToString("X2")));
                        if (len == 2 + al) { byte[] m; return Memories.TryGetValue(key, out m) ? Join(p, m) : Join(p, 0xFF); }
                        if (len == 3 + al && p[2 + al] == 0xFF) { Memories.Remove(key); return Done(p); }
                        Memories[key] = p.Skip(2 + al).ToArray();
                        return Done(p);
                    }
                    if (len >= 4 && p[1] == 0x05)
                    {
                        int n = Bcd.FromBcd(p, 2, 2);
                        byte[] v;
                        if (!Menus.TryGetValue(n, out v)) return Ng;
                        if (len == 4) return Join(p, v);
                        if (len - 4 != v.Length) return Ng;
                        Menus[n] = p.Skip(4).ToArray();
                        return Done(p);
                    }
                    if (len >= 2 && p[1] == 0x03)
                    {
                        if (len == 2) return Join(p, Bcd.ToBcd(Width, 1));
                        int w = Bcd.FromBcd(p, 2, 1);
                        int max = Mode == CivMode.Rtty || Mode == CivMode.RttyR ? 31 : Mode == CivMode.Am ? 49 : 40;
                        if (len != 3 || w < 0 || w > max || Mode == CivMode.Fm) return Ng;
                        Width = w; return Done(p);
                    }
                    if (len >= 2 && p[1] == 0x06)
                    {
                        if (len == 2) return Join(p, Data ? (byte)0x01 : (byte)0x00, Data ? Filter : (byte)0x00);
                        if (len != 4 || !CivMode.HasDataMode(Mode) || p[2] > 0x01) return Ng;
                        Data = p[2] == 0x01;
                        if (Data && p[3] >= 1 && p[3] <= 3) Filter = p[3];
                        return Done(p);
                    }
                    return Ng;
                case 0x1C:
                    if (len == 2 && p[1] == 0x00) return Join(p, Transmitting ? (byte)0x01 : (byte)0x00);
                    if (len == 3 && p[1] == 0x00) { Transmitting = p[2] != 0x00; return Done(p); } // kommt wegen TxGuard nie mit 01 an
                    return Ng;
                case 0x11:
                case 0x14:
                case 0x16:
                    {
                        string key = cmd == 0x11 ? "11" : len >= 2 ? CivFrame.Hex(new[] { p[0], p[1] }) : null;
                        int head = cmd == 0x11 ? 1 : 2;
                        byte[] v;
                        if (key == null || !values.TryGetValue(key, out v)) return Ng;
                        if (len == head) return Join(p, v);
                        if (len != head + v.Length) return Ng;
                        if (Ic7110 && cmd == 0x11 && p[1] != 0x00 && p[1] != (FrequencyHz >= 100000000 ? 0x10 : 0x20)) return Ng;
                        values[key] = p.Skip(head).ToArray();
                        return Done(p);
                    }
                default: return Ng;
            }
        }
    }
}
