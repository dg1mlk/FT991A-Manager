#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>Selbsttest für DX-Cluster-Parser, Bandplan, Gerätesteuerung und Cluster-Anmeldung (ohne Internet).</summary>
    internal static class DxSelfTest
    {
        public static bool Run(TextWriter log)
        {
            bool ok = true;
            var now = new DateTime(2026, 12, 12, 22, 30, 0, DateTimeKind.Utc);
            void Check(bool cond, string what) { if (!cond) { log.WriteLine("DX FEHLER: " + what); ok = false; } }

            // --- Parser
            var a = SpotParser.Parse("DX de EA5WU:     14074.0  JA1ABC       FT8 -12 dB 1450 Hz            2210Z IM98", now);
            Check(a != null && a.Call == "JA1ABC" && a.FrequencyHz == 14074000 && a.Mode == "FT8" && a.Band == "20m" && a.Spotter == "EA5WU" && a.Locator == "IM98" && a.TimeUtc.Hour == 22 && a.TimeUtc.Minute == 10, "Live-Spot FT8");
            var b = SpotParser.Parse("DX de DL8LAS-#:  7012.5  VK2DX        CW 18 dB 24 WPM CQ           2229Z", now);
            Check(b != null && b.Mode == "CW" && b.Spotter == "DL8LAS-#" && b.Band == "40m", "RBN-Spot CW");
            var c = SpotParser.Parse("  21295.0  PY2XYZ      12-Dec-2026 2205Z  up 5 loud                    <G4ABC>", now);
            Check(c != null && c.Call == "PY2XYZ" && c.Spotter == "G4ABC" && c.Mode == "SSB" && c.Band == "15m", "sh/dx-Zeile, Fonie nach Bandplan");
            var d = SpotParser.Parse("DX de OH2BH:      3520.0  OH0Z         tnx qso                       2359Z", now);
            Check(d != null && d.TimeUtc.Day == 11 && d.Mode == "CW", "Spot von gestern / CW nach Bandplan");
            Check(SpotParser.Parse("DG1MLK de VE7CC-1 12-Dec-2026 2210Z >", now) == null, "Prompt ist kein Spot");
            Check(SpotParser.Parse("WWV de W0MU <18>:   SFI=150, A=5, K=1", now) == null, "WWV ist kein Spot");
            var bad = SpotParser.Parse("DX de X1X:  14025.0  K1ABC  CW  2360Z", now);
            Check(bad != null && bad.TimeUtc == now, "ungültige Uhrzeit 2360Z -> Empfangszeit");
            Check(SpotParser.Parse("DX de X1X:  14025.0  K1ABC  CW  2500Z", now)?.TimeUtc == now, "ungültige Stunde 2500Z -> Empfangszeit");

            // --- Einstellregeln
            var p1 = BandPlan.Plan(a!);
            Check(p1.DialHz == 14074000 && p1.RigMode == "DATA-USB", "FT8 -> Dial 14074 DATA-USB");
            var ft8off = SpotParser.Parse("DX de X1X:  14075.8  K1ABC  FT8 -05 dB  2210Z", now)!;
            Check(BandPlan.Plan(ft8off).DialHz == 14074000, "FT8 mit Audio-Offset -> Dial 14074");
            Check(BandPlan.Plan(SpotParser.Parse("DX de X1X:   7070.0  K1ABC  PSK31  2210Z", now)!).DialHz == 7069000, "PSK 1 kHz tiefer");
            var ssb80 = SpotParser.Parse("DX de X1X:   3775.0  OH0Z  59  2210Z", now)!;
            Check(BandPlan.Plan(ssb80).RigMode == "LSB" && BandPlan.Plan(c!).RigMode == "USB", "SSB: LSB unter 10 MHz, sonst USB");
            Check(BandPlan.Plan(b!).RigMode == "CW-U", "CW -> CW-U");
            Check(RigControl.ModeCode("DATA-USB", 14074000) == 'C' && RigControl.ModeCode("LSB", 0) == '1' && RigControl.ModeCode("RTTY", 0) == '6', "CAT-Modecodes");

            // --- Gerätesteuerung über den LiveController (Simulation, Speicherbetrieb -> MA, FA, MD)
            var sim = new SimulatedRadio();
            var liveLog = new List<string>();
            var live = new LiveController(() => sim, s => { lock (liveLog) liveLog.Add(s); });
            var rig = new RigControl(() => live);
            var gotStatus = new ManualResetEventSlim();
            live.StatusChanged += st => { rig.OnStatus(st); gotStatus.Set(); };
            bool? verified = null; string verifiedWant = "";
            var gotVerify = new ManualResetEventSlim();
            live.Verified += (want, diff, okV) => { verified = okV; verifiedWant = want; gotVerify.Set(); };
            live.Start();
            try
            {
                Check(gotStatus.Wait(5000), "Live-Status kommt");
                Check(rig.LastStatus != null && rig.LastStatus.State == '1', "Simulation startet im Speicherbetrieb");
                Check(rig.Tune(p1.DialHz, p1.RigMode, "Test"), "Tune angenommen");
                var until = DateTime.Now.AddSeconds(5);
                while (DateTime.Now < until && !(sim.SimVfo && sim.SimFrequencyHz == 14074000 && sim.SimMode == 'C')) Thread.Sleep(50);
                Check(sim.SimVfo && sim.SimFrequencyHz == 14074000 && sim.SimMode == 'C', "Gerät auf 14,074 MHz DATA-USB");
                lock (sim.WrittenCommands)
                {
                    int iMa = sim.WrittenCommands.IndexOf("MA;"), iFa = sim.WrittenCommands.IndexOf("FA014074000;"), iMd = sim.WrittenCommands.IndexOf("MD0C;");
                    Check(iMa >= 0 && iMd == iMa + 1 && iFa == iMd + 1, "MA, MD, FA direkt hintereinander gesendet (Mode vor Frequenz)");
                }
                Check(!sim.WrittenCommands.Exists(x => x.StartsWith("VM") || x.StartsWith("MW") || x.StartsWith("AM")), "kein Speicher-Schreibbefehl");

                // zentrale Sendesperre: TX1/TX2/MX1 erreichen das Gerät nie, Empfang (TX0/MX0) und Abfragen schon
                int blockedBefore = TxGuard.BlockedCount;
                Check(TxGuard.Filter("TX1;") == "" && TxGuard.Filter("TX2;") == "" && TxGuard.Filter("MX1;") == "", "Sendebefehle werden verworfen");
                Check(TxGuard.Filter("TX0;") == "TX0;" && TxGuard.Filter("MX0;") == "MX0;" && TxGuard.Filter("TX;") == "TX;", "Empfang und Abfrage gehen durch");
                Check(TxGuard.Filter("FA014074000;TX1;MD0C;") == "FA014074000;MD0C;", "Sendebefehl aus Befehlskette entfernt");
                Check(TxGuard.Filter("FA014074000;") == "FA014074000;", "normale Befehle unverändert");
                sim.Send("TX1;");
                lock (sim.WrittenCommands) Check(!sim.WrittenCommands.Exists(x => x.StartsWith("TX1") || x.StartsWith("TX2") || x.StartsWith("MX1")), "kein Sendebefehl am Gerät angekommen");
                Check(TxGuard.BlockedCount - blockedBefore == 5, "jeder gesperrte Sendebefehl gezählt");
                Check(gotVerify.Wait(3000) && verified == true && verifiedWant == "FA014074000;MD0C;", "Rücklesen bestätigt Frequenz und Mode");

                // CW-U -> USB: das Gerät verschiebt beim Moduswechsel um 700 Hz; die Frequenz muss trotzdem exakt stimmen
                foreach (var step in new[] { Tuple.Create(14025000L, "CW-U", '3'), Tuple.Create(14257000L, "USB", '2') })
                {
                    gotVerify.Reset(); verified = null;
                    Check(rig.Tune(step.Item1, step.Item2, "Test"), "Tune " + step.Item2 + " angenommen");
                    Check(gotVerify.Wait(3000) && verified == true, "Rücklesen bestätigt " + step.Item2 + " (" + verifiedWant + ")");
                    Check(sim.SimFrequencyHz == step.Item1 && sim.SimMode == step.Item3, "Gerät exakt auf " + step.Item1 + " Hz " + step.Item2 + " (ist " + sim.SimFrequencyHz + ")");
                }

                // Schnelles Abstimmen (Mausrad, −/+): Schritte werden zusammengefasst, nur FA, ohne Rücklesen
                until = DateTime.Now.AddSeconds(3);
                while (DateTime.Now < until && !(rig.LastStatus != null && rig.LastStatus.State == '0' && rig.LastStatus.FrequencyHz == 14257000)) Thread.Sleep(50);
                gotVerify.Reset(); verified = null;
                int sentBefore; lock (sim.WrittenCommands) sentBefore = sim.WrittenCommands.Count;
                Check(rig.SetFrequencyQuick(14257100) && rig.SetFrequencyQuick(14257200) && rig.StepFrequency(100), "schnelles Abstimmen angenommen");
                Check(rig.DisplayFrequencyHz == 14257300, "Anzeige zeigt sofort das Ziel");
                until = DateTime.Now.AddSeconds(3);
                while (DateTime.Now < until && sim.SimFrequencyHz != 14257300) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(20); }
                Check(sim.SimFrequencyHz == 14257300 && sim.SimMode == '2', "Gerät auf 14,2573 MHz, Betriebsart unverändert");
                lock (sim.WrittenCommands)
                {
                    var newCmds = sim.WrittenCommands.Skip(sentBefore).ToList();
                    Check(newCmds.Count(x => x.StartsWith("FA")) == 1 && !newCmds.Exists(x => x.StartsWith("MD") || x.StartsWith("MA")), "nur ein FA gesendet (" + string.Join(" ", newCmds) + ")");
                }
                Check(!gotVerify.Wait(400), "kein Rücklesen beim schnellen Abstimmen");
                Check(!rig.SetFrequencyQuick(60000000), "Frequenz außerhalb des Empfangsbereichs abgelehnt");

                // Regler beim Ziehen: Werte gehen sofort raus, Zwischenwerte zusammengefasst, ohne Protokoll; Loslassen protokolliert einmal
                var af = LiveFuncs.ByKey("AF");
                int logBefore; lock (liveLog) logBefore = liveLog.Count;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var v in new[] { 50, 60, 70, 80 }) live.SetLive(af, v.ToString());
                Func<bool> afArrived = () => { lock (sim.WrittenCommands) return sim.WrittenCommands.LastOrDefault(x => x.StartsWith("AG0")) == "AG0080;"; };
                while (sw.ElapsedMilliseconds < 2000 && !afArrived()) Thread.Sleep(10);
                Check(afArrived() && sw.ElapsedMilliseconds < 700, "Regler wirkt beim Ziehen sofort (" + sw.ElapsedMilliseconds + " ms)");
                lock (sim.WrittenCommands) Check(sim.WrittenCommands.Count(x => x.StartsWith("AG0")) <= 3, "Zwischenwerte zusammengefasst");
                lock (liveLog) Check(!liveLog.Skip(logBefore).Any(x => x.Contains("AF GAIN")), "kein Protokolleintrag beim Ziehen");
                live.Set(af, "90");
                until = DateTime.Now.AddSeconds(2);
                while (DateTime.Now < until && !liveLog.ToArray().Skip(logBefore).Any(x => x.Contains("AF GAIN"))) Thread.Sleep(20);
                lock (liveLog) Check(liveLog.Skip(logBefore).Count(x => x.Contains("AF GAIN")) == 1, "Loslassen: ein Protokolleintrag");
            }
            finally { live.Stop(); }
            Check(!rig.Tune(14074000, "USB"), "ohne Live-Betrieb wird nicht gesendet");

            // --- Nach Stop/Start keine alten Befehle aus der vorigen Sitzung
            int before; long freqBefore = sim.SimFrequencyHz;
            lock (sim.WrittenCommands) before = sim.WrittenCommands.Count;
            live.Enqueue("FA007000000;", "alt");
            gotStatus.Reset();
            live.Start();
            try
            {
                Check(gotStatus.Wait(5000), "Live-Status nach Neustart");
                Thread.Sleep(400);
                lock (sim.WrittenCommands) Check(sim.WrittenCommands.Count == before && sim.SimFrequencyHz == freqBefore, "kein alter Befehl nach Neustart gesendet");
            }
            finally { live.Stop(); }

            // --- Cluster-Anmeldung gegen lokalen Test-Server
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string? receivedCall = null;
            var server = new Thread(() =>
            {
                try
                {
                    using (var cl = listener.AcceptTcpClient())
                    using (var ns = cl.GetStream())
                    {
                        // Telnet-Aushandlung + Login-Aufforderung ohne Zeilenende
                        ns.Write(new byte[] { 255, 251, 1, 255, 253, 24 }, 0, 6);
                        var hello = Encoding.ASCII.GetBytes("Welcome to the test cluster\r\nPlease enter your call: ");
                        ns.Write(hello, 0, hello.Length);
                        var sr = new StreamReader(ns, Encoding.ASCII);
                        ns.ReadTimeout = 5000;
                        string? line;
                        do { line = ReadLineSkippingIac(ns); } while (line != null && line.Length == 0);
                        receivedCall = line;
                        var spot = Encoding.ASCII.GetBytes("DX de DL1TST:    14025.0  ZL2ABC       CW 25 WPM                     2210Z\r\n");
                        ns.Write(spot, 0, spot.Length);
                        Thread.Sleep(800);
                    }
                }
                catch { }
            }) { IsBackground = true };
            server.Start();
            var client = new DxClusterClient();
            DxSpot? got = null;
            var spotEvent = new ManualResetEventSlim();
            client.Spot += s => { got = s; spotEvent.Set(); };
            client.Start("127.0.0.1", port, "dl0tst");
            Check(spotEvent.Wait(8000), "Spot vom Test-Cluster empfangen");
            client.Stop();
            listener.Stop();
            Check(receivedCall == "DL0TST", "Anmeldung mit Rufzeichen (" + receivedCall + ")");
            Check(got != null && got.Call == "ZL2ABC" && got.Mode == "CW", "Spot korrekt zerlegt");
            // --- Schnelles Neuverbinden: die alte Sitzung darf der neuen nichts mehr melden oder überschreiben
            var srvA = new TcpListener(IPAddress.Loopback, 0); srvA.Start();
            var srvB = new TcpListener(IPAddress.Loopback, 0); srvB.Start();
            var aLoggedIn = new ManualResetEventSlim();
            var releaseA = new ManualResetEventSlim();
            string? bCommand = null;
            var bGotCommand = new ManualResetEventSlim();
            new Thread(() =>
            {
                try
                {
                    using (var cl = srvA.AcceptTcpClient())
                    using (var ns = cl.GetStream())
                    {
                        ns.ReadTimeout = 5000;
                        var p = Encoding.ASCII.GetBytes("login: "); ns.Write(p, 0, p.Length);
                        ReadLineSkippingIac(ns); aLoggedIn.Set();
                        releaseA.Wait(5000);
                        // spätes Echo der alten Verbindung – muss ignoriert werden
                        var sp = Encoding.ASCII.GetBytes("DX de OLD1:    14025.0  OLD1AA       CW                            2210Z\r\n");
                        try { ns.Write(sp, 0, sp.Length); } catch { }
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
            new Thread(() =>
            {
                try
                {
                    using (var cl = srvB.AcceptTcpClient())
                    using (var ns = cl.GetStream())
                    {
                        ns.ReadTimeout = 5000;
                        var p = Encoding.ASCII.GetBytes("login: "); ns.Write(p, 0, p.Length);
                        ReadLineSkippingIac(ns);
                        bCommand = ReadLineSkippingIac(ns); bGotCommand.Set();
                        Thread.Sleep(1500);
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
            var c2 = new DxClusterClient();
            var calls = new System.Collections.Concurrent.ConcurrentBag<string>();
            bool lastOk = false; string lastText = "";
            var connectedB = new ManualResetEventSlim();
            int portB = ((IPEndPoint)srvB.LocalEndpoint).Port;
            c2.Spot += s => calls.Add(s.Call);
            c2.State += (okS, text) => { lastOk = okS; lastText = text; if (okS && text.Contains(":" + portB)) connectedB.Set(); };
            c2.Start("127.0.0.1", ((IPEndPoint)srvA.LocalEndpoint).Port, "dl0tst");
            Check(aLoggedIn.Wait(8000), "erste Verbindung angemeldet");
            c2.Start("127.0.0.1", portB, "dl0tst");   // sofort neu verbinden
            releaseA.Set();
            Check(connectedB.Wait(8000), "zweite Verbindung steht");
            Thread.Sleep(300);
            Check(c2.Send("sh/dx 5") && bGotCommand.Wait(3000) && bCommand == "sh/dx 5", "Befehl geht an die neue Verbindung");
            Thread.Sleep(300);
            Check(lastOk && lastText.Contains(":" + portB), "Status bleibt „verbunden“ (kein „Getrennt“ der alten Sitzung): " + lastText);
            Check(!System.Linq.Enumerable.Contains(calls, "OLD1AA"), "Meldungen der alten Verbindung werden ignoriert");
            c2.Stop(); srvA.Stop(); srvB.Stop();

            Check(DxClusterClient.TryParseAddress("dxc.ve7cc.net:23", out var h, out var pt) && h == "dxc.ve7cc.net" && pt == 23, "Adresse host:port");
            Check(!DxClusterClient.TryParseAddress("http://x y z", out _, out _), "ungültige Adresse");
            Check(DxClusterClient.IsValidCall("DG1MLK") && DxClusterClient.IsValidCall("dl1abc/p") && !DxClusterClient.IsValidCall("HALLO"), "Rufzeichen-Prüfung");

            // Ausbreitungsschätzung: Mittag in Europa, SFI 120 – 20 m nach New York trägt, 10 m nachts nicht, 40 m mittags auf 1000 km gedämpft
            double sfi0 = Propagation.Sfi, kp0 = Propagation.Kp; Propagation.Sfi = 120; Propagation.Kp = 2;
            var noon = new DateTime(2026, 12, 13, 14, 0, 0, DateTimeKind.Utc); var midnight = new DateTime(2026, 12, 13, 1, 0, 0, DateTimeKind.Utc);
            int p20 = Propagation.Score(14.1, 50.1, 8.7, 40.7, -74.0, noon), p10n = Propagation.Score(28.2, 50.1, 8.7, 40.7, -74.0, midnight);
            int p40d = Propagation.Score(7.0, 50.1, 8.7, 48.9, 2.3, new DateTime(2026, 6, 21, 12, 0, 0, DateTimeKind.Utc)), pLocal = Propagation.Score(6.0, 50.1, 8.7, 50.2, 8.8, noon);
            Propagation.Sfi = sfi0; Propagation.Kp = kp0;
            Check(p20 >= 3 && p10n == 0 && p40d <= 2 && pLocal == 4, "Ausbreitung 20 m Tag " + p20 + ", 10 m Nacht " + p10n + ", 40 m Mittag " + p40d + ", Bodenwelle " + pLocal);
            log.WriteLine("Ausbreitung (Schätzung): 20 m Tag " + p20 + ", 10 m Nacht " + p10n + ", 40 m Sommermittag " + p40d + ", Bodenwelle " + pLocal);
            log.WriteLine("DX-Cluster geprüft: " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static string? ReadLineSkippingIac(NetworkStream ns)
        {
            var sb = new StringBuilder();
            int state = 0;
            while (true)
            {
                int b = ns.ReadByte();
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                if (state == 1) { state = b >= 251 && b <= 254 ? 2 : 0; continue; }
                if (state == 2) { state = 0; continue; }
                if (b == 255) { state = 1; continue; }
                if (b == '\n') return sb.ToString().TrimEnd('\r');
                sb.Append((char)b);
            }
        }
    }
}
