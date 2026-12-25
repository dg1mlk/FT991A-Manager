using System;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Icom CI-V: Rahmen, BCD, Betriebsarten, Sendesperre, Übersetzung mit simuliertem IC-7300/IC-705/IC-7110.</summary>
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
            byte keep7300 = RigProfiles.Ic7300.Address, keep705 = RigProfiles.Ic705.Address, keep7110 = RigProfiles.Ic7110.Address;
            try
            {
                Frames();
                BcdValues();
                Modes();
                Guard();
                Profiles();
                Bridge();
                LivePower();
                Backup();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  CI-V FEHLER: " + ex); }
            finally
            {
                RigProfiles.Current = keepCurrent; RigProfiles.Selected = keepSelected;
                RigProfiles.Ic7300.Address = keep7300; RigProfiles.Ic705.Address = keep705; RigProfiles.Ic7110.Address = keep7110;
            }
            o.WriteLine("CI-V (IC-7300/IC-705/IC-7110): Rahmen, BCD, Betriebsarten, Sendesperre, Simulation " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        /// <summary>COM-Port, der mit dem Ausschalten verschwindet und erst nach zwei Versuchen wieder da ist.</summary>
        private sealed class VanishingPort : ICivPort
        {
            private readonly SimulatedCivRadio sim;
            public VanishingPort(SimulatedCivRadio s) { sim = s; }
            private void Gone() { if (sim.PoweredOff) throw new IOException("Port verschwunden"); }
            public bool Write(byte[] f) { Gone(); return sim.Write(f); }
            public bool WriteWake(byte[] f) { Gone(); return sim.WriteWake(f); }
            public int Read(byte[] b, int t) { return sim.Read(b, t); }
            public void DiscardInput() { sim.DiscardInput(); }
            public void Dispose() { }
            public bool IsSimulation { get { return true; } }
        }

        /// <summary>Live-Betrieb: Ausschalten, Port weg, Gerät kommt wieder → selbst neu verbinden statt enden.</summary>
        private static void LivePower()
        {
            RigProfiles.Current = RigProfiles.Ic7300;
            var sim = new SimulatedCivRadio(0x94);
            int opens = 0;
            var lc = new LiveController(() =>
            {
                opens++;
                if (sim.PoweredOff) { if (opens >= 3) sim.PoweredOff = false; throw new IOException("Port fehlt"); }
                return new CivCatBridge(new VanishingPort(sim), RigProfiles.Ic7300);
            }, s => { });
            Func<Func<bool>, bool> wait = c => { for (int i = 0; i < 200 && !c(); i++) System.Threading.Thread.Sleep(50); return c(); };
            lc.Start();
            Check(wait(() => lc.RadioOn == true), "Live: Gerät an");
            lc.RequestPowerOff();
            Check(wait(() => lc.RadioOn == false) && lc.Running, "Live: ausgeschaltet, läuft weiter");
            Check(wait(() => lc.RadioOn == true) && opens >= 4, "Live: Port wieder da, neu verbunden");
            lc.Stop();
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
            var unknown = new[] { new[] { 0x1A, 0x00, 0x00 }, new[] { 0x24, 0x00, 0x00, 0x01 }, new[] { 0x25, 0x00 }, new[] { 0x27, 0x10, 0x01 }, new[] { 0x05, 0x00 }, new[] { 0x19, 0x01 } };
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

            // Sendefreigabe mit Rufzeichen (Entscheidung DG1MLK): ohne gültiges Rufzeichen gesperrt, mit Rufzeichen frei
            Check(TxGuard.Callsign == "" && !TxGuard.TxEnabled, "ohne Rufzeichen: Senden gesperrt");
            Check(TxGuard.IsValidTxCall("N0CALL") && TxGuard.IsValidTxCall("dl1abc/p") && TxGuard.IsValidTxCall("9A1AA") && TxGuard.IsValidTxCall("DL1ABC-2")
                && !TxGuard.IsValidTxCall("123") && !TxGuard.IsValidTxCall("DL1") && !TxGuard.IsValidTxCall("ABC") && !TxGuard.IsValidTxCall(""), "Rufzeichen prüfen");
            TxGuard.SetCallsign("123");
            Check(!TxGuard.TxEnabled && TxGuard.Filter("TX1;") == "", "ungültiges Rufzeichen: weiter gesperrt");
            TxGuard.SetCallsign("n0call");
            try
            {
                Check(TxGuard.Callsign == "N0CALL" && TxGuard.Filter("TX1;") == "TX1;" && TxGuard.Filter("FA014074000;MX1;") == "FA014074000;MX1;", "mit Rufzeichen: TX1/MX1 frei");
                Check(allow(new[] { 0x1C, 0x00, 0x01 }) && allow(new[] { 0x1C, 0x01, 0x02 }) && allow(new[] { 0x17, 0x43, 0x51 }), "mit Rufzeichen: CI-V-Senden frei");
                Check(!allow(new[] { 0x09 }) && !allow(new[] { 0x0B }) && !allow(new[] { 0x1A, 0x05, 0x00, 0x78, 0x01 }), "mit Rufzeichen: Speicher/Menüs beim Abstimmen weiter gesperrt");
                var simTx = new SimulatedCivRadio(0x94);
                Check(simTx.Write(CivFrame.Build(0x94, 0xE0, 0x1C, 0x00, 0x01)) && simTx.Transmitting, "Simulation sendet mit Rufzeichen");
                var ib = new IcomBackup(new CivCatBridge(simTx, RigProfiles.Ic7300), RigProfiles.Ic7300, s => { });
                Check(!ib.DeniedMenus.Contains(78) && ib.DeniedMenus.Contains(75), "mit Rufzeichen: USB SEND wiederherstellbar, CI-V nie");
            }
            finally { TxGuard.SetCallsign(""); }
            Check(!TxGuard.TxEnabled && TxGuard.Filter("TX1;") == "", "Rufzeichen gelöscht: wieder gesperrt");

            // Simulation: gesperrte Rahmen kommen dort nie an
            var sim = new SimulatedCivRadio(0x94);
            Check(!sim.Write(CivFrame.Build(0x94, 0xE0, 0x1C, 0x00, 0x01)) && sim.Received.Count == 0 && !sim.Transmitting, "Simulation erhält keinen Sendebefehl");
        }

        private static void Profiles()
        {
            Check(RigProfiles.Current == RigProfiles.Ft991a && RigProfiles.Ft991a.LiveFuncs == LiveFuncs.Ft991a && LiveFuncs.All == LiveFuncs.Ft991a, "Standard FT-991A, Funktionsliste unverändert");
            Check(RigProfiles.Ft991a.Bauds.SequenceEqual(new[] { "4800", "9600", "19200", "38400" }) && RigProfiles.Ft991a.Filters is Ft991aFilters, "FT-991A Baudraten und Filter");
            Check(RigProfiles.Ic7300.Address == 0x94 && RigProfiles.Ic705.Address == 0xA4 && RigProfiles.Ic7110.Address == 0xBA && RigProfiles.Ic7300.Bauds.Contains("115200"), "Icom Standardadressen");
            Check(RigProfiles.ParseAddress("94") == 0x94 && RigProfiles.ParseAddress("a4h") == 0xA4 && RigProfiles.ParseAddress("0x5E") == 0x5E
                && RigProfiles.ParseAddress("E0") == -1 && RigProfiles.ParseAddress("FE") == -1 && RigProfiles.ParseAddress("xyz") == -1 && RigProfiles.ParseAddress("") == -1, "CI-V-Adresse eingeben");
            Check(RigProfiles.Ic7300.InRxRange(7074000) && RigProfiles.Ic7300.InRxRange(70200000) && !RigProfiles.Ic7300.InRxRange(145500000)
                && RigProfiles.Ic705.InRxRange(145500000) && RigProfiles.Ic705.InRxRange(433500000) && !RigProfiles.Ic705.InRxRange(300000000)
                && RigProfiles.Ic7110.InRxRange(70200000) && RigProfiles.Ic7110.InRxRange(433500000) && !RigProfiles.Ic7110.InRxRange(300000000), "Empfangsbereiche");
            Check(RigProfiles.ById("IC-7110") == RigProfiles.Ic7110 && RigProfiles.All.Contains(RigProfiles.Ic7110)
                && RigProfiles.Ic7110.MaxPowerWattsAt(50150000) == 100 && RigProfiles.Ic7110.MaxPowerWattsAt(70200000) == 50 && RigProfiles.Ic7300.MaxPowerWattsAt(70200000) == 100, "IC-7110 in der Geräteauswahl, Leistung je Band");
            var fi = IcomFilters.Instance;
            Check(fi.Hz('2', false, 0) == 50 && fi.Hz('2', false, 9) == 500 && fi.Hz('2', false, 10) == 600 && fi.Hz('C', false, 34) == 3000 && fi.Hz('3', false, 40) == 3600
                && fi.Hz('2', false, 41) == -1 && fi.Hz('6', false, 31) == 2700 && fi.Hz('6', false, 32) == -1 && fi.Group('4') == null && fi.Steps('2', false).Length == 41
                && fi.Hz('5', false, 0) == 200 && fi.Hz('5', false, 49) == 10000 && fi.Hz('5', false, 50) == -1, "Icom Filterbreiten 1A 03");
            // Messwerte: Icom-Skala → Programmskala (S9 = 130, Watt, SWR)
            Check(IcomMeter.SRaw(120) == 130 && IcomMeter.SRaw(0) == 0 && IcomMeter.SRaw(241) == 255 && MeterCal.SText(IcomMeter.SRaw(67)) == "S5"
                && Math.Abs(MeterCal.PoWatts(IcomMeter.PoRaw(213, 100)) - 100) < 1.5 && Math.Abs(MeterCal.PoWatts(IcomMeter.PoRaw(143, 10)) - 5) < 0.5 && IcomMeter.PoRaw(0, 100) == 0
                && Math.Abs(MeterCal.SwrValue(IcomMeter.SwrRaw(48)) - 1.5) < 0.05 && Math.Abs(MeterCal.SwrValue(IcomMeter.SwrRaw(80)) - 2.0) < 0.05
                && MeterCal.SText(MeterCal.RawFromSDb(-12)) == "S7", "S-Meter/Po/SWR umgerechnet");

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

        private static void Backup()
        {
            // IC-7300: Menüs und Speicher lesen, Datei, Gerät verstellen, zurückspielen
            var sim = new SimulatedCivRadio(0x94, 2);
            var bridge = new CivCatBridge(sim, RigProfiles.Ic7300);
            var ib = new IcomBackup(bridge, RigProfiles.Ic7300, s => { });
            var data = ib.Backup(true, true, (a, b) => { });
            Check(data.RadioId == "IC-7300" && data.Menus.Count == 120 && data.Memories.Count == 3, "IC-7300 Sicherung: " + data.Menus.Count + " Menüs, " + data.Memories.Count + " Kanäle");
            var p1 = data.Memories.FirstOrDefault(m => m.Channel == "100");
            var c5 = data.Memories.FirstOrDefault(m => m.Channel == "005");
            Check(p1 != null && p1.Label == "P1" && p1.Frequency == "14.060000" && p1.Mode == "CW-U" && p1.Name == "QRP CW"
                && c5 != null && c5.Frequency == "145.500000" && c5.Mode == "FM" && c5.Name == "S20", "Speicherkanäle entschlüsselt");
            string file = Path.Combine(Path.GetTempPath(), "ic7300_selftest.json");
            data.Save(file);
            var loaded = BackupData.Load(file);
            Check(loaded.RadioId == "IC-7300" && loaded.Menus.Count == 120 && loaded.Memories.Count == 3 && loaded.Memories[0].Raw == data.Memories[0].Raw, "Sicherungsdatei IC-7300");

            sim.Menus[11] = new byte[] { 0x00 };          // verstellt
            sim.Menus[75] = new byte[] { 0x01 };          // CI-V-Einstellung (gesperrt): darf nicht zurückgeschrieben werden
            sim.Menus[78] = new byte[] { 0x02 };          // USB SEND = RTS: darf nicht zurückgeschrieben werden
            sim.Memories["0005"] = sim.MakeMemory(145600000, CivMode.Fm, "XXX");
            sim.Memories.Remove("0001");
            sim.Written.Clear();
            var rm = ib.RestoreMenus(loaded, null, (a, b) => { });
            var rs = ib.RestoreMemories(loaded, (a, b) => { });
            Check(rm.Written == 1 && rm.Failed == 0 && rm.Skipped == ib.DeniedMenus.Count(n => loaded.Menus.ContainsKey(n.ToString("0000"))), "Menüs zurückgeschrieben: " + rm.Written + "/" + rm.Skipped + "/" + rm.Failed);
            Check(sim.Menus[11][0] == (byte)(11 % 3) && sim.Menus[75][0] == 0x01 && sim.Menus[78][0] == 0x02, "gesperrte Menüs (CI-V, USB SEND) nicht geschrieben");
            Check(rs.Written == 2 && rs.Unchanged == 1 && rs.Failed == 0 && Same(sim.Memories["0005"], IcomBackup.FromHex(c5.Raw)) && sim.Memories.ContainsKey("0001"), "Kanäle zurückgeschrieben");
            Check(!sim.Written.Any(w => w.StartsWith("0B") || w.StartsWith("09") || w.EndsWith(" FF")), "kein Kanal gelöscht");
            Check(!TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, 0x1A, 0x05, 0x00, 0x10, 0x01)) && !TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, B(new[] { 0x1A, 0x00, 0x00, 0x01 }.Concat(sim.Memories["0001"].Select(x => (int)x)).ToArray()))),
                "nach der Wiederherstellung wieder gesperrt");
            using (TxGuard.BeginCivRestore(ib.DeniedMenus))
                Check(!TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, 0x1C, 0x00, 0x01)) && !TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, 0x1A, 0x00, 0x00, 0x01, 0xFF))
                    && !TxGuard.AllowCiv(CivFrame.Build(0x94, 0xE0, 0x09)), "auch beim Wiederherstellen: kein Senden, kein Löschen");
            try { File.Delete(file); } catch { }

            // IC-705: Gruppe + Kanal (4 Byte Adresse)
            var sim5 = new SimulatedCivRadio(0xA4, 4);
            var ib5 = new IcomBackup(new CivCatBridge(sim5, RigProfiles.Ic705), RigProfiles.Ic705, s => { });
            var d5 = ib5.Backup(false, true, (a, b) => { });
            var g2 = d5.Memories.FirstOrDefault(m => m.Channel == "02-05");
            Check(d5.Memories.Count == 3 && g2 != null && g2.Frequency == "145.500000" && g2.Name == "S20" && d5.Memories.Any(m => m.Channel == "99-99"), "IC-705 Speichergruppen");
            sim5.Memories["00020005"] = sim5.MakeMemory(145600000, CivMode.Fm, "neu");
            var r5 = ib5.RestoreMemories(d5, (a, b) => { });
            Check(r5.Written == 1 && r5.Unchanged == 2 && IcomBackup.ToHex(sim5.Memories["00020005"]) == g2.Raw, "IC-705 Kanal zurückgeschrieben");

            // IC-7110: Speichergruppen mit Anrufkanälen, eigene Menünummern, Datensatz mit einem Block
            var sim71 = new SimulatedCivRadio(0xBA, 4, true);
            sim71.Memories["01000002"] = sim71.MakeMemory(433500000, CivMode.Fm, "UHF Anruf");
            for (int i = 141; i <= 200; i++) sim71.Menus[i] = new byte[] { 0x01 };
            sim71.Menus[432] = new byte[] { 0x02 };
            var ib71 = new IcomBackup(new CivCatBridge(sim71, RigProfiles.Ic7110), RigProfiles.Ic7110, s => { });
            var d71 = ib71.Backup(true, true, (a, b) => { });
            var call = d71.Memories.FirstOrDefault(m => m.Channel == "100-02");
            Check(d71.RadioId == "IC-7110" && d71.Memories.Count == 4 && d71.Menus.ContainsKey("0432") && call != null && call.Label == "430 C1"
                && call.Frequency == "433.500000" && call.Name == "UHF Anruf" && call.Raw.Length == 128, "IC-7110 Sicherung mit Anrufkanälen");
            int[] never = { 49, 130, 131, 132, 136, 137, 139, 141, 143, 148, 181, 182 };
            foreach (int n in never) if (sim71.Menus.ContainsKey(n)) sim71.Menus[n] = sim71.Menus[n].Select(x => (byte)(x + 1)).ToArray();
            sim71.Menus[11] = new byte[] { 0x00 }; sim71.Menus[432] = new byte[] { 0x00 };
            sim71.Memories["01000002"] = sim71.MakeMemory(145500000, CivMode.Fm, "falsch");
            sim71.Written.Clear();
            var rm71 = ib71.RestoreMenus(d71, null, (a, b) => { });
            var rs71 = ib71.RestoreMemories(d71, (a, b) => { });
            Check(rm71.Written == 2 && rm71.Failed == 0 && sim71.Menus[432][0] == 0x02
                && !sim71.Written.Any(w => never.Any(n => w.StartsWith("1A 05 " + CivFrame.Hex(Bcd.ToBcd(n, 2))))), "IC-7110: Verbindung, Uhr und Sendetastung nicht geschrieben");
            Check(rs71.Written == 1 && rs71.Unchanged == 3 && rs71.Failed == 0 && IcomBackup.ToHex(sim71.Memories["01000002"]) == call.Raw, "IC-7110 Anrufkanal zurückgeschrieben");
            Check(IcomBackup.ParseChannelKey("100-04") == null && IcomBackup.ParseChannelKey("101-00") == null, "IC-7110: nur vier Anrufkanäle");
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
                Check(sm != null && sm.Length == 7 && int.TryParse(sm.Substring(3, 3), out smv) && smv <= 255, "S-Meter 15 02");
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
                    Check(a != null && a != "?;" && gotv != null && f.Display(gotv) == f.Display(exp), "Live-Funktion " + f.Key + ": " + a + " -> " + b);
                }
                Check(sim.Written.Contains("11 20") && sim.Written.Contains("14 01 01 27") && sim.Written.Contains("1A 03 24") && sim.Written.Contains("06 01 03")
                    && sim.Written.Contains("14 0A 01 28") && sim.Written.Contains("14 07 01 28") && sim.Written.Contains("14 08 01 28"), "Live-Befehle als CI-V");
                r.SendCommand("IS0-0100;");
                Check(sim.Written.Contains("14 07 01 24") && sim.Written.Contains("14 08 01 24") && r.QueryFast("IS0;", "IS0") == "IS0-0100;", "IF-Shift über PBT 14 07/14 08");
                r.SendCommand("PC010;");
                Check(sim.Written.Contains("14 0A 00 26") && r.QueryFast("PC;", "PC") == "PC010;", "Sendeleistung 10 W = 14 0A 0026");
                r.SendCommand("MD05;"); r.SendCommand("SH049;");
                Check(sim.Mode == CivMode.Am && sim.Width == 49 && r.QueryFast("SH0;", "SH0") == "SH049;", "AM-Filterbreite 1A 03 49");
                r.SendCommand("MD02;");

                // Speicherkanal aufrufen (08) und zurück auf VFO (07) – nichts wird gespeichert
                r.SendCommand("MC005;");
                Check(sim.MemoryMode && r.ReadIf().State == '1', "Speicherkanal 08 0005");
                r.SendCommand("MA;");
                Check(!sim.MemoryMode && r.ReadIf().State == '0', "VFO-Betrieb 07");
                r.SendCommand("MC099;"); r.SendCommand("CH0;");
                Check(sim.MemoryMode && sim.FrequencyHz == 7001000 && r.ReadIf().Channel == "001", "Kanal ▲ (99 → 1)");
                r.SendCommand("CH1;");
                Check(sim.FrequencyHz == 7099000 && r.ReadIf().Channel == "099", "Kanal ▼ (1 → 99)");
                r.SendCommand("MA;");

                // Sendesperre in der Zwischensprache und keine Sicherungsbefehle über CI-V
                int n = sim.Received.Count;
                bridge.Send("TX1;MX1;");
                Check(sim.Received.Count == n, "TX1/MX1 erzeugen keinen CI-V-Rahmen");
                Check(r.QueryFast("EX006;", "EX") == "?;" && r.QueryFast("MT001;", "MT") == "?;" && sim.Received.Count == n, "Menü/Speicher (EX/MT) ohne Busverkehr abgelehnt");
                Check(!sim.Transmitting && !sim.Written.Any(w => w.StartsWith("1C 00 01") || w.StartsWith("09") || w.StartsWith("0B")), "nie gesendet, nie gespeichert");
            }

            // Ein/Aus: 18 00 → keine Antwort mehr; 18 01 nur mit Weckzeichen
            var simP = new SimulatedCivRadio(0x94);
            using (var rp = new Ft991a(new CivCatBridge(simP, RigProfiles.Ic7300), s => { }, RigProfiles.Ic7300))
            {
                Check(rp.ReadIf().Valid, "Ein/Aus: vorher an");
                rp.PowerOff();
                Check(simP.PoweredOff && !rp.ReadIf().Valid, "Ausschalten 18 00");
                simP.Write(CivFrame.Build(0x94, CivFrame.Controller, 0x18, 0x01));
                Check(simP.PoweredOff, "18 01 ohne Weckzeichen reicht nicht");
                rp.PowerOn();
                Check(!simP.PoweredOff && rp.ReadIf().Valid, "Einschalten 18 01");
            }
            var wk = CivWake.Prepend(CivFrame.Build(0x94, CivFrame.Controller, 0x18, 0x01), 4800);
            Check(wk.Length == 14 && wk.Take(9).All(x => x == 0xFE) && wk[9] == 0x94 && CivWake.Count(115200) == 150 && CivWake.Count(19200) == 25, "Weckzeichen je Baudrate");
            Check(TxGuard.CivBlockReason(B(0x18, 0x02)) != null && TxGuard.CivBlockReason(B(0x18, 0x01, 0x00)) != null, "18: nur 00 und 01");

            // dBm: Vorverstärker und Abschwächer des gewählten Geräts
            RigProfiles.Current = RigProfiles.Ic7300;
            Check(MeterCal.Dbm(130, 7100000, 0, 0) == -73 && MeterCal.Dbm(130, 7100000, 1, 0) == -85 && MeterCal.Dbm(130, 7100000, 2, 0) == -93
                && MeterCal.Dbm(130, 7100000, -1, 1) == -53 && MeterCal.GainMark(2, 1) == "AMP2 · ATT", "dBm IC-7300");
            RigProfiles.Current = RigProfiles.Ic7110;
            Check(MeterCal.Dbm(130, 7100000, 0, 1) == -53 && MeterCal.Dbm(130, 145500000, 0, 1) == -83, "dBm IC-7110: 20 dB auf KW, 10 dB auf VHF/UHF");
            RigProfiles.Current = RigProfiles.Ic7300;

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

            // IC-7110: Leistung und Abschwächer hängen vom Band ab
            var sim71 = new SimulatedCivRadio(0xBA, 4, true) { Echo = false };
            using (var r71 = new Ft991a(new CivCatBridge(sim71, RigProfiles.Ic7110), s => { }, RigProfiles.Ic7110))
            {
                r71.Connect();
                Check(r71.RadioId == "BA" && RigProfiles.Ic7110.IsExpectedId(r71.RadioId), "IC-7110 verbinden (BAh)");
                r71.SendCommand("FA014074000;"); r71.SendCommand("PC100;"); r71.SendCommand("RA01;");
                Check(sim71.Written.Contains("14 0A 02 55") && r71.QueryFast("PC;", "PC") == "PC100;"
                    && sim71.Written.Contains("11 20") && r71.QueryFast("RA0;", "RA0") == "RA01;", "IC-7110 KW: 100 W, 20 dB");
                sim71.Written.Clear();
                r71.SendCommand("FA145500000;");
                Check(r71.QueryFast("PC;", "PC") == "PC050;", "IC-7110 2 m: volle Leistung = 50 W");
                r71.SendCommand("PC025;"); r71.SendCommand("RA01;");
                Check(sim71.Written.Contains("14 0A 01 28") && r71.QueryFast("PC;", "PC") == "PC025;"
                    && sim71.Written.Contains("11 10") && r71.QueryFast("RA0;", "RA0") == "RA01;", "IC-7110 2 m: 25 W, 10 dB");
                r71.SendCommand("PC080;");
                Check(r71.QueryFast("PC;", "PC") == "PC050;", "IC-7110 2 m: mehr als 50 W → 50 W");
                r71.SendCommand("RA00;");
                Check(sim71.Written.Contains("11 00") && r71.QueryFast("RA0;", "RA0") == "RA00;", "IC-7110 Abschwächer aus");
            }
        }
    }
}
