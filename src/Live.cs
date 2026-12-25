using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Ft991aBackup
{
    public enum LiveKind { Choice, Level, Fixed }

    /// <summary>Eine Funktion des Funktionsmenüs (Taste F(M-LIST)), die per CAT gelesen und gesetzt wird.</summary>
    public sealed class LiveFunc
    {
        public string Key, Label, Hint, Group;
        /// <summary>Lesebefehl ohne ';', z. B. "PC" oder "GT0".</summary>
        public string ReadCmd;
        /// <summary>Präfix der Antwort und des Set-Befehls, z. B. "PC" oder "AC00".</summary>
        public string Prefix;
        public LiveKind Kind;
        /// <summary>Auswahl: Wert → Anzeige.</summary>
        public string[][] Options;
        public int Min, Max, Digits;
        /// <summary>Schrittweite für Regler und Mausrad (IF-Shift: 20 Hz).</summary>
        public int Step = 1;
        /// <summary>Mit Vorzeichen senden (IF-Shift: IS0+0120;).</summary>
        public bool Signed;
        /// <summary>Wert vor dem Senden auf eine gültige Stufe bringen (Bandbreite je Betriebsart).</summary>
        public Func<int, int> Clamp;
        public Func<int, string> Format;
        /// <summary>Gelesenen Wert vereinheitlichen (z. B. AGC AUTO-FAST → AUTO).</summary>
        public Func<string, string> Normalize;
        /// <summary>Wert, den die Simulation anfangs liefert.</summary>
        public string SimDefault;

        public string Display(string value)
        {
            if (value == null) return "…";
            if (value == "?") return "–";
            if (Kind == LiveKind.Choice)
            {
                var o = Options.FirstOrDefault(x => x[0] == value);
                return o != null ? o[1] : value;
            }
            int v;
            if (int.TryParse(value.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                return Format != null ? Format(v) : v.ToString(CultureInfo.InvariantCulture);
            return value;
        }

        public string SetCommand(string value)
        {
            if (Kind == LiveKind.Level)
            {
                int v = Math.Max(Min, Math.Min(Max, int.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)));
                if (Step > 1) v = (int)Math.Round(v / (double)Step) * Step;
                if (Clamp != null) v = Clamp(v);
                string digits = Math.Abs(v).ToString(new string('0', Digits), CultureInfo.InvariantCulture);
                value = Signed ? (v < 0 ? "-" : "+") + digits : v.ToString(new string('0', Digits), CultureInfo.InvariantCulture);
            }
            return Prefix + value + ";";
        }

        public bool IsOn(string value)
        {
            if (Kind != LiveKind.Choice || value == null) return false;
            var o = Options.FirstOrDefault(x => x[0] == value);
            return o != null && o[1] != "OFF" && o[1] != "AUS" && Options.Length <= 2;
        }
    }

    public static class LiveFuncs
    {
        public static readonly string[] Tones =
        {
            "67,0", "69,3", "71,9", "74,4", "77,0", "79,7", "82,5", "85,4", "88,5", "91,5", "94,8", "97,4", "100,0", "103,5", "107,2",
            "110,9", "114,8", "118,8", "123,0", "127,3", "131,8", "136,5", "141,3", "146,2", "151,4", "156,7", "159,8", "162,2", "165,5",
            "167,9", "171,3", "173,8", "177,3", "179,9", "183,5", "186,2", "189,9", "192,8", "196,6", "199,5", "203,5", "206,5", "210,7",
            "218,1", "225,7", "229,1", "233,6", "241,8", "250,3", "254,1"
        };

        private static string[][] OnOff(string off, string on) { return new[] { new[] { off, "OFF" }, new[] { on, "ON" } }; }

        private static LiveFunc Toggle(string group, string key, string label, string hint, string cmd, string off = "0", string on = "1", string prefix = null)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = prefix ?? cmd, Kind = LiveKind.Choice, Options = OnOff(off, on), SimDefault = off };
        }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int min, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = min, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        public const string GSend = "Senden", GRx = "Empfang und Filter", GFm = "FM, Relais und Anzeige", GCw = "CW";

        /// <summary>Funktionen des aktiven Geräts (RigProfiles.Current); beim FT-991A genau die Liste unten.</summary>
        public static List<LiveFunc> All { get { return RigProfiles.Current.LiveFuncs; } }

        /// <summary>Alle Funktionen des FT-991A; Befehle laut FT-991A CAT Operation Reference Manual.</summary>
        public static readonly List<LiveFunc> Ft991a = new List<LiveFunc>
        {
            Level(GSend, "PWR", "RF PWR", "Sendeleistung", "PC", 5, 100, 3, v => v + " W", 50),
            Level(GSend, "MICG", "MIC GAIN", "Mikrofonverstärkung", "MG", 0, 100, 3, null, 30),
            // Handbuch: 1 = OFF, 2 = ON – das Gerät antwortet und erwartet aber 0 = OFF, 1 = ON (bekannter Fehler im CAT-Handbuch)
            Toggle(GSend, "PROC", "PROC", "Sprachprozessor", "PR0"),
            Toggle(GSend, "MICEQ", "MIC-EQ", "Mikrofon-Equalizer", "PR1"),
            Toggle(GSend, "VOX", "VOX", "Sprachsteuerung", "VX"),
            Toggle(GSend, "MONI", "MONI", "Mithören", "ML0", "000", "001"),
            Level(GSend, "MONIL", "MONI-Pegel", "Mithörlautstärke", "ML1", 0, 100, 3, null, 50),

            // AF GAIN = Lautstärke (Knopf AF am Gerät), CAT AG0 000–255; angezeigt in Prozent
            Level(GRx, "AF", "AF GAIN", "Lautstärke", "AG0", 0, 255, 3, v => (int)Math.Round(v * 100.0 / 255) + " %", 80),
            Choice(GRx, "AGC", "AGC", "Regelzeit", "GT0",
                new[] { new[] { "4", "AUTO" }, new[] { "1", "FAST" }, new[] { "2", "MID" }, new[] { "3", "SLOW" }, new[] { "0", "OFF" } }, "4"),
            Toggle(GRx, "DNR", "DNR", "Rauschminderung", "NR0"),
            Level(GRx, "DNRL", "DNR-Stufe", "1–15", "RL0", 1, 15, 2, null, 5),
            Toggle(GRx, "DNF", "DNF", "Auto-Notch", "BC0"),
            Toggle(GRx, "NB", "NB", "Störaustaster", "NB0"),
            Level(GRx, "NBL", "NB-Stufe", "0–10", "NL0", 0, 10, 3, null, 5),
            Toggle(GRx, "NOTCH", "NOTCH", "manueller Notch", "BP00", "000", "001"),
            Toggle(GRx, "CONT", "CONT", "Contour", "CO00", "0000", "0001"),
            Toggle(GRx, "APF", "APF", "Audio-Peak-Filter (CW)", "CO02", "0000", "0001"),
            Toggle(GRx, "NAR", "NAR", "schmales Filter", "NA0"),
            new LiveFunc { Group = GRx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                Min = 0, Max = 21, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "00" },
            new LiveFunc { Group = GRx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                Min = -1200, Max = 1200, Digits = 4, Step = 20, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
            Choice(GRx, "AMP", "IPO / AMP", "Vorverstärker", "PA0", new[] { new[] { "0", "IPO" }, new[] { "1", "AMP1" }, new[] { "2", "AMP2" } }, "1"),
            Toggle(GRx, "ATT", "ATT", "Abschwächer", "RA0"),

            Level(GFm, "SQL", "SQL", "Rauschsperre", "SQ0", 0, 100, 3, null, 20),
            Choice(GFm, "TONE", "TONE / DCS", "Ton-Modus", "CT0",
                new[] { new[] { "0", "OFF" }, new[] { "2", "ENC" }, new[] { "1", "TSQ" }, new[] { "4", "DCS-ENC" }, new[] { "3", "DCS" } }, "2"),
            Choice(GFm, "TFREQ", "Tonfrequenz", "CTCSS", "CN00",
                Tones.Select((t, i) => new[] { i.ToString("000", CultureInfo.InvariantCulture), t + " Hz" }).ToArray(), "008"),
            Choice(GFm, "RPT", "Ablage", "nur FM", "OS0", new[] { new[] { "0", "SIMP" }, new[] { "1", "+" }, new[] { "2", "−" } }, "0"),
            Choice(GFm, "METER", "METER", "Anzeige", "MS",
                new[] { new[] { "3", "SWR" }, new[] { "2", "PO" }, new[] { "1", "ALC" }, new[] { "0", "COMP" }, new[] { "4", "ID" }, new[] { "5", "VDD" } }, "3"),
            new LiveFunc { Group = GFm, Key = "TUNER", Label = "TUNER", Hint = L.T("Antennentuner"), ReadCmd = "AC", Prefix = "AC00", Kind = LiveKind.Choice, Options = OnOff("0", "1"), SimDefault = "0" },
            new LiveFunc { Group = GFm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – im Programm gesperrt"), Kind = LiveKind.Fixed },

            Toggle(GCw, "KEYER", "KEYER", "Elbug", "KR"),
            Toggle(GCw, "BKIN", "BK-IN", "Break-in", "BI"),
            Level(GCw, "SPEED", "SPEED", "Tempo", "KS", 4, 60, 3, v => v + " WPM", 20),
            Level(GCw, "PITCH", "PITCH", "Tonhöhe", "KP", 0, 75, 2, v => (300 + v * 10) + " Hz", 40),
        };

        static LiveFuncs()
        {
            // AGC: gelesen werden auch AUTO-FAST/-MID/-SLOW (4–6)
            Ft991a.First(f => f.Key == "AGC").Normalize = v => v == "5" || v == "6" ? "4" : v;
        }

        public static LiveFunc ByKey(string key) { return All.FirstOrDefault(f => f.Key == key); }
    }

    /// <summary>
    /// Hält im Live-Betrieb die CAT-Verbindung offen: liest regelmäßig Zustand und Funktionen und führt Befehle aus der Warteschlange aus.
    /// </summary>
    public sealed class LiveController
    {
        private readonly Func<ICatTransport> open;
        private readonly Action<string> log;
        private readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
        private readonly Dictionary<string, DateTime> holdUntil = new Dictionary<string, DateTime>();
        /// <summary>Neueste Reglerwerte beim Ziehen (je Funktion nur der letzte) – gehen vor der Warteschlange raus.</summary>
        private readonly Dictionary<string, string> liveLatest = new Dictionary<string, string>();
        /// <summary>Weckt die Leseschleife, sobald etwas zu senden ist (statt bis zu 120 ms zu warten).</summary>
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private Thread thread;
        private volatile bool stop;
        private int next;

        public event Action<RadioStatus> StatusChanged;
        public event Action<string, string> ValueChanged;
        public event Action<bool, string> StateChanged;
        /// <summary>Gerät ein (true) oder aus bzw. stumm (false). Aus dem CAT-Thread.</summary>
        public event Action<bool> PowerChanged;

        /// <summary>Letzter bekannter Zustand: true = Gerät antwortet, false = aus oder stumm, null = noch unbekannt.</summary>
        public bool? RadioOn { get; private set; }
        private volatile bool powerOnRequested, powerOffRequested;

        /// <summary>Gerät einschalten (Weckzeichen und Einschaltbefehl des Geräts). Geht nur, solange der Live-Betrieb den Port hält.</summary>
        public void RequestPowerOn() { if (!Running) return; powerOnRequested = true; wake.Set(); }

        /// <summary>Gerät ausschalten.</summary>
        public void RequestPowerOff() { if (!Running) return; powerOffRequested = true; wake.Set(); }

        private void SetPower(bool on)
        {
            if (RadioOn == on) return;
            RadioOn = on;
            var h = PowerChanged; if (h != null) h(on);
        }

        /// <summary>Kurz prüfen, ob das Gerät antwortet, und dann wie beim Start verbinden (Auto-Information aus).</summary>
        private static bool TryConnect(Ft991a radio)
        {
            if (radio.QueryFast("ID;", "ID") == null) return false;
            try { radio.Connect(); return true; }
            catch (System.IO.IOException) { return false; }
        }

        public bool Running { get { return thread != null && thread.IsAlive; } }

        public LiveController(Func<ICatTransport> opener, Action<string> logger)
        {
            open = opener;
            log = logger;
        }

        public void Start()
        {
            if (Running) return;
            stop = false;
            ClearQueue(); // Befehle aus einer früheren Sitzung nicht nachträglich senden
            thread = new Thread(Loop) { IsBackground = true, Name = "CAT-Live" };
            thread.Start();
        }

        /// <summary>Beendet den Live-Betrieb und gibt den COM-Port frei (wartet bis zu 3 s).</summary>
        public void Stop()
        {
            stop = true;
            var t = thread;
            if (t != null && t.IsAlive) t.Join(3000);
            thread = null;
        }

        /// <summary>
        /// Wert beim Ziehen eines Reglers sofort ans Gerät (ohne Protokoll und Rücklesen). Zwischenwerte werden zusammengefasst:
        /// gesendet wird jeweils der neueste. Beim Loslassen folgt Set() mit Protokolleintrag.
        /// </summary>
        public void SetLive(LiveFunc f, string value)
        {
            if (!Running) return;
            lock (holdUntil) holdUntil[f.Key] = DateTime.Now.AddMilliseconds(1500);
            lock (liveLatest) liveLatest[f.Key] = f.SetCommand(value);
            wake.Set();
        }

        public void Set(LiveFunc f, string value)
        {
            lock (liveLatest) liveLatest.Remove(f.Key);
            lock (holdUntil) holdUntil[f.Key] = DateTime.Now.AddMilliseconds(1500);
            Enqueue(f.SetCommand(value), f.Label + " → " + f.Display(value));
            var h = ValueChanged; if (h != null) h(f.Key, value);
        }

        /// <summary>
        /// Beliebigen Set-Befehl senden (z. B. MC010;). Mehrere Befehle („MA;FA…;MD0C;“) gehen als Einheit
        /// ohne Unterbrechung hintereinander raus; nach FA/MD0 wird zurückgelesen.
        /// </summary>
        /// <summary>Text-Präfix für Enqueue: nicht protokollieren und nicht zurücklesen (schnelles Abstimmen mit dem Mausrad).</summary>
        public const string Quiet = "\u0002";

        public void Enqueue(string command, string text)
        {
            if (!Running) return; // nichts für eine spätere Sitzung aufheben
            commands.Enqueue(command + "\u0001" + text);
            wake.Set();
        }

        /// <summary>Ergebnis einer Abstimmung nach dem Rücklesen: (gesendet, Abweichungen, ok). Aus dem CAT-Thread.</summary>
        public event Action<string, string, bool> Verified;

        private void ClearQueue()
        {
            lock (liveLatest) liveLatest.Clear();
            string dummy;
            while (commands.TryDequeue(out dummy)) { }
        }

        /// <summary>Nach FA/MD0 die Werte vom Gerät zurücklesen und vergleichen.</summary>
        private void Verify(Ft991a radio, string[] sent)
        {
            string fa = sent.LastOrDefault(x => x.StartsWith("FA") && x.Length == 11);
            string md = sent.LastOrDefault(x => x.StartsWith("MD0") && x.Length == 4);
            if (fa == null && md == null) return;
            Thread.Sleep(150); // dem Gerät Zeit zum Umschalten geben
            var wrong = new List<string>();
            if (fa != null)
            {
                string a = radio.QueryFast("FA;", "FA");
                if (a == null || a.TrimEnd(';') != fa) wrong.Add((a ?? "–") + " ≠ " + fa + ";");
            }
            if (md != null)
            {
                string a = radio.QueryFast("MD0;", "MD0");
                if (a == null || a.TrimEnd(';') != md) wrong.Add((a ?? "–") + " ≠ " + md + ";");
            }
            string want = string.Join(";", new[] { fa, md }.Where(x => x != null)) + ";";
            if (wrong.Count == 0) log("✓ " + L.T("Gerät bestätigt") + "   (" + want + ")");
            else log("⚠ " + L.T("Gerät meldet andere Werte") + ": " + string.Join(", ", wrong));
            var h = Verified; if (h != null) h(want, string.Join(", ", wrong), wrong.Count == 0);
        }

        /// <summary>RMn; lesen, Antwort RMnNNN; → 0–255, sonst -1.</summary>
        private static int ReadMeter(Ft991a radio, string cmd)
        {
            string a = radio.QueryFast(cmd + ";", cmd);
            int v;
            return a != null && a.Length >= cmd.Length + 3 && int.TryParse(a.Substring(cmd.Length, 3), out v) ? v : -1;
        }

        /// <summary>Reglerwerte beim Ziehen und Befehle aus der Warteschlange senden.</summary>
        private void Drain(Ft991a radio)
        {
            List<string> live = null;
            lock (liveLatest) { if (liveLatest.Count > 0) { live = liveLatest.Values.ToList(); liveLatest.Clear(); } }
            if (live != null) foreach (var cmd in live) radio.SendCommand(cmd);
            string item;
            while (commands.TryDequeue(out item))
            {
                var parts = item.Split('\u0001');
                var sent = parts[0].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var cmd in sent) radio.SendCommand(cmd + ";");
                if (parts[1].StartsWith(Quiet, StringComparison.Ordinal)) continue;
                log("→ " + parts[1] + "   (" + parts[0] + ")");
                Verify(radio, sent);
            }
        }

        /// <summary>Fehler, wie sie ein verschwundener USB-COM-Port auslöst.</summary>
        private static bool IsPortGone(Exception ex)
        {
            return ex is System.IO.IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException || ex is TimeoutException;
        }

        /// <summary>
        /// Gerät aus und COM-Port verschwunden (manche Icom-/Kenwood-Geräte nehmen ihn beim Aus-/Einschalten mit): Port freigeben und
        /// neu öffnen, sobald er wieder da ist. null = noch nicht da.
        /// </summary>
        private Ft991a Reopen(Ft991a old)
        {
            if (old != null) try { old.Dispose(); } catch { }
            wake.WaitOne(1500);
            if (stop) return null;
            try { return new Ft991a(open(), s => { }); }
            catch (Exception ex) { if (!IsPortGone(ex)) throw; return null; }
        }

        private void Loop()
        {
            Ft991a radio = null;
            try
            {
                radio = new Ft991a(open(), s => { });
                RadioOn = null;
                bool connected = TryConnect(radio), offSent = false;
                int misses = 0;
                if (connected) { SetPower(true); Raise(true, "Live"); log(L.T("Live-Betrieb gestartet – Werte werden laufend vom Gerät gelesen.")); }
                else
                {
                    SetPower(false); Raise(false, "Gerät aus");
                    log(L.T("Das Gerät antwortet nicht – vermutlich ausgeschaltet. Mit ⏻ oben rechts lässt es sich einschalten."));
                }
                var pcFunc = LiveFuncs.ByKey("PWR");
                int lastPower = -1;
                while (!stop)
                {
                    try
                    {
                    if (radio == null && (radio = Reopen(null)) == null) continue;
                    if (powerOffRequested)
                    {
                        powerOffRequested = false;
                        offSent = true; connected = false;
                        radio.PowerOff();
                        log("→ " + L.T("Gerät ausschalten") + "   (" + RigProfiles.Current.PowerCommandText(false) + ")");
                        SetPower(false); Raise(false, "Gerät aus");
                    }
                    if (powerOnRequested)
                    {
                        powerOnRequested = false;
                        log("→ " + L.T("Gerät einschalten") + "   (" + RigProfiles.Current.PowerCommandText(true) + ")");
                        radio.PowerOn();
                        offSent = false;
                    }
                    if (!connected)
                    {
                        // ausgeschaltet oder stumm: Befehle verwerfen, ab und zu nachsehen, ob es wieder antwortet
                        ClearQueue();
                        connected = TryConnect(radio);
                        if (!connected) { wake.WaitOne(1500); continue; }
                        misses = 0; offSent = false;
                        SetPower(true); Raise(true, "Live");
                        log(L.T("Gerät antwortet wieder – Live-Betrieb läuft."));
                    }
                    Drain(radio);

                    var st = radio.ReadIf();
                    if (!st.Valid)
                    {
                        // nach drei Fehlversuchen gilt das Gerät als aus (auch am Gerät selbst ausgeschaltet)
                        if (++misses >= 3) { connected = false; SetPower(false); }
                        Raise(false, offSent || misses >= 3 ? "Gerät aus" : "keine Antwort");
                        Thread.Sleep(500); continue;
                    }
                    misses = 0;
                    if (!liveOk) Raise(true, "Live"); // nach kurzer Funkstille wieder grün
                    Drain(radio); // Regler beim Ziehen nicht auf die Statusabfrage warten lassen
                    string sm = radio.QueryFast("SM0;", "SM0");
                    int smv;
                    if (sm != null && sm.Length >= 7 && int.TryParse(sm.Substring(3, 3), out smv)) st.SMeter = smv;
                    // Messinstrument: Ausgangsleistung immer, SWR nur beim Senden (beides reine Lesebefehle)
                    st.PoRaw = ReadMeter(radio, "RM5");
                    if (st.PoRaw > 8) { st.SwrRaw = ReadMeter(radio, "RM6"); st.AlcRaw = ReadMeter(radio, "RM4"); }
                    st.PowerW = lastPower;
                    var sh = StatusChanged; if (sh != null) sh(st);

                    // pro Durchlauf drei Funktionen lesen (rundum)
                    var readable = LiveFuncs.All.Where(f => f.Kind != LiveKind.Fixed).ToList();
                    for (int i = 0; i < 3 && !stop && commands.IsEmpty; i++)
                    {
                        Drain(radio);
                        var f = readable[next++ % readable.Count];
                        bool hold;
                        lock (holdUntil) { DateTime until; hold = holdUntil.TryGetValue(f.Key, out until) && until > DateTime.Now; }
                        if (hold) continue;
                        string a = radio.QueryFast(f.ReadCmd + ";", f.Prefix);
                        string v = a == null ? null : a == "?;" ? "?" : a.Substring(f.Prefix.Length).TrimEnd(';');
                        if (v == null) continue;
                        if (f.Normalize != null) v = f.Normalize(v);
                        if (f == pcFunc) { int p; if (int.TryParse(v, out p)) lastPower = p; }
                        var vh = ValueChanged; if (vh != null) vh(f.Key, v);
                    }
                    wake.WaitOne(120); // früher weiter, sobald etwas zu senden ist
                    }
                    catch (Exception ex)
                    {
                        // nur wenn das Gerät gerade aus ist oder startet; sonst endet der Live-Betrieb wie bisher (Kabel gezogen)
                        if (connected || !RigProfiles.Current.PortMayVanish || !IsPortGone(ex)) throw;
                        if (radio != null) try { radio.Dispose(); } catch { }
                        radio = null;
                        SetPower(false); Raise(false, "Gerät aus");
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                log(L.T("Live-Betrieb: COM-Port ist belegt – läuft ein anderes CAT-Programm (WSJT-X, Log)?"));
                Raise(false, "Port belegt");
            }
            catch (Exception ex)
            {
                log(L.T("Live-Betrieb beendet: ") + ex.Message);
                Raise(false, "getrennt");
            }
            finally
            {
                ClearQueue();
                if (radio != null) try { radio.Dispose(); } catch { }
                if (stop) Raise(false, "pausiert");
            }
        }

        private volatile bool liveOk;

        private void Raise(bool ok, string text)
        {
            liveOk = ok;
            var h = StateChanged; if (h != null) h(ok, text);
        }
    }
}
