using System;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Icom CI-V: Rahmen, BCD, Betriebsarten, Sendesperre, Übersetzung mit simuliertem IC-7300/IC-705.</summary>
    public static class CivSelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  CI-V FEHLER: " + what); }
        }

        private static byte[] B(params int[] x) { return x.Select(v => (byte)v).ToArray(); }
        private static bool Same(byte[] a, byte[] b) { return a != null && b != null && a.SequenceEqual(b); }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keepCurrent = RigProfiles.Current; var keepSelected = RigProfiles.Selected;
            byte keep7300 = RigProfiles.Ic7300.Address, keep705 = RigProfiles.Ic705.Address;
            try
            {
                Frames();
                BcdValues();
                Modes();
                Guard();
                Profiles();
                Bridge();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  CI-V FEHLER: " + ex); }
            finally
            {
                RigProfiles.Current = keepCurrent; RigProfiles.Selected = keepSelected;
                RigProfiles.Ic7300.Address = keep7300; RigProfiles.Ic705.Address = keep705;
            }
            o.WriteLine("CI-V (IC-7300/IC-705): Rahmen, BCD, Betriebsarten, Sendesperre, Simulation " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Frames()
        {
            Check(Same(CivFrame.Build(0x94, 0xE0, 0x03), B(0xFE, 0xFE, 0x94, 0xE0, 0x03, 0xFD)), "Rahmenaufbau 03");
            Check(Same(CivFrame.Build(0xA4, 0xE0, 0x14, 0x01, 0x01, 0x28), B(0xFE, 0xFE, 0xA4, 0xE0, 0x14, 0x01, 0x01, 0x28, 0xFD)), "Rahmenaufbau 14 01");
            var f = CivFrame.Parse(B(0xFE, 0xFE, 0xE0, 0x94, 0x04, 0x01, 0x02, 0xFD));
            Check(f != null && f.To == 0xE0 && f.From == 0x94 && Same(f.Payload, B(0x04, 0x01, 0x02)), "Rahmen zerlegen");
            Check(CivFrame.Parse(B(0xFE, 0xFE, 0xE0, 0x94, 0xFB, 0xFD)).IsOk && CivFrame.Parse(B(0xFE, 0xFE, 0xE0, 0x94, 0xFA, 0xFD)).IsNg, "OK/NG erkennen");
            Check(CivFrame.Parse(B(0xFE, 0xFE, 0xE0, 0x94, 0x03)) == null && CivFrame.Parse(B(0xFE, 0xE0, 0x94, 0x03, 0xFD)) == null
                && CivFrame.Parse(B(0xFE, 0xFE, 0xE0, 0x94, 0xFD)) == null, "ungültige Rahmen abgelehnt");

            // Strom: Müll, Echo, Kollision (FC), Antwort in zwei Teilen, zusätzliche FE
            var p = new CivParser();
            var s1 = B(0x00, 0x13, 0xFE, 0xFE, 0x94, 0xE0, 0x03, 0xFD, 0xFE, 0xFE, 0x94, 0xFC, 0xFE, 0xFE, 0xFE, 0xE0, 0x94, 0x03, 0x00);
            var s2 = B(0x40, 0x07, 0x14, 0x00, 0xFD);
            var got = p.Feed(s1, s1.Length).Concat(p.Feed(s2, s2.Length)).ToList();
            Check(got.Count == 2 && got[0].To == 0x94 && got[0].From == 0xE0 && got[1].To == 0xE0
                && Bcd.BcdToFrequency(got[1].Payload, 1, 5) == 14074000, "Rahmen aus Bytestrom (Echo, Kollision, geteilt)");
        }

        private static void BcdValues()
        {
            Check(Same(Bcd.FrequencyToBcd(14074000), B(0x00, 0x40, 0x07, 0x14, 0x00)), "BCD 14,074 MHz");
            Check(Same(Bcd.FrequencyToBcd(145500000), B(0x00, 0x00, 0x50, 0x45, 0x01)), "BCD 145,5 MHz");
            Check(Same(Bcd.FrequencyToBcd(7074001), B(0x01, 0x40, 0x07, 0x07, 0x00)), "BCD 1-Hz-Stelle");
            Check(Same(Bcd.FrequencyToBcd(470000000), B(0x00, 0x00, 0x00, 0x70, 0x04)), "BCD 470 MHz");
            foreach (long hz in new long[] { 30000, 1840000, 7074000, 14074000, 28074123, 50313000, 144174000, 432065000, 9999999999 })
                Check(Bcd.BcdToFrequency(Bcd.FrequencyToBcd(hz), 0, 5) == hz, "BCD hin und zurück " + hz);
            Check(Bcd.BcdToFrequency(B(0x0A, 0, 0, 0, 0), 0, 5) == -1, "BCD ungültige Ziffer");
            bool tooBig = false;
            try { Bcd.FrequencyToBcd(10000000000); } catch (ArgumentOutOfRangeException) { tooBig = true; }
            Check(tooBig, "BCD zu große Frequenz");
            Check(Same(Bcd.ToBcd(255, 2), B(0x02, 0x55)) && Same(Bcd.ToBcd(128, 2), B(0x01, 0x28)) && Same(Bcd.ToBcd(34, 1), B(0x34)), "BCD Pegel");
            Check(Bcd.FromBcd(B(0x02, 0x41), 0, 2) == 241 && Bcd.FromBcd(B(0x1F), 0, 1) == -1, "BCD Pegel lesen");
        }

        private static void Modes()
        {
            foreach (char c in "12374569" + "8CA")
            {
                byte m; bool d;
                Check(CivMode.ToCiv(c, out m, out d) && CivMode.FromCiv(m, d) == c, "Betriebsart " + c);
            }
            byte mm; bool dd;
            Check(CivMode.ToCiv('C', out mm, out dd) && mm == 0x01 && dd, "DATA-USB = USB + Datenmodus");
            Check(CivMode.ToCiv('6', out mm, out dd) && mm == 0x04 && !dd && CivMode.ToCiv('9', out mm, out dd) && mm == 0x08, "RTTY/RTTY-R");
            Check(!CivMode.ToCiv('B', out mm, out dd) && !CivMode.ToCiv('E', out mm, out dd), "FM-N/C4FM gibt es nicht");
            Check(CivMode.FromCiv(0x17, false) == '0' && CivMode.FromCiv(0x06, false) == '4', "DV/WFM (IC-705)");
            var ic = RigProfiles.Ic7300;
            Check(ic.MapMode('B') == '4' && ic.MapMode('D') == '5' && ic.MapMode('E') == '\0' && ic.MapMode('C') == 'C', "Icom: Betriebsarten angepasst");
            Check("12374569BCADE".All(c => RigProfiles.Ft991a.MapMode(c) == c), "FT-991A: Betriebsarten unverändert");
        }

        private static void Guard()
        {
            Func<int[], bool> allow = x => TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, B(x)));
            int before = TxGuard.BlockedCount;
            var tx = new[]
            {
                new[] { 0x1C, 0x00, 0x01 }, new[] { 0x1C, 0x00, 0x02 }, new[] { 0x1C, 0x01, 0x02 }, new[] { 0x1C, 0x02, 0x01 },
                new[] { 0x17, 0x43, 0x51 }, new[] { 0x17, 0xFF }, new[] { 0x28, 0x00, 0x01 }, new[] { 0x28, 0x00, 0x08 },
                new[] { 0x16, 0x46, 0x01 }, new[] { 0x16, 0x47, 0x01 }, new[] { 0x29, 0x00, 0x1C, 0x00, 0x01 },
            };
            foreach (var x in tx) Check(!allow(x) && TxGuard.CivBlockReason(B(x)) == "tx", "Sendebefehl verworfen: " + CivFrame.Hex(B(x)));
            var mem = new[]
            {
                new[] { 0x09 }, new[] { 0x0B }, new[] { 0x1A, 0x00, 0x00, 0x01, 0x01 }, new[] { 0x1A, 0x05, 0x00, 0x78, 0x01 }, new[] { 0x1A, 0x01, 0x03, 0x01, 0x00 },
            };
            foreach (var x in mem) Check(!allow(x) && TxGuard.CivBlockReason(B(x)) == "mem", "Schreibbefehl verworfen: " + CivFrame.Hex(B(x)));
            var unknown = new[] { new[] { 0x24, 0x00, 0x00, 0x01 }, new[] { 0x25, 0x00 }, new[] { 0x27, 0x10, 0x01 }, new[] { 0x05, 0x00 }, new[] { 0x19, 0x01 } };
            foreach (var x in unknown) Check(!allow(x), "nicht freigegebener Befehl verworfen: " + CivFrame.Hex(B(x)));
            Check(!TxGuard.AllowCiv(B(0xFE, 0xFE, 0x94, 0xE0, 0x1C, 0x00, 0x01)), "Rahmen ohne FD verworfen");
            int blocked = TxGuard.BlockedCount - before;
            Check(blocked == tx.Length + mem.Length + unknown.Length + 1, "jeder gesperrte CI-V-Befehl gezählt");

            var fine = new[]
            {
                new[] { 0x03 }, new[] { 0x04 }, new[] { 0x05, 0x00, 0x40, 0x07, 0x14, 0x00 }, new[] { 0x06, 0x01, 0x01 }, new[] { 0x07 },
                new[] { 0x14, 0x01, 0x01, 0x28 }, new[] { 0x15, 0x02 }, new[] { 0x16, 0x46, 0x00 }, new[] { 0x16, 0x22, 0x01 }, new[] { 0x19, 0x00 },
                new[] { 0x1A, 0x06, 0x01, 0x01 }, new[] { 0x1A, 0x03, 0x34 }, new[] { 0x1C, 0x00 }, new[] { 0x1C, 0x00, 0x00 }, new[] { 0x1C, 0x01, 0x01 },
                new[] { 0x28, 0x00, 0x00 }, new[] { 0x11, 0x20 },
            };
            foreach (var x in fine) Check(allow(x), "erlaubter Befehl geht durch: " + CivFrame.Hex(B(x)));
            Check(TxGuard.BlockedCount - before == blocked, "erlaubte Befehle nicht gezählt");

            // Simulation: gesperrte Rahmen kommen dort nie an
            var sim = new SimulatedCivRadio(0x94);
            Check(!sim.Write(CivFrame.Build(0x94, 0xE0, 0x1C, 0x00, 0x01)) && sim.Received.Count == 0 && !sim.Transmitting, "Simulation erhält keinen Sendebefehl");
        }

        private static void Profiles()
        {
            Check(RigProfiles.Current == RigProfiles.Ft991a && RigProfiles.Ft991a.LiveFuncs == LiveFuncs.Ft991a && LiveFuncs.All == LiveFuncs.Ft991a, "Standard FT-991A, Funktionsliste unverändert");
            Check(RigProfiles.Ft991a.Bauds.SequenceEqual(new[] { "4800", "9600", "19200", "38400" }) && RigProfiles.Ft991a.Filters is Ft991aFilters, "FT-991A Baudraten und Filter");
            Check(RigProfiles.Ic7300.Address == 0x94 && RigProfiles.Ic705.Address == 0xA4 && RigProfiles.Ic7300.Bauds.Contains("115200"), "Icom Standardadressen");
            Check(RigProfiles.ParseAddress("94") == 0x94 && RigProfiles.ParseAddress("a4h") == 0xA4 && RigProfiles.ParseAddress("0x5E") == 0x5E
                && RigProfiles.ParseAddress("E0") == -1 && RigProfiles.ParseAddress("FE") == -1 && RigProfiles.ParseAddress("xyz") == -1 && RigProfiles.ParseAddress("") == -1, "CI-V-Adresse eingeben");
            Check(RigProfiles.Ic7300.InRxRange(7074000) && RigProfiles.Ic7300.InRxRange(70200000) && !RigProfiles.Ic7300.InRxRange(145500000)
                && RigProfiles.Ic705.InRxRange(145500000) && RigProfiles.Ic705.InRxRange(433500000) && !RigProfiles.Ic705.InRxRange(300000000), "Empfangsbereiche");
            var fi = IcomFilters.Instance;
            Check(fi.Hz('2', false, 0) == 50 && fi.Hz('2', false, 9) == 500 && fi.Hz('2', false, 10) == 600 && fi.Hz('C', false, 34) == 3000 && fi.Hz('3', false, 40) == 3600
                && fi.Hz('2', false, 41) == -1 && fi.Hz('6', false, 31) == 2700 && fi.Hz('6', false, 32) == -1 && fi.Group('4') == null && fi.Steps('2', false).Length == 41, "Icom Filterbreiten 1A 03");

            // settings.txt: ältere Datei (10 Zeilen) → FT-991A; angehängte Zeilen → Gerät und Adresse
            var old = new[] { "COM4", "4800", "1", "radio", "0", "", "0", "0", "0", "0" };
            RigProfiles.Load(old);
            Check(RigProfiles.Current == RigProfiles.Ft991a && RigProfiles.SettingsLines().SequenceEqual(new[] { "FT-991A", "" }), "alte settings.txt → FT-991A");
            RigProfiles.Load(old.Concat(new[] { "IC-705", "A6" }).ToArray());
            Check(RigProfiles.Current == RigProfiles.Ic705 && RigProfiles.Ic705.Address == 0xA6 && RigProfiles.SettingsLines().SequenceEqual(new[] { "IC-705", "A6" }), "settings.txt IC-705 mit Adresse");
            RigProfiles.Load(old.Concat(new[] { "unbekannt" }).ToArray());
            Check(RigProfiles.Current == RigProfiles.Ft991a, "unbekanntes Gerät → FT-991A");
            RigProfiles.Ic705.Address = 0xA4;
        }

        private static void Bridge()
        {
            var sim = new SimulatedCivRadio(0x94) { Echo = true };
            var bridge = new CivCatBridge(sim, RigProfiles.Ic7300);
            using (var r = new Ft991a(bridge, s => { }, RigProfiles.Ic7300))
            {
                r.Connect();
                Check(r.RadioId == "94" && RigProfiles.Ic7300.IsExpectedId(r.RadioId), "Verbinden über CI-V (19 00, mit Echo)");
                var st = r.ReadIf();
                Check(st.Valid && st.FrequencyHz == 14074000 && st.Mode == 'C' && st.State == '0', "IF aus 03/04/1A 06: 14,074 MHz DATA-USB");

                r.SendCommand("FA007074000;");
                Check(sim.FrequencyHz == 7074000 && r.QueryFast("FA;", "FA") == "FA007074000;", "Frequenz setzen (05) und lesen (03)");
                Check(sim.Written.Contains("05 00 40 07 07 00"), "Frequenzrahmen 05 BCD");
                r.SendCommand("MD02;");
                Check(sim.Mode == CivMode.Usb && !sim.Data && sim.Filter == 1 && r.QueryFast("MD0;", "MD0") == "MD02;", "USB setzen (06 + 1A 06 00 00)");
                sim.Filter = 2;
                r.SendCommand("MD0C;");
                Check(sim.Mode == CivMode.Usb && sim.Data && sim.Filter == 2 && sim.Written.Contains("1A 06 01 02") && r.QueryFast("MD0;", "MD0") == "MD0C;", "DATA-USB, Filter bleibt");
                r.SendCommand("MD03;");
                Check(sim.Mode == CivMode.Cw && !sim.Data && r.QueryFast("MD0;", "MD0") == "MD03;", "CW setzen");
                r.SendCommand("MD09;");
                Check(sim.Mode == CivMode.RttyR && r.QueryFast("MD0;", "MD0") == "MD09;", "RTTY-R setzen");
                Check(r.QueryFast("MD0E;", "MD0") == "?;", "C4FM abgelehnt");
                r.SendCommand("MD02;");

                string sm = r.QueryFast("SM0;", "SM0");
                int smv;
                Check(sm != null && sm.Length == 7 && int.TryParse(sm.Substring(3, 3), out smv) && smv <= 241, "S-Meter 15 02");
                Check(r.QueryFast("RM5;", "RM5") == "RM5000;" && r.QueryFast("RM6;", "RM6") == "RM6000;", "Po/SWR 15 11/15 12");

                // Live-Funktionen: lesen, setzen, zurücklesen
                foreach (var f in RigProfiles.Ic7300.LiveFuncs.Where(x => x.Kind != LiveKind.Fixed))
                {
                    string a = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string want = f.Kind == LiveKind.Level ? ((f.Min + f.Max) / 2).ToString() : f.Options[f.Options.Length - 1][0];
                    r.SendCommand(f.SetCommand(want));
                    string b = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string gotv = b == null ? null : b.Substring(f.Prefix.Length).TrimEnd(';');
                    string exp = f.Kind == LiveKind.Level ? int.Parse(want).ToString(new string('0', f.Digits)) : want;
                    Check(a != null && a != "?;" && gotv == exp, "Live-Funktion " + f.Key + ": " + a + " -> " + b);
                }
                Check(sim.Written.Contains("11 20") && sim.Written.Contains("14 01 01 27") && sim.Written.Contains("1A 03 20") && sim.Written.Contains("06 01 03"), "Live-Befehle als CI-V");

                // Speicherkanal aufrufen (08) und zurück auf VFO (07) – nichts wird gespeichert
                r.SendCommand("MC005;");
                Check(sim.MemoryMode && r.ReadIf().State == '1', "Speicherkanal 08 0005");
                r.SendCommand("MA;");
                Check(!sim.MemoryMode && r.ReadIf().State == '0', "VFO-Betrieb 07");

                // Sendesperre in der Zwischensprache und keine Sicherungsbefehle über CI-V
                int n = sim.Received.Count;
                bridge.Send("TX1;MX1;");
                Check(sim.Received.Count == n, "TX1/MX1 erzeugen keinen CI-V-Rahmen");
                Check(r.QueryFast("EX006;", "EX") == "?;" && r.QueryFast("MT001;", "MT") == "?;" && sim.Received.Count == n, "Menü/Speicher (EX/MT) ohne Busverkehr abgelehnt");
                Check(!sim.Transmitting && !sim.Written.Any(w => w.StartsWith("1C 00 01") || w.StartsWith("09") || w.StartsWith("0B")), "nie gesendet, nie gespeichert");
            }

            // ohne Echo, falsche Adresse
            var sim2 = new SimulatedCivRadio(0xA4) { Echo = false };
            using (var r2 = new Ft991a(new CivCatBridge(sim2, RigProfiles.Ic705), s => { }, RigProfiles.Ic705))
            {
                r2.Connect();
                Check(r2.RadioId == "A4", "IC-705 ohne Echo");
            }
            var sim3 = new SimulatedCivRadio(0x94);
            bool noAnswer = false;
            try { using (var r3 = new Ft991a(new CivCatBridge(sim3, RigProfiles.Ic705), s => { }, RigProfiles.Ic705)) r3.Connect(); }
            catch (IOException) { noAnswer = true; }
            Check(noAnswer, "falsche CI-V-Adresse: keine Antwort");
        }
    }
}
