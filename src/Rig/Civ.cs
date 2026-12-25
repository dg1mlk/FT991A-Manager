using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Ein CI-V-Rahmen (Icom): FE FE &lt;an&gt; &lt;von&gt; &lt;Befehl&gt; [Unterbefehl] [Daten …] FD.
    /// Payload = alles zwischen der Absenderadresse und FD (Befehl, Unterbefehl, Daten).
    /// </summary>
    public sealed class CivFrame
    {
        public const byte Preamble = 0xFE, End = 0xFD, Ok = 0xFB, Ng = 0xFA, Collision = 0xFC;
        /// <summary>Adresse des Steuerprogramms (Standard bei Icom: E0h).</summary>
        public const byte Controller = 0xE0;

        public byte To, From;
        public byte[] Payload = new byte[0];

        public bool IsOk { get { return Payload.Length == 1 && Payload[0] == Ok; } }
        public bool IsNg { get { return Payload.Length == 1 && Payload[0] == Ng; } }

        /// <summary>Rahmen aufbauen: FE FE to from payload FD.</summary>
        public static byte[] Build(byte to, byte from, params byte[] payload)
        {
            var b = new byte[payload.Length + 5];
            b[0] = Preamble; b[1] = Preamble; b[2] = to; b[3] = from;
            Array.Copy(payload, 0, b, 4, payload.Length);
            b[b.Length - 1] = End;
            return b;
        }

        public byte[] ToBytes() { return Build(To, From, Payload); }

        /// <summary>Einen vollständigen Rahmen (genau ein FE FE … FD) zerlegen; null, wenn er ungültig ist.</summary>
        public static CivFrame Parse(byte[] b)
        {
            if (b == null || b.Length < 6 || b[0] != Preamble || b[1] != Preamble || b[b.Length - 1] != End) return null;
            for (int i = 2; i < b.Length - 1; i++) if (b[i] == End || b[i] == Preamble || b[i] == Collision) return null;
            return new CivFrame { To = b[2], From = b[3], Payload = b.Skip(4).Take(b.Length - 5).ToArray() };
        }

        /// <summary>true, wenn die Payload mit den angegebenen Bytes beginnt (Antwort auf eine Abfrage).</summary>
        public bool StartsWith(byte[] prefix)
        {
            if (Payload.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++) if (Payload[i] != prefix[i]) return false;
            return true;
        }

        public static string Hex(byte[] b) { return b == null ? "" : string.Join(" ", b.Select(x => x.ToString("X2"))); }
        public override string ToString() { return Hex(ToBytes()); }
    }

    /// <summary>
    /// Setzt einen Bytestrom wieder zu CI-V-Rahmen zusammen. Kollisionszeichen (FC) verwerfen den angefangenen Rahmen,
    /// Bytes außerhalb eines Rahmens werden übersprungen.
    /// </summary>
    public sealed class CivParser
    {
        private readonly List<byte> buf = new List<byte>();

        public void Clear() { buf.Clear(); }

        /// <summary>Bytes einspeisen; liefert alle dabei fertig gewordenen Rahmen.</summary>
        public List<CivFrame> Feed(byte[] data, int count)
        {
            var done = new List<CivFrame>();
            for (int i = 0; i < count; i++)
            {
                byte x = data[i];
                if (x == CivFrame.Collision) { buf.Clear(); continue; }
                if (buf.Count < 2)
                {
                    if (x == CivFrame.Preamble) buf.Add(x); else buf.Clear();
                    continue;
                }
                if (x == CivFrame.Preamble && buf.Count == 2) continue; // zusätzliche FE vor dem Rahmen
                if (x == CivFrame.Preamble) { buf.Clear(); buf.Add(x); continue; } // neuer Rahmen ohne FD davor
                buf.Add(x);
                if (x == CivFrame.End)
                {
                    var f = CivFrame.Parse(buf.ToArray());
                    if (f != null) done.Add(f);
                    buf.Clear();
                }
                else if (buf.Count > 512) buf.Clear(); // kein CI-V-Rahmen ist so lang (IC-705-Speichersatz ~125 Byte; Bandscope 27 nicht genutzt)
            }
            return done;
        }
    }

    /// <summary>BCD-Umrechnung für CI-V (Frequenz: niederwertiges Byte zuerst; Pegel: höchstwertiges Byte zuerst).</summary>
    public static class Bcd
    {
        /// <summary>Frequenz in Hz → BCD, 10-Hz/1-Hz-Byte zuerst (CI-V 00/03/05). 5 Bytes = bis 9 999 999 999 Hz.</summary>
        public static byte[] FrequencyToBcd(long hz, int bytes = 5)
        {
            if (hz < 0) throw new ArgumentOutOfRangeException("hz");
            var b = new byte[bytes];
            for (int i = 0; i < bytes; i++)
            {
                int lo = (int)(hz % 10); hz /= 10;
                int hi = (int)(hz % 10); hz /= 10;
                b[i] = (byte)((hi << 4) | lo);
            }
            if (hz != 0) throw new ArgumentOutOfRangeException("hz");
            return b;
        }

        /// <summary>BCD (niederwertiges Byte zuerst) → Hz; -1 bei ungültigen Ziffern.</summary>
        public static long BcdToFrequency(byte[] b, int offset, int count)
        {
            if (b == null || offset < 0 || count <= 0 || offset + count > b.Length) return -1;
            long v = 0;
            for (int i = offset + count - 1; i >= offset; i--)
            {
                int hi = b[i] >> 4, lo = b[i] & 0x0F;
                if (hi > 9 || lo > 9) return -1;
                v = v * 100 + hi * 10 + lo;
            }
            return v;
        }

        /// <summary>Zahl → BCD, höchstwertiges Byte zuerst (Pegel 0000–0255 = 2 Bytes, Stufe 00–99 = 1 Byte).</summary>
        public static byte[] ToBcd(int value, int bytes)
        {
            if (value < 0) throw new ArgumentOutOfRangeException("value");
            var b = new byte[bytes];
            for (int i = bytes - 1; i >= 0; i--)
            {
                int lo = value % 10; value /= 10;
                int hi = value % 10; value /= 10;
                b[i] = (byte)((hi << 4) | lo);
            }
            if (value != 0) throw new ArgumentOutOfRangeException("value");
            return b;
        }

        /// <summary>BCD (höchstwertiges Byte zuerst) → Zahl; -1 bei ungültigen Ziffern.</summary>
        public static int FromBcd(byte[] b, int offset, int count)
        {
            if (b == null || offset < 0 || count <= 0 || offset + count > b.Length) return -1;
            int v = 0;
            for (int i = offset; i < offset + count; i++)
            {
                int hi = b[i] >> 4, lo = b[i] & 0x0F;
                if (hi > 9 || lo > 9) return -1;
                v = v * 100 + hi * 10 + lo;
            }
            return v;
        }
    }

    /// <summary>
    /// Betriebsarten: interner Modecode (wie FT-991A MD0x, siehe RigControl.ModeCode) ↔ CI-V-Modebyte (04/06) + Datenmodus (1A 06).
    /// </summary>
    public static class CivMode
    {
        public const byte Lsb = 0x00, Usb = 0x01, Am = 0x02, Cw = 0x03, Rtty = 0x04, Fm = 0x05, Wfm = 0x06, CwR = 0x07, RttyR = 0x08, Dv = 0x17;

        /// <summary>Interner Modecode → (CI-V-Mode, Datenmodus). false, wenn es die Betriebsart bei Icom nicht gibt (FM-N, AM-N, C4FM).</summary>
        public static bool ToCiv(char code, out byte mode, out bool data)
        {
            data = false; mode = 0;
            switch (code)
            {
                case '1': mode = Lsb; return true;
                case '2': mode = Usb; return true;
                case '3': mode = Cw; return true;
                case '7': mode = CwR; return true;
                case '4': mode = Fm; return true;
                case '5': mode = Am; return true;
                case '6': mode = Rtty; return true;   // RTTY (Mark unten) wie RTTY-LSB beim FT-991A
                case '9': mode = RttyR; return true;  // RTTY-R
                case '8': mode = Lsb; data = true; return true; // LSB-D
                case 'C': mode = Usb; data = true; return true; // USB-D
                case 'A': mode = Fm; data = true; return true;  // FM-D
                default: return false;
            }
        }

        /// <summary>CI-V-Mode + Datenmodus → interner Modecode ('0' = unbekannt, z. B. DV).</summary>
        public static char FromCiv(byte mode, bool data)
        {
            switch (mode)
            {
                case Lsb: return data ? '8' : '1';
                case Usb: return data ? 'C' : '2';
                case Am: return '5';      // AM-D gibt es beim FT-991A nicht – als AM anzeigen
                case Cw: return '3';
                case CwR: return '7';
                case Rtty: return '6';
                case RttyR: return '9';
                case Fm: return data ? 'A' : '4';
                case Wfm: return '4';     // nur IC-705/IC-7110; als FM anzeigen
                default: return '0';
            }
        }

        /// <summary>Datenmodus (1A 06) gibt es nur in SSB, AM und FM.</summary>
        public static bool HasDataMode(byte mode) { return mode == Lsb || mode == Usb || mode == Am || mode == Fm; }
    }

    /// <summary>
    /// Weckzeichen vor dem Einschaltbefehl 18 01: viele FE, Zahl nach Baudrate (IC-7300 Full Manual, Befehlstabelle, Fußnote 3).
    /// Der IC-705 braucht sie laut Reference Guide nicht; zusätzliche FE vor einem Rahmen stören nicht.
    /// </summary>
    public static class CivWake
    {
        public static int Count(int baud)
        {
            return baud >= 115200 ? 150 : baud >= 57600 ? 75 : baud >= 38400 ? 50 : baud >= 19200 ? 25 : baud >= 9600 ? 13 : 7;
        }

        public static byte[] Prepend(byte[] frame, int baud)
        {
            int n = Count(baud);
            var r = new byte[n + frame.Length];
            for (int i = 0; i < n; i++) r[i] = 0xFE;
            frame.CopyTo(r, n);
            return r;
        }
    }

    /// <summary>Byteweiser Übertragungsweg für CI-V (USB-COM-Port oder Simulation).</summary>
    public interface ICivPort : IDisposable
    {
        /// <summary>Einen vollständigen Rahmen senden. false, wenn TxGuard ihn verworfen hat (dann geht nichts zum Gerät).</summary>
        bool Write(byte[] frame);
        /// <summary>Einschaltbefehl (18 01) mit vorangestellten FE senden, die das ausgeschaltete Gerät wecken. false = verworfen.</summary>
        bool WriteWake(byte[] frame);
        /// <summary>Empfangene Bytes lesen; 0 bei Zeitüberschreitung.</summary>
        int Read(byte[] buffer, int timeoutMs);
        void DiscardInput();
        bool IsSimulation { get; }
    }

    /// <summary>CI-V über den USB-COM-Port des IC-7300/IC-705/IC-7110 (kein WLAN, kein Bluetooth).</summary>
    public sealed class SerialCivPort : ICivPort
    {
        private readonly SerialPort port;

        public SerialCivPort(string portName, int baud, StopBits stopBits)
        {
            port = new SerialPort(portName, baud, Parity.None, 8, stopBits);
            port.Handshake = Handshake.None;
            // WICHTIG: RTS und DTR bleiben AUS. Am IC-7300/IC-705/IC-7110 kann über „USB SEND“ bzw. „USB Keying (CW/RTTY)“
            // eine dieser Leitungen das Gerät auf Senden schalten oder tasten – das Programm sendet nie.
            port.RtsEnable = false;
            port.DtrEnable = false;
            port.ReadTimeout = 500;
            port.WriteTimeout = 1500;
            port.Open();
            Thread.Sleep(100);
            port.DiscardInBuffer();
        }

        public bool IsSimulation { get { return false; } }

        public bool Write(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false; // zentrale Sendesperre
            port.Write(frame, 0, frame.Length);
            return true;
        }

        public bool WriteWake(byte[] frame)
        {
            if (!TxGuard.AllowCiv(frame)) return false;
            var all = CivWake.Prepend(frame, port.BaudRate);
            port.Write(all, 0, all.Length);
            return true;
        }

        public int Read(byte[] buffer, int timeoutMs)
        {
            port.ReadTimeout = Math.Max(1, timeoutMs);
            try { return port.Read(buffer, 0, buffer.Length); }
            catch (TimeoutException) { return 0; }
        }

        public void DiscardInput() { port.DiscardInBuffer(); }

        public void Dispose()
        {
            try { if (port.IsOpen) port.Close(); } catch { }
            port.Dispose();
        }
    }
}
