using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Sicherung und Wiederherstellung für IC-7300/IC-705 über CI-V (USB):
    /// Speicherkanäle mit 1A 00 (Inhalt lesen/setzen), Set-Menü mit 1A 05 nnnn (Einstellung lesen/setzen).
    /// Gespeichert werden die Rohdaten des Geräts (hex); Frequenz, Betriebsart und Name werden nur zur Anzeige ausgelesen.
    /// Geschrieben wird nur beim Wiederherstellen, nur was sich unterscheidet, und nie die Einstellungen der
    /// CI-V-/USB-Verbindung und der Sendetastung (siehe DeniedMenus). Speicher werden nie gelöscht (0B, 1A 00 … FF).
    /// // ungeprüft am Gerät: Datensatzlänge 1A 00 beim IC-7300, Menünummern IC-7300
    /// </summary>
    public sealed class IcomBackup : IRigBackup
    {
        private readonly CivCatBridge bridge;
        private readonly IcomProfile profile;
        private readonly Action<string> log;
        private readonly Func<bool> cancel;

        public IcomBackup(CivCatBridge bridge, IcomProfile profile, Action<string> logger, Func<bool> cancelRequested = null)
        {
            this.bridge = bridge;
            this.profile = profile;
            log = logger ?? (s => { });
            cancel = cancelRequested ?? (() => false);
        }

        // ------------------------------------------------------------ Gerätedaten

        /// <summary>Höchste abgefragte Menünummer (1A 05 0001 … ); nicht vorhandene Nummern antworten mit NG.</summary>
        public int MenuLast { get { return profile.IsIc705 ? 400 : 250; } }

        /// <summary>
        /// Menüs der Verbindung (CI-V, USB) – werden beim Wiederherstellen nie geschrieben, sonst reißt die Verbindung ab.
        /// IC-705 laut CI-V Reference Guide: 0131/0132 CI-V, 0133/0134 USB (B). IC-7300: 0071–0077 CI-V und USB. // ungeprüft am Gerät (IC-7300)
        /// </summary>
        public HashSet<int> ConnectionMenus
        {
            get { return profile.IsIc705 ? new HashSet<int>(Enumerable.Range(131, 4)) : new HashSet<int>(Enumerable.Range(71, 7)); }
        }

        /// <summary>
        /// Menüs, mit denen der PC bzw. Zubehör das Gerät tasten kann: IC-705 0125–0127 USB SEND/Keying, 0128–0130 externe Tastatur;
        /// IC-7300 0035 PTT Tune, 0068–0070 externe Tastatur, 0078–0080 USB SEND/Keying. // ungeprüft am Gerät (IC-7300)
        /// Werden nur geschrieben, wenn die Sendesperre mit einem Rufzeichen aufgehoben ist.
        /// </summary>
        public HashSet<int> KeyingMenus
        {
            get { return profile.IsIc705 ? new HashSet<int>(Enumerable.Range(125, 6)) : new HashSet<int>(new[] { 35, 68, 69, 70, 78, 79, 80 }); }
        }

        /// <summary>Beim Wiederherstellen übersprungen: Verbindung immer, Tastung ohne Rufzeichen.</summary>
        public HashSet<int> DeniedMenus
        {
            get
            {
                var d = ConnectionMenus;
                if (!TxGuard.TxEnabled) d.UnionWith(KeyingMenus);
                return d;
            }
        }

        /// <summary>Länge des Namens am Ende eines Speichersatzes (IC-7300: 10, IC-705: 16 Zeichen).</summary>
        public int NameLength { get { return profile.IsIc705 ? 16 : 10; } }

        /// <summary>Adressen aller Speicherkanäle: IC-7300 0001–0099, 0100/0101 (P1/P2); IC-705 Gruppe 00–99 × Kanal 00–99.</summary>
        public IEnumerable<byte[]> MemoryAddresses()
        {
            if (profile.IsIc705)
            {
                for (int g = 0; g <= 99; g++)
                    for (int c = 0; c <= 99; c++)
                        yield return Bcd.ToBcd(g, 2).Concat(Bcd.ToBcd(c, 2)).ToArray();
            }
            else for (int c = 1; c <= 101; c++) yield return Bcd.ToBcd(c, 2);
        }

        public string ChannelKey(byte[] adr)
        {
            return adr.Length == 4 ? Bcd.FromBcd(adr, 0, 2).ToString("00") + "-" + Bcd.FromBcd(adr, 2, 2).ToString("00")
                                   : Bcd.FromBcd(adr, 0, 2).ToString("000");
        }

        public static byte[] ParseChannelKey(string key)
        {
            var p = (key ?? "").Split('-');
            int a, b;
            if (p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out b) && a <= 99 && b <= 99) return Bcd.ToBcd(a, 2).Concat(Bcd.ToBcd(b, 2)).ToArray();
            if (p.Length == 1 && int.TryParse(p[0], out a) && a >= 1 && a <= 101) return Bcd.ToBcd(a, 2);
            return null;
        }

        private static string Label(string key)
        {
            return key == "100" ? "P1" : key == "101" ? "P2" : key;
        }

        public static string ToHex(byte[] b) { return string.Concat(b.Select(x => x.ToString("X2"))); }

        public static byte[] FromHex(string s)
        {
            if (s == null || s.Length % 2 != 0) return null;
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++)
                if (!byte.TryParse(s.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b[i])) return null;
            return b;
        }

        /// <summary>Anzeige aus dem Speichersatz (nach der Kanaladresse): [0] Split/Select, [1–5] Frequenz, [6] Mode, [7] Filter, [8] Datenmodus … Name am Ende.</summary>
        public MemoryEntry Decode(string key, byte[] d)
        {
            if (d == null || d.Length < 9 || d[0] == 0xFF) return null; // FF = leerer Kanal
            long hz = Bcd.BcdToFrequency(d, 1, 5);
            if (hz <= 0) return null;
            char m = CivMode.FromCiv(d[6], d[8] == 0x01);
            string mode = m != '0' ? MemoryFields.ModeText(m) : (d[6] == CivMode.Dv ? "DV" : d[6].ToString("X2"));
            string name = "";
            if (d.Length >= 9 + NameLength)
                name = new string(d.Skip(d.Length - NameLength).Select(x => x >= 0x20 && x < 0x7F ? (char)x : ' ').ToArray()).TrimEnd();
            return new MemoryEntry
            {
                Channel = key, Label = Label(key),
                Frequency = (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture),
                Mode = mode, Name = name, Shift = "", Raw = ToHex(d)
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
            var adrs = memories ? MemoryAddresses().ToList() : new List<byte[]>();
            int total = (menus ? MenuLast : 0) + adrs.Count, done = 0;

            if (menus)
            {
                log(L.T("Lese Menü-Einstellungen ..."));
                for (int i = 1; i <= MenuLast; i++)
                {
                    CheckCancel();
                    bool ng;
                    var d = bridge.RawQuery(new byte[] { 0x1A, 0x05 }.Concat(Bcd.ToBcd(i, 2)).ToArray(), out ng);
                    if (d != null && d.Length > 0) data.Menus[i.ToString("0000")] = ToHex(d);
                    progress(++done, total);
                }
                log(data.Menus.Count + L.T(" Menüpunkte gelesen."));
            }

            if (memories)
            {
                log(L.T("Lese Speicherkanäle ..."));
                foreach (var adr in adrs)
                {
                    CheckCancel();
                    bool ng;
                    var d = bridge.RawQuery(new byte[] { 0x1A, 0x00 }.Concat(adr).ToArray(), out ng);
                    var m = Decode(ChannelKey(adr), d);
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
                    int n; byte[] want = FromHex(data.Menus[key]);
                    string label = L.T("  Menü ") + key;
                    if (!int.TryParse(key, out n) || n < 1 || n > 9999 || want == null || want.Length == 0) { r.Failed++; log(label + L.T(" … ungültiger Eintrag")); continue; }
                    if (denied.Contains(n) || (skip != null && skip.Contains(key))) { r.Skipped++; log(label + L.T(" … übersprungen (CI-V/USB-Verbindung oder Sendetastung)")); continue; }
                    var cmd = new byte[] { 0x1A, 0x05 }.Concat(Bcd.ToBcd(n, 2)).ToArray();
                    bool ng;
                    var before = bridge.RawQuery(cmd, out ng);
                    if (before != null && before.SequenceEqual(want)) { r.Unchanged++; continue; }
                    log(label + L.T(": schreibe ") + (before != null ? ToHex(before) : "?") + " → " + ToHex(want) + " …");
                    bridge.RawSet(cmd.Concat(want).ToArray());
                    var now = bridge.RawQuery(cmd, out ng);
                    if (now != null && now.SequenceEqual(want)) { r.Written++; log(label + " = " + ToHex(want) + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(label + L.T(" FEHLER, Gerät meldet ") + (now != null ? ToHex(now) : L.T("nichts"))); }
                }
            return r;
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
                    var adr = ParseChannelKey(m.Channel);
                    var want = FromHex(m.Raw);
                    if (adr == null || adr.Length != (profile.IsIc705 ? 4 : 2) || want == null || want.Length < 9 || want[0] == 0xFF)
                    { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(": ungültiger Eintrag in der Datei")); continue; }
                    var cmd = new byte[] { 0x1A, 0x00 }.Concat(adr).ToArray();
                    bool ng;
                    var before = bridge.RawQuery(cmd, out ng);
                    if (before != null && before.SequenceEqual(want)) { r.Unchanged++; log(L.T("  Kanal ") + m.Label + L.T(" (unverändert)")); continue; }
                    log(L.T("  Schreibe Kanal ") + m.Label + ": " + m.Frequency + " MHz " + m.Mode + " …");
                    bridge.RawSet(cmd.Concat(want).ToArray());
                    var now = bridge.RawQuery(cmd, out ng);
                    if (now != null && now.SequenceEqual(want)) { r.Written++; log(L.T("  Kanal ") + m.Label + L.T(" ✓ geschrieben")); }
                    else { r.Failed++; log(L.T("  Kanal ") + m.Label + L.T(" FEHLER, Gerät meldet ") + (now != null ? ToHex(now) : L.T("nichts"))); }
                }
            return r;
        }
    }
}
