using System;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Selbsttest Kenwood TS-590S: Betriebsarten, Messwerte, Sendesperre, Übersetzung und Sicherung mit simuliertem Gerät.</summary>
    public static class KenwoodSelfTest
    {
        private static TextWriter o;
        private static bool ok;

        private static void Check(bool cond, string what)
        {
            if (!cond) { ok = false; o.WriteLine("  Kenwood FEHLER: " + what); }
        }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            var keepCurrent = RigProfiles.Current; var keepSelected = RigProfiles.Selected;
            char keepMode = FilterWidth.Mode; bool? keepNar = FilterWidth.Narrow;
            try
            {
                Modes();
                Meters();
                Guard();
                Profile();
                RigProfiles.Current = RigProfiles.Ts590s;
                Bridge();
                Backup();
            }
            catch (Exception ex) { ok = false; o.WriteLine("  Kenwood FEHLER: " + ex); }
            finally
            {
                RigProfiles.Current = keepCurrent; RigProfiles.Selected = keepSelected;
                FilterWidth.Mode = keepMode; FilterWidth.Narrow = keepNar;
                TxGuard.SetCallsign("");
            }
            o.WriteLine("Kenwood (TS-590S): Betriebsarten, Messwerte, Sendesperre, Simulation, Sicherung " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static void Modes()
        {
            char md; bool data;
            Check(KenwoodMode.ToKenwood('2', out md, out data) && md == '2' && !data, "USB");
            Check(KenwoodMode.ToKenwood('C', out md, out data) && md == '2' && data, "DATA-USB = MD2 + DA1");
            Check(KenwoodMode.ToKenwood('8', out md, out data) && md == '1' && data, "DATA-LSB = MD1 + DA1");
            Check(KenwoodMode.ToKenwood('A', out md, out data) && md == '4' && data, "DATA-FM = MD4 + DA1");
            Check(KenwoodMode.ToKenwood('6', out md, out data) && md == '6' && KenwoodMode.ToKenwood('9', out md, out data) && md == '9', "RTTY = FSK/FSK-R");
            Check(!KenwoodMode.ToKenwood('E', out md, out data) && RigProfiles.Ts590s.MapMode('E') == '\0' && RigProfiles.Ts590s.MapMode('B') == '4', "C4FM gibt es nicht, FM-N → FM");
            Check(KenwoodMode.FromKenwood('2', true) == 'C' && KenwoodMode.FromKenwood('7', false) == '7' && KenwoodMode.FromKenwood('8', false) == '\0', "Kenwood → intern");
        }

        private static void Meters()
        {
            Check(Math.Abs(MeterCal.SDb(KenwoodMeter.SRaw(15))) < 1 && MeterCal.SText(KenwoodMeter.SRaw(15)) == "S9", "S-Meter 15 Punkte = S9");
            Check(KenwoodMeter.SRaw(0) < KenwoodMeter.SRaw(9) && KenwoodMeter.SRaw(30) == 255, "S-Meter Skala");
            Check(Math.Abs(KenwoodMeter.Swr(6) - 1.5) < 0.01 && Math.Abs(KenwoodMeter.Swr(12) - 2.0) < 0.01 && Math.Abs(MeterCal.SwrValue(KenwoodMeter.SwrRaw(12)) - 2.0) < 0.1, "SWR-Umrechnung");
            Check(Math.Abs(MeterCal.PoWatts(KenwoodMeter.PoRaw(15, 100)) - 50) < 3, "Po 15 Punkte = 50 W");
            Check(KenwoodMeter.AlcRaw(30) == 255 && KenwoodMeter.AlcRaw(0) == 0, "ALC-Skala");
        }

        private static void Guard()
        {
            Func<string, bool> allow = TxGuard.AllowKenwood;
            Check(TxGuard.Callsign == "" && !TxGuard.TxEnabled, "ohne Rufzeichen");
            Check(!allow("TX;") && !allow("TX0;") && !allow("TX1;") && !allow("TX2;"), "TX gesperrt (auch TX; = Senden)");
            Check(!allow("KY CQ CQ DE;") && allow("KY;") && !allow("PB1;") && allow("PB0;") && !allow("AC111;") && !allow("VX1;") && allow("VX0;"), "CW-Text, Sprachspeicher, Tuner, VOX gesperrt");
            Check(allow("RX;") && allow("FA00014074000;") && allow("MD2;") && allow("DA1;") && allow("IF;") && allow("SM0;") && allow("RM;") && allow("ID;"), "Abfragen und Abstimmen frei");
            Check(allow("EX0610000;") && !allow("EX06100001;") && !allow("MW0005" + SimulatedKenwoodRadio.MakeMemory(7074000, '2', false, "") + ";"), "Menü/Speicher schreiben gesperrt, lesen frei");
            Check(!allow("SR2;") && !allow("QI;") && !allow("SV;") && allow("PS0;") && allow("PS1;") && !allow("PS9;") && !allow("XX1;") && !allow("FA123;"), "Reset, Quick-Memory, Unbekanntes gesperrt; Ein/Aus erlaubt");
            Check(!allow("FA00014074000;TX;"), "Sendebefehl in einer Befehlsfolge erkannt");
            using (TxGuard.BeginCivRestore(new System.Collections.Generic.HashSet<int> { 61, 62 }))
            {
                Check(allow("EX00300003;") && !allow("EX06100005;") && allow("MW0005" + SimulatedKenwoodRadio.MakeMemory(7074000, '2', false, "") + ";"), "beim Wiederherstellen: Menüs/Speicher frei, Verbindung nie");
                Check(!allow("TX;") && !allow("QD;"), "beim Wiederherstellen: kein Senden, kein Löschen");
            }
            Check(!allow("EX00300003;"), "nach dem Wiederherstellen wieder gesperrt");

            TxGuard.SetCallsign("N0CALL");
            try
            {
                Check(allow("TX;") && allow("TX1;") && allow("KY TEST;") && allow("PB1;"), "mit Rufzeichen: Senden frei");
                Check(!allow("MW0005" + SimulatedKenwoodRadio.MakeMemory(7074000, '2', false, "") + ";") && !allow("EX00300003;") && !allow("SR2;"), "mit Rufzeichen: Speicher/Menüs beim Abstimmen weiter gesperrt");
                Check(!new KenwoodBackup(null, RigProfiles.Ts590s, null).DeniedMenus.Contains(69) && new KenwoodBackup(null, RigProfiles.Ts590s, null).DeniedMenus.Contains(62), "mit Rufzeichen: DATA VOX wiederherstellbar, USB-Geschwindigkeit nie");
            }
            finally { TxGuard.SetCallsign(""); }
            Check(new KenwoodBackup(null, RigProfiles.Ts590s, null).DeniedMenus.Contains(69) && !allow("TX;"), "ohne Rufzeichen wieder gesperrt");
        }

        private static void Profile()
        {
            var p = RigProfiles.Ts590s;
            Check(RigProfiles.ById("TS-590S") == p && RigProfiles.All.Contains(p), "TS-590S in der Geräteauswahl");
            RigProfiles.Load(new[] { "", "", "", "", "", "", "", "", "", "", "TS-590S", "" });
            Check(RigProfiles.Current == p && RigProfiles.SettingsLines().SequenceEqual(new[] { "TS-590S", "" }), "settings.txt TS-590S");
            Check(p.InRxRange(7074000) && p.InRxRange(50313000) && !p.InRxRange(145500000) && !p.InRxRange(40000000), "Empfangsbereich");
            Check(p.IsExpectedId("021") && !p.IsExpectedId("023"), "ID 021 = TS-590S (nicht SG)");
            Check(RigProfiles.Brand("FT-991A verbunden") == "TS-590S verbunden", "Gerätename in Texten");
            var f = KenwoodFilters.Instance;
            Check(f.Hz('2', false, 7) == 2400 && f.Hz('C', false, 8) == 500 && f.Hz('5', false, 3) == 5000 && f.Hz('3', false, 0) == 50 && f.Hz('6', false, 3) == 1500 && f.Hz('5', false, 4) == -1, "Filtertabellen");
            Check(f.IndexOfHz('3', 500) == 8 && f.IndexOfHz('3', 633) == 9 && KenwoodFilters.LowCutHz('2', 3) == 200 && KenwoodFilters.LowCutHz('C', 3) == -1 && KenwoodFilters.DataShiftIndex(2210) == 12, "Filterstufen");
            Check(p.LiveFuncs.Select(x => x.Key).Distinct().Count() == p.LiveFuncs.Count && p.LiveFuncs.Any(x => x.Key == "PWR") && p.LiveFuncs.Any(x => x.Key == "WIDTH") && p.LiveFuncs.Any(x => x.Key == "SHIFT"), "Live-Funktionen");
            RigProfiles.Load(new string[0]);
            Check(RigProfiles.Current == RigProfiles.Ft991a, "zurück auf FT-991A");
        }

        private static void Bridge()
        {
            var sim = new SimulatedKenwoodRadio();
            var bridge = new KenwoodCatBridge(sim, RigProfiles.Ts590s);
            using (var r = new Ft991a(bridge, s => { }, RigProfiles.Ts590s))
            {
                r.Connect();
                Check(r.RadioId == "021" && RigProfiles.Ts590s.IsExpectedId(r.RadioId), "Verbinden (ID021)");
                var st = r.ReadIf();
                Check(st.Valid && st.FrequencyHz == 14074000 && st.Mode == 'C' && st.State == '0', "IF + DA: 14,074 MHz DATA-USB");

                r.SendCommand("FA007074000;");
                Check(sim.FrequencyHz == 7074000 && r.QueryFast("FA;", "FA") == "FA007074000;" && sim.Written.Contains("FA00007074000"), "Frequenz FA 11 Stellen");
                r.SendCommand("MD02;");
                Check(sim.Mode == '2' && !sim.Data && r.QueryFast("MD0;", "MD0") == "MD02;", "USB setzen (MD2 + DA0)");
                r.SendCommand("MD08;");
                Check(sim.Mode == '1' && sim.Data && r.QueryFast("MD0;", "MD0") == "MD08;", "DATA-LSB (MD1 + DA1)");
                r.SendCommand("MD03;");
                Check(sim.Mode == '3' && r.ReadIf().Mode == '3', "CW, IF ohne DA");
                r.SendCommand("MD09;");
                Check(sim.Mode == '9' && r.QueryFast("MD0;", "MD0") == "MD09;", "FSK-R");
                Check(r.QueryFast("MD0E;", "MD0") == "?;", "C4FM abgelehnt");

                string sm = r.QueryFast("SM0;", "SM0");
                int smv;
                Check(sm != null && sm.Length == 7 && int.TryParse(sm.Substring(3, 3), out smv) && smv <= 255, "S-Meter SM0");
                Check(r.QueryFast("RM5;", "RM5") == "RM5000;" && r.QueryFast("RM6;", "RM6") == "RM6000;", "Po/SWR auf Empfang 0");

                // Live-Funktionen in USB: lesen, setzen, zurücklesen
                r.SendCommand("MD02;");
                FilterWidth.Mode = '2'; FilterWidth.Narrow = false;
                foreach (var f in RigProfiles.Ts590s.LiveFuncs.Where(x => x.Kind != LiveKind.Fixed && x.Key != "SHIFT"))
                {
                    string a = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string want = f.Kind == LiveKind.Level ? ((f.Min + f.Max) / 2).ToString() : f.Options[f.Options.Length - 1][0];
                    r.SendCommand(f.SetCommand(want));
                    string b = r.QueryFast(f.ReadCmd + ";", f.Prefix);
                    string gotv = b == null ? null : b.Substring(f.Prefix.Length).TrimEnd(';');
                    string exp = f.Kind == LiveKind.Level ? int.Parse(want).ToString(new string('0', f.Digits)) : want;
                    Check(a != null && a != "?;" && gotv != null && f.Display(gotv) == f.Display(exp), "Live-Funktion " + f.Key + ": " + a + " -> " + b);
                }
                Check(sim.Written.Contains("RG127") && sim.Written.Contains("PC052") && sim.Written.Contains("GC2") && sim.Written.Contains("NT20") && sim.Written.Contains("RA01")
                    && sim.Written.Contains("SH06") && sim.Written.Contains("SL05") && sim.Written.Contains("NL005") && sim.Written.Contains("FL2"), "Live-Befehle als Kenwood-Befehle");

                // Filter je Betriebsart
                r.SendCommand("MD0C;");
                r.SendCommand("SH008;");
                Check(sim.Sh == 8 && r.QueryFast("SH0;", "SH0") == "SH008;", "SSB-DATA Breite SH (500 Hz)");
                r.SendCommand("IS0+0300;");
                Check(sim.Sl == 8 && r.QueryFast("IS0;", "IS0") == "IS0+0300;" && r.QueryFast("SL0;", "SL0") == "?;", "SSB-DATA Verschiebung SL (1800 Hz)");
                r.SendCommand("MD03;");
                r.SendCommand("SH009;");
                Check(sim.Fw == 600 && r.QueryFast("SH0;", "SH0") == "SH009;" && sim.Written.Contains("FW0600"), "CW Bandbreite FW 600 Hz");
                r.SendCommand("IS0-0200;");
                Check(sim.Is == 600 && r.QueryFast("IS0;", "IS0") == "IS0-0200;", "CW Verschiebung IS 600 Hz");
                r.SendCommand("MD05;");
                r.SendCommand("SH003;");
                Check(sim.Sh == 3 && r.QueryFast("IS0;", "IS0") == "?;", "AM: SH, keine Verschiebung");
                r.SendCommand("MD02;");

                // Speicherkanal aufrufen (FR2 + MC) und zurück auf VFO (FR0) – nichts wird gespeichert
                r.SendCommand("MC005;");
                var ms = r.ReadIf();
                Check(sim.Function == 2 && ms.State == '1' && ms.Channel == "005" && ms.FrequencyHz == 14074000, "Speicherkanal 05");
                r.SendCommand("MA;");
                Check(sim.Function == 0 && r.ReadIf().State == '0', "VFO-Betrieb FR0");
                r.SendCommand("MC099;"); r.SendCommand("CH0;");
                Check(sim.Function == 2 && sim.Channel == 0 && r.ReadIf().Channel == "000", "Kanal ▲ (99 → 0)");
                r.SendCommand("CH1;");
                Check(sim.Channel == 99, "Kanal ▼ (0 → 99)");
                r.SendCommand("MA;");

                // Senden: Zwischensprache und Kenwood-Befehle gesperrt
                int n = sim.Received.Count;
                bridge.Send("TX1;MX1;");
                Check(sim.Received.Count == n && !sim.Transmitting, "TX1/MX1 erzeugen keinen Kenwood-Befehl");
                Check(!bridge.RawSet("TX") && !bridge.RawSet("KY CQ") && !bridge.RawSet("PB1") && !sim.Transmitting, "TX/KY/PB über Rohzugriff gesperrt");
                Check(r.QueryFast("EX006;", "EX") == "?;" && r.QueryFast("MT001;", "MT") == "?;", "FT-Menü/Speicher (EX/MT) abgelehnt");
                Check(!sim.Written.Any(w => w.StartsWith("MW") || (w.StartsWith("EX") && w.Length > 9) || w.StartsWith("TX") || w.StartsWith("SV") || w.StartsWith("QI")), "nie gesendet, nie gespeichert");

                // mit Rufzeichen: Senden möglich (Simulation)
                TxGuard.SetCallsign("N0CALL");
                try
                {
                    Check(bridge.RawSet("TX1") && sim.Transmitting && r.ReadIf().Valid, "mit Rufzeichen: TX1");
                    string po = r.QueryFast("RM5;", "RM5"), swr = r.QueryFast("RM6;", "RM6"), sm2 = r.QueryFast("SM0;", "SM0");
                    Check(po != null && po != "RM5000;" && swr != null && swr.Length == 7 && sm2 == "SM0000;", "beim Senden: Po aus SM, SWR aus RM, S-Meter 0 (" + po + " " + swr + ")");
                    Check(bridge.RawSet("RX") && !sim.Transmitting, "RX zurück auf Empfang");
                    r.ReadIf();
                }
                finally { TxGuard.SetCallsign(""); }
            }

            // Ein/Aus: PS0 → keine Antwort mehr; Weckzeichen „;“ und PS1
            var simP = new SimulatedKenwoodRadio();
            using (var rp = new Ft991a(new KenwoodCatBridge(simP, RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s))
            {
                Check(rp.ReadIf().Valid, "Ein/Aus: vorher an");
                rp.PowerOff();
                Check(simP.PoweredOff && simP.Written.Contains("PS0"), "Ausschalten PS0");
                rp.PowerOn();
                Check(!simP.PoweredOff && rp.ReadIf().Valid, "Einschalten ; + PS1");
            }

            // dBm: Vorverstärker 12 dB, Abschwächer 12 dB
            Check(MeterCal.Dbm(130, 7100000, 0, 0) == -73 && MeterCal.Dbm(130, 7100000, 1, 0) == -85 && MeterCal.Dbm(130, 50100000, 0, 1) == -81
                && MeterCal.GainMark(1, 1) == "PRE · ATT", "dBm TS-590S");

            // keine Antwort: Fehlermeldung des Profils
            bool noAnswer = false;
            try { using (var r3 = new Ft991a(new KenwoodCatBridge(new DeadPort(), RigProfiles.Ts590s), s => { }, RigProfiles.Ts590s)) r3.Connect(); }
            catch (IOException) { noAnswer = true; }
            Check(noAnswer, "keine Antwort erkannt");
        }

        private sealed class DeadPort : IKenwoodPort
        {
            public bool Write(string command) { return TxGuard.AllowKenwood(command); }
            public string Read(int timeoutMs) { return null; }
            public void DiscardInput() { }
            public bool IsSimulation { get { return true; } }
            public void Dispose() { }
        }

        private static void Backup()
        {
            var sim = new SimulatedKenwoodRadio();
            var bridge = new KenwoodCatBridge(sim, RigProfiles.Ts590s);
            var kb = new KenwoodBackup(bridge, RigProfiles.Ts590s, s => { });
            var data = kb.Backup(true, true, (a, b) => { });
            var c20 = data.Memories.FirstOrDefault(m => m.Channel == "020");
            var p0 = data.Memories.FirstOrDefault(m => m.Label == "P0");
            Check(data.RadioId == "TS-590S" && data.Menus.Count == 88 && data.Menus["087"] == "TS-590S " && data.Menus["062"] == "5", "Menüs 000–087 gelesen");
            Check(data.Memories.Count == 5 && data.Memories[0].Label == "00" && data.Memories[0].Frequency == "7.074000" && data.Memories[0].Mode == MemoryFields.ModeText('8') && data.Memories[0].Name == "FT8 40", "Kanäle gelesen");
            Check(c20 != null && c20.Raw.Contains("|") && c20.Shift.StartsWith("TX 29.5") && p0 != null && p0.Channel == "100" && p0.Raw.Contains("|"), "Split- und Programmkanal (zweite Hälfte)");

            string file = Path.Combine(Path.GetTempPath(), "ts590s-selftest-" + Guid.NewGuid().ToString("N") + ".json");
            data.Save(file);
            var loaded = BackupData.Load(file);
            try { File.Delete(file); } catch { }
            Check(loaded.RadioId == "TS-590S" && loaded.Menus.Count == 88 && loaded.Memories.Count == 5 && loaded.Memories[3].Raw == data.Memories[3].Raw, "Sicherungsdatei TS-590S");

            sim.Menus[3] = "9";                        // verstellt
            sim.Menus[62] = "1";                       // USB-Geschwindigkeit (gesperrt): darf nicht zurückgeschrieben werden
            sim.Menus[69] = "1";                       // DATA VOX: ohne Rufzeichen nicht zurückschreiben
            sim.Memories[5] = new[] { SimulatedKenwoodRadio.MakeMemory(21074000, '2', true, "XXX"), null };
            sim.Memories[20] = new[] { SimulatedKenwoodRadio.MakeMemory(29600000, '4', false, "FM 10m"), null }; // Split verloren
            sim.Memories.Remove(0);
            sim.Memories[33] = new[] { SimulatedKenwoodRadio.MakeMemory(3700000, '1', false, "neu"), null };  // nicht in der Sicherung
            sim.Written.Clear();
            var rm = kb.RestoreMenus(loaded, null, (a, b) => { });
            var rs = kb.RestoreMemories(loaded, (a, b) => { });
            Check(rm.Written == 1 && rm.Failed == 0 && rm.Skipped == kb.DeniedMenus.Count(x => loaded.Menus.ContainsKey(x.ToString("000"))), "Menüs zurückgeschrieben: " + rm.Written + "/" + rm.Skipped + "/" + rm.Failed);
            Check(sim.Menus[3] == "3" && sim.Menus[62] == "1" && sim.Menus[69] == "1", "gesperrte Menüs (USB-Geschwindigkeit, DATA VOX) nicht geschrieben");
            Check(rs.Written == 3 && rs.Unchanged == 2 && rs.Failed == 0 && sim.Memories[5][0] == data.Memories[1].Raw && sim.Memories[20][1] != null && sim.Memories.ContainsKey(0), "Kanäle zurückgeschrieben: " + rs.Written + "/" + rs.Unchanged + "/" + rs.Failed);
            Check(sim.Memories.ContainsKey(33) && !sim.Written.Any(w => w.StartsWith("QD") || w.StartsWith("SR")), "kein Kanal gelöscht");
            Check(sim.Written.Count(w => w.StartsWith("MW1020")) == 1 && sim.Written.IndexOf(sim.Written.First(w => w.StartsWith("MW0020"))) < sim.Written.IndexOf(sim.Written.First(w => w.StartsWith("MW1020"))), "Split: erst MW0, dann MW1");
            Check(!TxGuard.AllowKenwood("EX00300001;") && !TxGuard.AllowKenwood("MW0005" + SimulatedKenwoodRadio.EmptyMemory + ";"), "nach der Wiederherstellung wieder gesperrt");

            var bad = new BackupData { RadioId = "TS-590S" };
            bad.Memories.Add(new MemoryEntry { Channel = "007", Label = "07", Raw = "12345" });
            bad.Memories.Add(new MemoryEntry { Channel = "007", Label = "07", Raw = SimulatedKenwoodRadio.EmptyMemory });
            bad.Menus["005"] = "1;TX";
            var rb = kb.RestoreMemories(bad, (a, b) => { });
            var rbm = kb.RestoreMenus(bad, null, (a, b) => { });
            Check(rb.Failed == 2 && rb.Written == 0 && rbm.Failed == 1 && !sim.Memories.ContainsKey(7), "ungültige Einträge abgelehnt (auch leere Kanäle)");
        }
    }
}
