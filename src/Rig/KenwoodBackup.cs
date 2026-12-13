using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Sicherung und Wiederherstellung für den Kenwood TS-590S:
    /// Speicherkanäle 00–99 und P0–P9 (100–109) mit MR (lesen) / MW (schreiben), Menüs 000–087 mit EX.
    /// Gespeichert werden die Rohdaten des Geräts (Datensatz ab der Frequenz; bei Split- und Programmkanälen
    /// zusätzlich die zweite Hälfte nach „|“). Geschrieben wird nur beim Wiederherstellen, nur was sich unterscheidet,
    /// nie die Einstellungen der Verbindung (Menü 061/062); Sende-Menüs (DATA VOX …) nur mit Rufzeichen.
    /// Leere Kanäle werden nie geschrieben, belegte Kanäle im Gerät nie gelöscht.
    /// // ungeprüft am Gerät: Breite der Menüwerte (P5), Verhalten von MW bei Programmkanälen
    /// </summary>
    public sealed class KenwoodBackup : IRigBackup
    {
        public const int MenuLast = 87, LastChannel = 109;
        /// <summary>Länge eines Speicherdatensatzes ab P4 (Frequenz) ohne ';'.</summary>
        public const int RecordLength = 43;

        private readonly KenwoodCatBridge bridge;
        private readonly KenwoodProfile profile;
        private readonly Action<string> log;
        private readonly Func<bool> cancel;

        public KenwoodBackup(KenwoodCatBridge bridge, KenwoodProfile profile, Action<string> logger, Func<bool> cancelRequested = null)
        {
            this.bridge = bridge;
            this.profile = profile;
            log = logger ?? (s => { });
            cancel = cancelRequested ?? (() => false);
        }

        /// <summary>Menüs der Verbindung: 061 COM-, 062 USB-Geschwindigkeit – werden beim Wiederherstellen nie geschrieben.</summary>
        public static HashSet<int> ConnectionMenus { get { return new HashSet<int> { 61, 62 }; } }

        /// <summary>
        /// Menüs, über die Ton vom PC oder Zubehör das Gerät auf Senden schalten kann bzw. die Sendesperre aufheben:
        /// 041 Auto CW TX in SSB, 060 Sendesperre, 063 DATA-Modulationsleitung, 069–072 DATA VOX.
        /// Werden nur geschrieben, wenn die Sendesperre mit einem Rufzeichen aufgehoben ist.
        /// </summary>
        public static HashSet<int> KeyingMenus { get { return new HashSet<int> { 41, 60, 63, 69, 70, 71, 72 }; } }

        /// <summary>Beim Wiederherstellen übersprungen: Verbindung immer, Sendemenüs ohne Rufzeichen.</summary>
        public HashSet<int> DeniedMenus
        {
            get
            {
                var d = ConnectionMenus;
                if (!TxGuard.TxEnabled) d.UnionWith(KeyingMenus);
                return d;
            }
        }

        public static string ChannelKey(int ch) { return ch.ToString("000"); }
        public static string Label(int ch) { return ch < 100 ? ch.ToString("00") : "P" + (ch - 100); }

        private static string MenuCmd(int n) { return "EX" + n.ToString("000") + "0000"; }
        private static string ReadCmd(int ch, bool second) { return "MR" + (second ? "1" : "0") + ch.ToString("000"); }

        /// <summary>Datensatz (43 Zeichen ab P4) aus einer MR-Antwort „MR0 05…;“; null = keine gültige Antwort.</summary>
        public static string Record(string answer)
        {
            if (answer == null || answer.Length < 6 + RecordLength + 1) return null;
            return answer.Substring(6, RecordLength);
        }

        public static long RecordHz(string rec)
        {
            long hz;
            return rec != null && rec.Length >= 11 && long.TryParse(rec.Substring(0, 11), NumberStyles.None, CultureInfo.InvariantCulture, out hz) ? hz : 0;
        }

        /// <summary>Anzeige aus dem Datensatz: Frequenz 0–10, Mode 11, Datenmodus 12, FM schmal 32–33, Name 35–42.</summary>
        public MemoryEntry Decode(int ch, string rec0, string rec1)
        {
            long hz = RecordHz(rec0);
            if (hz <= 0) return null; // leerer Kanal
            char m = KenwoodMode.FromKenwood(rec0[11], rec0[12] == '1');
            if (m == '4' && rec0.Substring(32, 2) == "01") m = 'B';
            bool second = rec1 != null && rec1 != rec0 && RecordHz(rec1) > 0;
            return new MemoryEntry
            {
                Channel = ChannelKey(ch), Label = Label(ch),
                Frequency = (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture),
                Mode = m != '\0' ? MemoryFields.ModeText(m) : rec0[11].ToString(),
                Name = rec0.Substring(35, 8).TrimEnd(),
                Shift = second ? (ch >= 100 ? L.T("bis ") : "TX ") + (RecordHz(rec1) / 1e6).ToString("0.000000", CultureInfo.InvariantCulture) : "",
                Raw = rec0 + (second ? "|" + rec1 : "")
            };
        }

        private void CheckCancel()
        {
            if (cancel()) throw new OperationCanceledException(L.T("Vom Benutzer abgebrochen."));
        }

        // ------------------------------------------------------------ Sicherung

        public BackupData Backup(bool menus, bool memories, Action<int, int> progress)
        {
            var data = new BackupData { RadioId = profile.Id };
            data.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            int total = (menus ? MenuLast + 1 : 0) + (memories ? LastChannel + 1 : 0), done = 0;

            if (menus)
            {
                log(L.T("Lese Menü-Einstellungen ..."));
                for (int i = 0; i <= MenuLast; i++)
                {
                    CheckCancel();
                    string cmd = MenuCmd(i);
                    string a = bridge.RawQuery(cmd, cmd);
                    if (a != null && a.Length > cmd.Length + 1) data.Menus[i.ToString("000")] = a.Substring(cmd.Length, a.Length - cmd.Length - 1);
                    progress(++done, total);
                }
                log(data.Menus.Count + L.T(" Menüpunkte gelesen."));
            }

            if (memories)
            {
                log(L.T("Lese Speicherkanäle ..."));
                for (int ch = 0; ch <= LastChannel; ch++)
                {
                    CheckCancel();
                    string r0 = Record(bridge.RawQuery(ReadCmd(ch, false), "MR"));
                    string r1 = RecordHz(r0) > 0 ? Record(bridge.RawQuery(ReadCmd(ch, true), "MR")) : null;
                    var m = Decode(ch, r0, r1);
                    if (m != null) { data.Memories.Add(m); log(L.T("  Lese Kanal ") + m.Label + ": " + m.Frequency + " MHz " + m.Mode + (m.Name.Length > 0 ? " \"" + m.Name + "\"" : "")); }
                    progress(++done, total);
                }
                log(data.Memories.Count + L.T(" belegte Speicherkanäle gelesen."));
            }
            return data;
        }

        // ------------------------------------------------------------ Wiederherstellung

        public RestoreResult RestoreMenus(BackupData data, ISet<string> skip, Action<int, int> progress)
        {
            var r = new RestoreResult();
            var keys = data.Menus.Keys.OrderBy(k => k).ToList();
            var denied = DeniedMenus;
            log(L.F("Schreibe {0} Menüpunkte ...", keys.Count));
            using (TxGuard.BeginCivRestore(denied))
                for (int i = 0; i < keys.Count; i++)
                {
                    CheckCancel();
                    string key = keys[i];
                    progress(i + 1, keys.Count);
                    int n; string want = data.Menus[key];
                    string label = L.T("  Menü ") + key;
                    if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > MenuLast || string.IsNullOrEmpty(want) || want.Length > 8 || want.Contains(";"))
                    { r.Failed++; log(label + L.T(" … ungültiger Eintrag")); continue; }
                    if (denied.Contains(n) || (skip != null && skip.Contains(key))) { r.Skipped++; log(label + L.T(" … übersprungen (Verbindung oder Sendetastung)")); continue; }
                    string cmd = MenuCmd(n);
                    string before = Value(bridge.RawQuery(cmd, cmd), cmd);
                    if (before == want) { r.Unchanged++; continue; }
                    log(label + L.T(": schreibe ") + (before ?? "?") + " → " + want + " …");
                    bridge.RawSet(cmd + want);
                    string now = Value(bridge.RawQuery(cmd, cmd), cmd);
                    if (now == want) { r.Written++; log(label + " = " + want + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(label + L.T(" FEHLER, Gerät meldet ") + (now ?? L.T("nichts"))); }
                }
            return r;
        }

        private static string Value(string answer, string cmd)
        {
            return answer != null && answer.Length > cmd.Length + 1 ? answer.Substring(cmd.Length, answer.Length - cmd.Length - 1) : null;
        }

        public RestoreResult RestoreMemories(BackupData data, Action<int, int> progress)
        {
            var r = new RestoreResult();
            log(L.F("Schreibe {0} Speicherkanäle ...", data.Memories.Count));
            using (TxGuard.BeginCivRestore(DeniedMenus))
                for (int i = 0; i < data.Memories.Count; i++)
                {
                    CheckCancel();
                    var m = data.Memories[i];
                    progress(i + 1, data.Memories.Count);
                    int ch;
                    var parts = (m.Raw ?? "").Split('|');
                    string want0 = parts[0], want1 = parts.Length > 1 ? parts[1] : null;
                    if (!int.TryParse(m.Channel, NumberStyles.None, CultureInfo.InvariantCulture, out ch) || ch > LastChannel
                        || !ValidRecord(want0) || (want1 != null && !ValidRecord(want1)) || parts.Length > 2)
                    { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(": ungültiger Eintrag in der Datei")); continue; }
                    string label = Label(ch);
                    if (Same(ch, want0, want1)) { r.Unchanged++; log(L.T("  Kanal ") + label + L.T(" (unverändert)")); continue; }
                    log(L.T("  Schreibe Kanal ") + label + ": " + m.Frequency + " MHz " + m.Mode + " …");
                    // P1 = 0 schreibt den Kanal als Simplex (hebt Split auf); danach bei Split/Programmkanal die zweite Hälfte mit P1 = 1
                    bridge.RawSet("MW0" + ch.ToString("000") + want0);
                    if (want1 != null) bridge.RawSet("MW1" + ch.ToString("000") + want1);
                    if (Same(ch, want0, want1)) { r.Written++; log(L.T("  Kanal ") + label + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(L.T("  Kanal ") + label + L.T(" FEHLER, Gerät meldet ") + (Record(bridge.RawQuery(ReadCmd(ch, false), "MR")) ?? L.T("nichts"))); }
                }
            return r;
        }

        /// <summary>Kanal im Gerät entspricht der Sicherung (beide Hälften).</summary>
        private bool Same(int ch, string want0, string want1)
        {
            string r0 = Record(bridge.RawQuery(ReadCmd(ch, false), "MR"));
            if (r0 != want0) return false;
            string r1 = Record(bridge.RawQuery(ReadCmd(ch, true), "MR"));
            bool second = r1 != null && r1 != r0 && RecordHz(r1) > 0;
            return want1 == null ? !second : r1 == want1;
        }

        private static bool ValidRecord(string rec)
        {
            return rec != null && rec.Length == RecordLength && RecordHz(rec) > 0 && !rec.Contains(";") && rec.Take(35).All(char.IsDigit);
        }
    }
}
