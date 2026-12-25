using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ft991aBackup
{
    /// <summary>Aktueller Betriebszustand laut IF-Befehl.</summary>
    public class RadioStatus
    {
        public bool Valid;
        public string Channel = "";
        public long FrequencyHz;
        public char Mode = '0';
        /// <summary>IF P7: 0 = VFO, 1 = Speicher, 2 = Memory Tune, 3 = QMB, 5 = PMS.</summary>
        public char State = '0';
        /// <summary>Menü 006 DISPLAY COLOR, -1 = unbekannt.</summary>
        public int DisplayColor = -1;
        /// <summary>S-Meter 0–255 (SM0), -1 = unbekannt.</summary>
        public int SMeter = -1;
        /// <summary>Sendeleistung in W (PC), -1 = unbekannt.</summary>
        public int PowerW = -1;
        /// <summary>Sendeleistungs-Messwert 0–255 (RM5) und SWR-Messwert 0–255 (RM6), -1 = unbekannt. PO         public int PowerW = -1;gt; 0 heißt: Gerät sendet.</summary>
        public int PoRaw = -1, SwrRaw = -1, AlcRaw = -1;

        public string StateText
        {
            get
            {
                switch (State)
                {
                    case '0': return "VFO";
                    case '1': return "MEM";
                    case '2': return "MT";
                    case '3': return "QMB";
                    case '5': return "PMS";
                    default: return "";
                }
            }
        }
    }

    public class MemoryEntry
    {
        public string Channel { get; set; }
        public string Label { get; set; }
        public string Frequency { get; set; }
        public string Mode { get; set; }
        public string Name { get; set; }
        public string Shift { get; set; }
        public string Raw { get; set; }
    }

    /// <summary>Alle Felder eines MT-Datensatzes (Speicherkanal) einzeln, zum Bearbeiten.</summary>
    public class MemoryFields
    {
        public int Channel;
        public long FrequencyHz;
        public int ClarifierHz;
        public bool RxClarifier, TxClarifier;
        public char Mode = '4';
        public char VfoMem = '0';
        public char ToneMode = '0';
        public string Reserved = "00";
        public char Shift = '0';
        public char Fixed = '0';
        public string Name = "";

        /// <summary>Länge zwischen Kanalnummer und Name: 9 Frequenz + 5 Clarifier + 1+1+1+1+1 + 2 + 1 Ablage + 1 fest.</summary>
        public const int FixedLength = 23;

        public static readonly string[] ModeCodes = { "1", "2", "3", "7", "4", "B", "5", "D", "6", "9", "8", "C", "A", "E" };
        public static readonly string[] ModeTexts = { "LSB", "USB", "CW-U", "CW-L", "FM", "FM-N", "AM", "AM-N", "RTTY-LSB", "RTTY-USB", "DATA-LSB", "DATA-USB", "DATA-FM", "C4FM" };
        public static readonly string[] ShiftTexts = { L.T("Simplex"), L.T("+ (plus)"), L.T("− (minus)") };
        public static readonly string[] ToneTexts = { L.T("Aus"), "CTCSS Enc+Dec (TSQ)", L.T("CTCSS Enc (Ton)"), "DCS Enc+Dec", "DCS Enc" };

        private static readonly Regex Rx =
            new Regex(@"^MT(\d{3})(\d{9})([+-])(\d{4})([01])([01])(.)(.)(.)(..)(.)(.)(.{0,12});$");

        public static MemoryFields Parse(string raw)
        {
            if (raw == null) return null;
            Match m = Rx.Match(raw);
            if (!m.Success) return null;
            var f = new MemoryFields();
            f.Channel = int.Parse(m.Groups[1].Value);
            f.FrequencyHz = long.Parse(m.Groups[2].Value);
            f.ClarifierHz = int.Parse(m.Groups[4].Value) * (m.Groups[3].Value == "-" ? -1 : 1);
            f.RxClarifier = m.Groups[5].Value == "1";
            f.TxClarifier = m.Groups[6].Value == "1";
            f.Mode = m.Groups[7].Value[0];
            f.VfoMem = m.Groups[8].Value[0];
            f.ToneMode = m.Groups[9].Value[0];
            f.Reserved = m.Groups[10].Value;
            f.Shift = m.Groups[11].Value[0];
            f.Fixed = m.Groups[12].Value[0];
            f.Name = m.Groups[13].Value.TrimEnd();
            return f;
        }

        /// <summary>Prüft die Felder; liefert null wenn gültig, sonst eine Fehlermeldung.</summary>
        public string Validate()
        {
            if (Channel < 1 || Channel > 117) return L.T("Kanalnummer ungültig");
            if (FrequencyHz < 30000 || FrequencyHz > 470000000) return L.T("Frequenz außerhalb 0,03–470 MHz");
            if (Math.Abs(ClarifierHz) > 9999) return L.T("Clarifier max. ±9999 Hz");
            if (Name.Length > 12) return L.T("Name max. 12 Zeichen");
            foreach (char c in Name)
                if (c < 32 || c > 126 || c == ';') return L.T("Name: nur einfache Zeichen (A–Z, 0–9, Satzzeichen, kein ;)");
            if (Array.IndexOf(ModeCodes, Mode.ToString()) < 0) return L.T("Mode ungültig");
            if (ToneMode < '0' || ToneMode > '4') return L.T("Ton-Modus ungültig");
            if (Shift < '0' || Shift > '2') return L.T("Ablage ungültig");
            return null;
        }

        public string ToRaw()
        {
            return "MT" + Channel.ToString("D3") + FrequencyHz.ToString("D9") +
                   (ClarifierHz < 0 ? "-" : "+") + Math.Abs(ClarifierHz).ToString("D4") +
                   (RxClarifier ? "1" : "0") + (TxClarifier ? "1" : "0") +
                   Mode + VfoMem + ToneMode + Reserved + Shift + Fixed + Name.PadRight(12) + ";";
        }

        public static string ModeText(char code)
        {
            int i = Array.IndexOf(ModeCodes, code.ToString());
            return i < 0 ? "?" + code : ModeTexts[i];
        }

        public static char ModeCode(string text)
        {
            int i = Array.IndexOf(ModeTexts, text);
            if (i >= 0) return ModeCodes[i][0];
            return text != null && text.Length == 2 && text[0] == '?' ? text[1] : '4';
        }

        /// <summary>Sinnvoller Standard-Mode für eine neu eingegebene Frequenz.</summary>
        public static char DefaultMode(long hz)
        {
            if (hz >= 144000000 || (hz >= 29000000 && hz < 29700000)) return '4';
            if (hz < 10000000) return '1';
            return '2';
        }
    }

    public class BackupData
    {
        public string Format { get; set; }
        public int Version { get; set; }
        public string Created { get; set; }
        public string RadioId { get; set; }
        public Dictionary<string, string> Menus { get; set; }
        public List<MemoryEntry> Memories { get; set; }

        public const string FormatName = "FT991A-CAT-Backup";

        /// <summary>JSON wie bisher: Umlaute lesbar, Groß-/Kleinschreibung der Namen beim Lesen egal.</summary>
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public BackupData()
        {
            Format = FormatName;
            Version = 1;
            Menus = new Dictionary<string, string>();
            Memories = new List<MemoryEntry>();
        }

        public void Save(string path)
        {
            var sb = new StringBuilder();
            Func<object, string> ser = o => JsonSerializer.Serialize(o, o == null ? typeof(object) : o.GetType(), JsonOpts);
            sb.Append("{\r\n");
            sb.Append("  \"Format\": ").Append(ser(Format)).Append(",\r\n");
            sb.Append("  \"Version\": ").Append(Version).Append(",\r\n");
            sb.Append("  \"Created\": ").Append(ser(Created)).Append(",\r\n");
            sb.Append("  \"RadioId\": ").Append(ser(RadioId)).Append(",\r\n");
            sb.Append("  \"Menus\": {");
            var keys = Menus.Keys.OrderBy(k => k).ToList();
            for (int i = 0; i < keys.Count; i++)
            {
                sb.Append(i == 0 ? "\r\n" : ",\r\n");
                sb.Append("    ").Append(ser(keys[i])).Append(": ").Append(ser(Menus[keys[i]]));
            }
            sb.Append(keys.Count > 0 ? "\r\n  },\r\n" : "},\r\n");
            sb.Append("  \"Memories\": [");
            for (int i = 0; i < Memories.Count; i++)
            {
                sb.Append(i == 0 ? "\r\n" : ",\r\n");
                sb.Append("    ").Append(ser(Memories[i]));
            }
            sb.Append(Memories.Count > 0 ? "\r\n  ]\r\n" : "]\r\n");
            sb.Append("}\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static BackupData Load(string path)
        {
            var data = JsonSerializer.Deserialize<BackupData>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
            if (data == null || data.Format != FormatName)
                throw new InvalidDataException(L.T("Die Datei ist keine FT-991A-Sicherung dieses Programms."));
            if (data.Menus == null) data.Menus = new Dictionary<string, string>();
            if (data.Memories == null) data.Memories = new List<MemoryEntry>();
            return data;
        }

        /// <summary>Speicherkanäle zusätzlich als CSV (zum Ansehen in Excel).</summary>
        public void SaveMemoriesCsv(string path)
        {
            var sb = new StringBuilder();
            sb.Append(L.T("Kanal;Frequenz (MHz);Mode;Name;Ablage")).Append("\r\n");
            foreach (var m in Memories)
                sb.Append(m.Label).Append(';').Append(m.Frequency).Append(';').Append(m.Mode).Append(';')
                  .Append(m.Name).Append(';').Append(m.Shift).Append("\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
    }

    public class RestoreResult
    {
        public int Written, Unchanged, Failed, Skipped;
    }

    /// <summary>CAT-Kommunikation mit dem Yaesu FT-991A.</summary>
    public sealed class Ft991a : IDisposable
    {
        public const string Ft991aId = "0670";
        public const int MenuFirst = 1, MenuLast = 160;   // nicht vorhandene Nummern antworten mit "?;"
        public const int MemFirst = 1, MemLast = 117;     // 001-099 + PMS P1L..P9U (100-117)

        /// <summary>CAT RATE / CAT TOT / CAT RTS: Schreiben würde die laufende Verbindung abreißen lassen.</summary>
        public static readonly HashSet<string> DefaultSkipMenus = new HashSet<string> { "031", "032", "033" };

        private static readonly Dictionary<char, string> ModeNames = new Dictionary<char, string>
        {
            {'1',"LSB"},{'2',"USB"},{'3',"CW-U"},{'4',"FM"},{'5',"AM"},{'6',"RTTY-LSB"},{'7',"CW-L"},
            {'8',"DATA-LSB"},{'9',"RTTY-USB"},{'A',"DATA-FM"},{'B',"FM-N"},{'C',"DATA-USB"},{'D',"AM-N"},{'E',"C4FM"}
        };

        private static readonly Regex MtRegex =
            new Regex(@"^MT(\d{3})(\d{9})([+-]\d{4})(.)(.)(.)(.)(.)(..)(.)(.)(.{0,12});$", RegexOptions.Compiled);

        private readonly ICatTransport io;
        private readonly Action<string> log;
        private readonly RigProfile profile;
        private string originalAi;
        public string RadioId { get; private set; }
        /// <summary>Übertragungsweg (bei Icom die CivCatBridge – für Sicherung und Wiederherstellung über CI-V).</summary>
        public ICatTransport Transport { get { return io; } }
        public volatile bool CancelRequested;

        /// <summary>
        /// CAT-Sitzung in der Zwischensprache des FT-991A. Bei Icom-Geräten ist transport eine CivCatBridge (CI-V);
        /// profile = Gerät für Meldungen beim Verbinden (Standard: das aktive Gerät).
        /// </summary>
        public Ft991a(ICatTransport transport, Action<string> logger, RigProfile profile = null)
        {
            io = transport;
            log = logger ?? (s => { });
            this.profile = profile ?? (transport is CivCatBridge ? RigProfiles.Current : RigProfiles.Ft991a);
        }

        // ---------------------------------------------------------------- Grundfunktionen

        private string Query(string command, string expectedPrefix)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                io.DiscardInput();
                io.Send(command);
                DateTime end = DateTime.Now.AddMilliseconds(1500);
                while (DateTime.Now < end)
                {
                    string a = io.ReadAnswer(1500);
                    if (a == null) break;
                    if (a == "?;") return "?;";
                    if (a.StartsWith(expectedPrefix)) return a;
                    // unerwartete Antwort (z. B. Auto-Information) ignorieren
                }
            }
            return null;
        }

        private void Write(string command)
        {
            io.DiscardInput();
            io.Send(command);
            if (!io.IsSimulation) Thread.Sleep(40);
        }

        // ---------------------------------------------------------------- Live-Betrieb

        /// <summary>Schnelle Abfrage für den Live-Betrieb: ein Versuch, kurze Wartezeit. Liefert die ganze Antwort, "?;" oder null.</summary>
        public string QueryFast(string command, string expectedPrefix, int timeoutMs = 400)
        {
            io.DiscardInput();
            io.Send(command);
            DateTime end = DateTime.Now.AddMilliseconds(timeoutMs);
            while (DateTime.Now < end)
            {
                string a = io.ReadAnswer(timeoutMs);
                if (a == null) return null;
                if (a == "?;") return a;
                if (a.StartsWith(expectedPrefix)) return a;
            }
            return null;
        }

        /// <summary>Set-Befehl senden (keine Antwort erwartet).</summary>
        public void SendCommand(string command) { Write(command); }

        /// <summary>
        /// Gerät einschalten. Laut CAT-Handbuch (Befehl PS) muss zuerst ein beliebiges Zeichen das ausgeschaltete Gerät wecken,
        /// dann nach mehr als 1 s und vor 2 s „PS1;“ folgen.
        /// </summary>
        public void PowerOn()
        {
            var p = io as ICatPower;
            if (p != null) { p.PowerOn(); return; }
            Write("PS1;"); // Weckzeichen
            if (!io.IsSimulation) Thread.Sleep(1200);
            Write("PS1;");
        }

        /// <summary>Gerät ausschalten (PS0; bzw. der Befehl des Geräts).</summary>
        public void PowerOff()
        {
            var p = io as ICatPower;
            if (p != null) p.PowerOff(); else Write("PS0;");
        }

        /// <summary>Nur IF lesen (schnell).</summary>
        public RadioStatus ReadIf()
        {
            var s = new RadioStatus();
            string a = QueryFast("IF;", "IF");
            var m = a == null ? null : Regex.Match(a, @"^IF(\d{3})(\d{9})([+-]\d{4})([01])([01])(.)(.)(.)(..)(.);$");
            if (m != null && m.Success)
            {
                s.Channel = m.Groups[1].Value;
                s.FrequencyHz = long.Parse(m.Groups[2].Value);
                s.Mode = m.Groups[6].Value[0];
                s.State = m.Groups[7].Value[0];
                s.Valid = true;
            }
            return s;
        }

        /// <summary>Betriebszustand (nur lesend): IF-Antwort und Display-Farbe (Menü 006).</summary>
        public RadioStatus ReadStatus()
        {
            var s = new RadioStatus();
            string a = Query("IF;", "IF");
            var m = a == null ? null : Regex.Match(a, @"^IF(\d{3})(\d{9})([+-]\d{4})([01])([01])(.)(.)(.)(..)(.);$");
            if (m != null && m.Success)
            {
                s.Channel = m.Groups[1].Value;
                s.FrequencyHz = long.Parse(m.Groups[2].Value);
                s.Mode = m.Groups[6].Value[0];
                s.State = m.Groups[7].Value[0];
                s.Valid = true;
            }
            string c = Query("EX006;", "EX006");
            int col;
            if (c != null && c.Length >= 7 && int.TryParse(c.Substring(5, 1), out col)) s.DisplayColor = col;
            return s;
        }

        public void Connect()
        {
            string id = Query("ID;", "ID");
            if (id == null)
                throw new IOException(profile.NoAnswerText);
            RadioId = id.Substring(2, id.Length - 3);
            log(profile.ConnectedLog(RadioId));

            // Auto-Information abschalten, damit keine unaufgeforderten Meldungen dazwischenfunken
            string ai = Query("AI;", "AI");
            originalAi = (ai != null && ai.Length == 4) ? ai : null;
            Write("AI0;");
        }

        public void Dispose()
        {
            try { if (originalAi != null) Write(originalAi); } catch { }
            io.Dispose();
        }

        // ---------------------------------------------------------------- Sicherung

        public BackupData Backup(bool menus, bool memories, Action<int, int> progress)
        {
            var data = new BackupData();
            data.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            data.RadioId = RadioId;
            int total = (menus ? MenuLast - MenuFirst + 1 : 0) + (memories ? MemLast - MemFirst + 1 : 0);
            int done = 0;

            if (menus)
            {
                log(L.T("Lese Menü-Einstellungen ..."));
                for (int i = MenuFirst; i <= MenuLast; i++)
                {
                    CheckCancel();
                    string key = i.ToString("D3");
                    string a = Query("EX" + key + ";", "EX" + key);
                    if (a == null) log(L.T("  Lese Menü ") + MenuText(key) + L.T(" … keine Antwort"));
                    else if (a != "?;")
                    {
                        data.Menus[key] = a.Substring(5, a.Length - 6);
                        log(L.T("  Lese Menü ") + MenuText(key) + " = " + data.Menus[key]);
                    }
                    progress(++done, total);
                }
                log(data.Menus.Count + L.T(" Menüpunkte gelesen."));
            }

            if (memories)
            {
                log(L.T("Lese Speicherkanäle ..."));
                for (int i = MemFirst; i <= MemLast; i++)
                {
                    CheckCancel();
                    string key = i.ToString("D3");
                    string a = ReadMemory(key);
                    MemoryEntry m = a == null ? null : Decode(a);
                    if (m != null)
                    {
                        data.Memories.Add(m);
                        log(L.T("  Lese Kanal ") + Describe(m));
                    }
                    else if (a == null) log(L.T("  Lese Kanal ") + ChannelLabel(i) + L.T(" … keine Antwort"));
                    else if (a == "?;" || IsEmptyAnswer(a)) log(L.T("  Lese Kanal ") + ChannelLabel(i) + L.T(" … leer"));
                    else log(L.T("  Lese Kanal ") + ChannelLabel(i) + L.T(" … Antwort nicht erkannt: ") + a);
                    progress(++done, total);
                }
                log(data.Memories.Count + L.T(" belegte Speicherkanäle gelesen."));
            }
            return data;
        }

        // ---------------------------------------------------------------- Wiederherstellung

        public RestoreResult RestoreMenus(BackupData data, ISet<string> skip, Action<int, int> progress)
        {
            var r = new RestoreResult();
            var keys = data.Menus.Keys.OrderBy(k => k).ToList();
            log(L.F("Schreibe {0} Menüpunkte ...", keys.Count));
            for (int i = 0; i < keys.Count; i++)
            {
                CheckCancel();
                string key = keys[i], val = data.Menus[key];
                progress(i + 1, keys.Count);
                string label = L.T("  Menü ") + MenuText(key);
                if (skip.Contains(key)) { r.Skipped++; log(label + L.T(" … übersprungen (CAT-Schnittstelle)")); continue; }
                if (!Regex.IsMatch(key, @"^\d{3}$") || val == null || val.IndexOf(';') >= 0)
                { r.Failed++; log(label + L.T(" … ungültiger Eintrag")); continue; }

                string read = "EX" + key + ";";
                string want = "EX" + key + val + ";";
                string before = Query(read, "EX" + key);
                if (before == want) { r.Unchanged++; log(label + " = " + val + L.T(" (unverändert)")); continue; }
                string old = before != null && before.Length > 6 ? before.Substring(5, before.Length - 6) : "?";
                log(label + L.T(": schreibe ") + old + " → " + val + " …");
                Write(want);
                string now = Query(read, "EX" + key);
                if (now == want) { r.Written++; log(label + " = " + val + L.T(" ✓ geschrieben")); }
                else { r.Failed++; log(label + L.T(" FEHLER, Gerät meldet ") + (now ?? L.T("nichts"))); }
            }
            return r;
        }

        public RestoreResult RestoreMemories(BackupData data, Action<int, int> progress)
        {
            var r = new RestoreResult();
            log(L.F("Schreibe {0} Speicherkanäle ...", data.Memories.Count));
            for (int i = 0; i < data.Memories.Count; i++)
            {
                CheckCancel();
                var m = data.Memories[i];
                progress(i + 1, data.Memories.Count);
                if (m.Raw == null || !MtRegex.IsMatch(m.Raw) || m.Raw.Substring(2, 3) != m.Channel)
                { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(": ungültiger Eintrag in der Datei")); continue; }

                string raw = ForWrite(m.Raw);
                if (ForWrite(ReadMemory(m.Channel)) == raw) { r.Unchanged++; log(L.T("  Kanal ") + Describe(m) + L.T(" (unverändert)")); continue; }
                log(L.T("  Schreibe Kanal ") + Describe(m) + " …");
                Write(raw);
                string now = ReadMemory(m.Channel);
                if (ForWrite(now) == raw) { r.Written++; log(L.T("  Kanal ") + m.Label + L.T(" ✓ geschrieben")); }
                else { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(" FEHLER, Gerät meldet ") + (now ?? L.T("nichts"))); }
            }
            return r;
        }

        // ---------------------------------------------------------------- Hilfsfunktionen

        private void CheckCancel()
        {
            if (CancelRequested) throw new OperationCanceledException(L.T("Vom Benutzer abgebrochen."));
        }

        /// <summary>
        /// Liest einen Speicherkanal mit MT. Das FT-991A setzt in die Antwort nicht die abgefragte,
        /// sondern die gerade eingestellte Kanalnummer – sie wird hier durch die abgefragte ersetzt.
        /// </summary>
        private string ReadMemory(string key)
        {
            string a = Query("MT" + key + ";", "MT");
            if (a == null || a == "?;" || a.Length < 6) return a;
            return "MT" + key + a.Substring(5);
        }

        private static bool IsEmptyAnswer(string a)
        {
            return a.Length >= 14 && a.Substring(5, 9) == "000000000";
        }

        /// <summary>
        /// Schreibformat laut CAT-Handbuch: P7 ist beim Setzen fest "0" (beim Lesen 0=VFO/1=Speicher),
        /// der Name wird auf 12 Zeichen aufgefüllt. Auch für den Vergleich nach dem Zurücklesen verwendet.
        /// </summary>
        public static string ForWrite(string raw)
        {
            if (raw == null || !MtRegex.IsMatch(raw)) return raw;
            string p = PadTag(raw);
            return p.Substring(0, 22) + "0" + p.Substring(23);
        }

        /// <summary>Der Set-Befehl verlangt einen 12 Zeichen langen Namen.</summary>
        private static string PadTag(string raw)
        {
            string body = raw.Substring(0, raw.Length - 1);
            int tagLen = body.Length - (5 + MemoryFields.FixedLength);
            return tagLen < 12 ? body + new string(' ', 12 - tagLen) + ";" : raw;
        }

        private static string MenuText(string key)
        {
            string n = MenuNames.Get(key);
            return n.Length > 0 ? key + " " + n : key;
        }

        private static string Describe(MemoryEntry m)
        {
            string shift = m.Shift ?? "", name = m.Name ?? "";
            return m.Label + ": " + m.Frequency + " MHz " + m.Mode + (shift.Length > 0 ? L.T(" Ablage ") + shift : "") +
                   (name.Length > 0 ? " \"" + name + "\"" : "");
        }

        public static string ChannelLabel(int n)
        {
            if (n >= 100 && n <= 117)
            {
                int k = n - 100;
                return "P" + (k / 2 + 1) + (k % 2 == 0 ? "L" : "U");
            }
            return n.ToString("D3");
        }

        public static MemoryEntry Decode(string answer)
        {
            Match mt = MtRegex.Match(answer);
            if (!mt.Success) return null;
            long hz = long.Parse(mt.Groups[2].Value, CultureInfo.InvariantCulture);
            if (hz == 0) return null; // leerer Kanal
            string mode;
            if (!ModeNames.TryGetValue(mt.Groups[6].Value[0], out mode)) mode = mt.Groups[6].Value;
            string shift = mt.Groups[10].Value == "1" ? "+" : mt.Groups[10].Value == "2" ? "-" : "";
            return new MemoryEntry
            {
                Channel = mt.Groups[1].Value,
                Label = ChannelLabel(int.Parse(mt.Groups[1].Value)),
                Frequency = (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture),
                Mode = mode,
                Name = mt.Groups[12].Value.TrimEnd(),
                Shift = shift,
                Raw = answer
            };
        }
    }
}
