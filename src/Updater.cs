using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Öffnet eine Datei oder Webseite mit dem Standardprogramm (unter .NET 10 nur mit UseShellExecute).</summary>
    public static class Shell
    {
        public static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }
    }

    /// <summary>Informationen zu einer veröffentlichten Version (Update-Manifest auf dg1mlk.de).</summary>
    public sealed class ReleaseInfo
    {
        public Version Version;
        public string Tag, Name, Notes, PageUrl, SetupUrl, SetupName, Sha256;
        public long SetupSize;
        /// <summary>Version so, wie sie im Tag steht (z. B. 0.0.02 statt 0.0.2).</summary>
        public string Display { get { return Tag == null ? Convert.ToString(Version) : Tag.TrimStart('v', 'V'); } }
    }

    /// <summary>
    /// Update-Prüfung über das Manifest auf www.dg1mlk.de (wie beim Shortwave Decoder).
    /// Setup nur per HTTPS von dg1mlk.de, Prüfung per SHA-256 aus dem Manifest.
    /// </summary>
    public static class Updater
    {
        private static string StateFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup", "update.txt"); }
        }

        public static Version Current { get { return new Version(AppInfo.Version); } }

        // ---------------------------------------------------------------- Einstellungen (Zeilen: auto, letzte Prüfung, übersprungene Version)

        public static bool AutoCheck = true;
        private static DateTime lastCheck = DateTime.MinValue;
        private static string skipped = "", lastSeen = "";
        private static bool stateExisted;

        public static void LoadState()
        {
            try
            {
                if (!File.Exists(StateFile)) return;
                stateExisted = true;
                var l = File.ReadAllLines(StateFile);
                if (l.Length > 0) AutoCheck = l[0] != "0";
                if (l.Length > 1) DateTime.TryParse(l[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out lastCheck);
                if (l.Length > 2) skipped = l[2];
                if (l.Length > 3) lastSeen = l[3];
            }
            catch { }
        }

        public static void SaveState()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StateFile));
                File.WriteAllLines(StateFile, new[] { AutoCheck ? "1" : "0", lastCheck.ToString("o", CultureInfo.InvariantCulture), skipped ?? "", lastSeen ?? "" });
            }
            catch { }
        }

        public static bool DueForAutoCheck { get { return AutoCheck && (DateTime.UtcNow - lastCheck).TotalHours >= 20; } }

        /// <summary>Bei laufendem Programm: alle 3 Stunden erneut prüfen (Manifest ist nur wenige hundert Byte).</summary>
        public static bool DueWhileRunning { get { return AutoCheck && (DateTime.UtcNow - lastCheck).TotalHours >= 3; } }

        // ---------------------------------------------------------------- Abfrage

        private static readonly System.Net.Http.HttpClient Http = CreateClient();

        private static System.Net.Http.HttpClient CreateClient()
        {
            var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("FT991A-Manager/" + AppInfo.Version);
            return h;
        }

        private static readonly string[] AllowedHosts = { "www.dg1mlk.de", "dg1mlk.de" };

        /// <summary>Neueste Version aus dem Manifest auf dg1mlk.de abfragen (blockierend). Liefert null, wenn keines veröffentlicht ist.</summary>
        public static ReleaseInfo FetchLatest()
        {
            string json;
            using (var resp = Http.GetAsync(AppInfo.ManifestUrl).GetAwaiter().GetResult())
            {
                if (resp.StatusCode == HttpStatusCode.NotFound) return null; // noch nichts veröffentlicht
                resp.EnsureSuccessStatusCode();
                json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
            lastCheck = DateTime.UtcNow;
            SaveState();
            return ParseManifest(json);
        }

        /// <summary>Manifest {"version","setupUrl","sha256"[,"changes":[{"version","items":[…]}]]} streng prüfen – gleiches Format wie beim Shortwave Decoder.</summary>
        public static ReleaseInfo ParseManifest(string json)
        {
            using (var doc = System.Text.Json.JsonDocument.Parse(json))
            {
                var d = doc.RootElement;
                Func<System.Text.Json.JsonElement, string, string> str = (e, n) =>
                {
                    System.Text.Json.JsonElement v;
                    return e.TryGetProperty(n, out v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : "";
                };
                string verText = str(d, "version"), urlText = str(d, "setupUrl"), sha = str(d, "sha256").Trim().ToLowerInvariant();
                Version ver;
                if (!Version.TryParse(verText, out ver)) throw new InvalidDataException(L.T("Das Update-Manifest enthält keine gültige Version."));
                Uri url;
                if (!Uri.TryCreate(urlText, UriKind.Absolute, out url) || url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort
                    || !AllowedHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase) || !url.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("Das Update-Manifest verweist auf eine nicht erlaubte Download-Adresse."));
                if (sha.Length != 64 || !sha.All(Uri.IsHexDigit)) throw new InvalidDataException(L.T("Das Update-Manifest enthält keine gültige SHA-256-Prüfsumme."));

                var notes = new System.Text.StringBuilder();
                System.Text.Json.JsonElement changes;
                if (d.TryGetProperty("changes", out changes) && changes.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var c in changes.EnumerateArray().Take(20))
                    {
                        System.Text.Json.JsonElement items;
                        if (c.ValueKind != System.Text.Json.JsonValueKind.Object || !c.TryGetProperty("items", out items) || items.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                        notes.AppendLine("### " + L.T("Version ") + str(c, "version"));
                        foreach (var it in items.EnumerateArray().Take(30))
                            if (it.ValueKind == System.Text.Json.JsonValueKind.String) notes.AppendLine("- " + it.GetString().Trim());
                        notes.AppendLine();
                    }
                return new ReleaseInfo
                {
                    Version = ver, Tag = verText, Name = AppInfo.Name + " " + verText, Notes = notes.ToString().TrimEnd(), PageUrl = AppInfo.WebUrl,
                    SetupUrl = url.AbsoluteUri, SetupName = Path.GetFileName(url.AbsolutePath), Sha256 = sha
                };
            }
        }

        /// <summary>Prüft im Hintergrund; ruft onResult im UI-Thread auf (null = aktuell bzw. Fehler bei automatischer Prüfung).</summary>
        public static void CheckAsync(Control ui, bool manual, Action<ReleaseInfo> onNewer)
        {
            Task.Factory.StartNew(() =>
            {
                try
                {
                    var r = FetchLatest();
                    ui.BeginInvoke(new Action(() =>
                    {
                        if (r != null && r.Version > Current && (manual || r.Tag != skipped)) onNewer(r);
                        else if (manual)
                            MessageBox.Show(ui, r == null ? L.T("Es ist noch keine Version veröffentlicht.") :
                                L.F("Du verwendest die aktuelle Version {0}.", AppInfo.Version), L.T("Nach Updates suchen"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                }
                catch (Exception ex)
                {
                    if (manual) ui.BeginInvoke(new Action(() => MessageBox.Show(ui, L.T("Update-Prüfung nicht möglich:\n") + ex.Message, L.T("Nach Updates suchen"),
                        MessageBoxButtons.OK, MessageBoxIcon.Warning)));
                }
            });
        }

        public static void Skip(ReleaseInfo r) { skipped = r.Tag; SaveState(); }

        // ---------------------------------------------------------------- „Neu in dieser Version“

        /// <summary>true, wenn das Programm gerade aktualisiert wurde (es gab schon eine Einstellungsdatei, aber für eine andere Version).
        /// Bei einer Neuinstallation nicht. Merkt sich die aktuelle Version, damit das Fenster nur einmal erscheint.</summary>
        public static bool JustUpdated()
        {
            bool updated = stateExisted && lastSeen != AppInfo.Version;
            if (lastSeen != AppInfo.Version) { lastSeen = AppInfo.Version; SaveState(); }
            return updated;
        }

        /// <summary>Abschnitt einer Version aus dem eingebetteten CHANGELOG.md (Markdown), null wenn nicht vorhanden.</summary>
        public static string ChangelogSection(string version)
        {
            try
            {
                using (var s = typeof(Updater).Assembly.GetManifestResourceStream("Ft991aBackup.CHANGELOG.md"))
                using (var r = new StreamReader(s, System.Text.Encoding.UTF8))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(r.ReadToEnd(),
                        @"(?ms)^## \[" + System.Text.RegularExpressions.Regex.Escape(version) + @"\][^\n]*\n(.*?)(?=^## \[|\z)");
                    return m.Success ? m.Groups[1].Value.Trim() : null;
                }
            }
            catch { return null; }
        }

        /// <summary>Markdown der Versionshinweise lesbar machen: Überschriften, Aufzählungspunkte, ohne ** und `.</summary>
        public static string FormatNotes(string md)
        {
            if (string.IsNullOrWhiteSpace(md)) return L.T("(keine Versionshinweise)");
            var sb = new System.Text.StringBuilder();
            foreach (var raw in md.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd().Replace("**", "").Replace("`", "");
                if (line.StartsWith("#"))
                {
                    if (sb.Length > 0) sb.Append("\r\n");
                    sb.Append(line.TrimStart('#', ' ').ToUpperInvariant()).Append("\r\n");
                }
                else if (line.TrimStart().StartsWith("- ")) sb.Append("  •  ").Append(line.TrimStart().Substring(2)).Append("\r\n");
                else if (line.Length > 0) sb.Append(line).Append("\r\n");
            }
            return sb.ToString().TrimEnd();
        }

        // ---------------------------------------------------------------- Herunterladen und installieren

        /// <summary>Lädt das Setup, prüft die SHA-256-Prüfsumme und startet es. true = Programm soll sich beenden.</summary>
        public static bool DownloadAndRun(IWin32Window owner, ReleaseInfo r, Action<int> progress)
        {
            if (r.SetupUrl == null) { Shell.Open(r.PageUrl); return false; }
            string dir = Path.Combine(Path.GetTempPath(), "FT991A-Manager-Update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, Path.GetFileName(r.SetupName));

            using (var resp = Http.GetAsync(r.SetupUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult().EnsureSuccessStatusCode())
            using (var src = resp.Content.ReadAsStream())
            using (var dst = File.Create(file))
            {
                var buf = new byte[65536];
                long total = 0, size = resp.Content.Headers.ContentLength ?? r.SetupSize; int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n); total += n;
                    if (size > 0) progress((int)(total * 100 / size));
                }
            }

            string expected = r.Sha256; // aus dem Manifest
            string actual;
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(file)) actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            if (expected == null || expected != actual)
            {
                File.Delete(file);
                throw new IOException(L.T("Die Prüfsumme des heruntergeladenen Setups stimmt nicht – Update abgebrochen."));
            }

            // Setup startet mit Fortschrittsanzeige, schließt das Programm und startet es danach neu
            Process.Start(new ProcessStartInfo(file, "/SILENT /CLOSEAPPLICATIONS /NORESTART") { UseShellExecute = true });
            return true;
        }
    }

    /// <summary>Dialog „Neue Version verfügbar“.</summary>
    public sealed class UpdateDialog : Form
    {
        public UpdateDialog(ReleaseInfo r)
        {
            var t = Theme.Current;
            Text = L.T("Update verfügbar");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(680, 500);
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);

            var head = new Label
            {
                Dock = DockStyle.Top, Height = 76, Padding = new Padding(20, 16, 20, 0), Font = new Font("Segoe UI Semibold", 12f),
                Text = L.F("Version {0} ist verfügbar (installiert: {1})", r.Display, AppInfo.Version) + "\n" + L.T("Das bringt das Update:")
            };
            var notes = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = t.LogBg, ForeColor = t.Text, Font = new Font("Segoe UI", 9.5f),
                Text = Updater.FormatNotes(r.Notes)
            };
            var notesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 0, 20, 10), BackColor = t.Surface };
            notesHost.Controls.Add(notes);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10), BackColor = t.Surface };
            var install = new ModernButton(L.T("⬇  Jetzt aktualisieren"), ButtonKind.Primary) { DialogResult = DialogResult.Yes };
            var later = new ModernButton(L.T("Später")) { DialogResult = DialogResult.Cancel };
            var skip = new ModernButton(L.T("Diese Version überspringen"), ButtonKind.Ghost) { DialogResult = DialogResult.Ignore };
            var page = new ModernButton(L.T("Auf dg1mlk.de ansehen"), ButtonKind.Ghost);
            page.Click += (s, e) => { Shell.Open(r.PageUrl); };
            bar.Controls.AddRange(new Control[] { install, later, skip, page });
            Controls.Add(notesHost);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = install; CancelButton = later;
            ThemeControls.Apply(this);
        }
    }

    /// <summary>Einmalig nach einem Update: „Neu in Version …“ mit den Änderungen aus dem CHANGELOG.</summary>
    public sealed class WhatsNewDialog : Form
    {
        public WhatsNewDialog(string notesMarkdown)
        {
            var t = Theme.Current;
            Text = L.F("Neu in Version {0}", AppInfo.Version);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(680, 500);
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);
            var head = new Label
            {
                Dock = DockStyle.Top, Height = 76, Padding = new Padding(20, 16, 20, 0), Font = new Font("Segoe UI Semibold", 12f),
                Text = L.F("Das Update auf Version {0} ist installiert.", AppInfo.Version) + "\n" + L.T("Das ist neu:")
            };
            var notes = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = t.LogBg, ForeColor = t.Text, Font = new Font("Segoe UI", 9.5f), Text = Updater.FormatNotes(notesMarkdown), TabStop = false
            };
            var notesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 0, 20, 10), BackColor = t.Surface };
            notesHost.Controls.Add(notes);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10), BackColor = t.Surface };
            var ok = new ModernButton(L.T("OK"), ButtonKind.Primary) { DialogResult = DialogResult.OK };
            var page = new ModernButton(L.T("Auf dg1mlk.de ansehen"), ButtonKind.Ghost);
            page.Click += (s, e) => { Shell.Open(AppInfo.WebUrl); };
            bar.Controls.AddRange(new Control[] { ok, page });
            Controls.Add(notesHost);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = ok; CancelButton = ok;
            ThemeControls.Apply(this);
            Shown += (s, e) => { notes.SelectionLength = 0; ok.Focus(); };
        }
    }

    /// <summary>Info-Dialog: Version, Lizenz, Links, Update-Einstellungen.</summary>
    public sealed class AboutDialog : Form
    {
        public bool CheckNow;

        public AboutDialog()
        {
            var t = Theme.Current;
            Text = L.T("Über ") + AppInfo.Name;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 360);
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);

            var title = new Label { Text = AppInfo.Name, Font = new Font("Bahnschrift SemiBold", 18f), AutoSize = true, Location = new Point(24, 20) };
            var ver = new Label { Text = L.T("Version ") + AppInfo.Version, ForeColor = t.Muted, AutoSize = true, Location = new Point(26, 60) };
            var text = new Label
            {
                Location = new Point(24, 92), Size = new Size(510, 120),
                Text = L.T("Sichern, Bearbeiten und Live-Bedienung des Yaesu FT-991A über die CAT-Schnittstelle.") + "\n\n" +
                       L.T("Copyright © 2026 Markus Kuchler, DG1MLK – alle Rechte vorbehalten. Kostenlos nutzbar, Weitergabe nur mit Zustimmung.") + "\n" +
                       L.T("Die Software wird ohne Gewährleistung bereitgestellt (siehe LICENSE).") + "\n\n" +
                       L.T("Yaesu und FT-991A sind Marken der Yaesu Musen Co., Ltd. Dies ist kein offizielles Yaesu-Produkt.")
            };
            var link = new LinkLabel { Text = AppInfo.WebUrl, AutoSize = true, Location = new Point(24, 222), LinkColor = t.Accent, ActiveLinkColor = t.AccentHover };
            link.LinkClicked += (s, e) => { Shell.Open(AppInfo.WebUrl); };
            var lic = new LinkLabel { Text = L.T("Lizenz anzeigen"), AutoSize = true, Location = new Point(24, 248), LinkColor = t.Accent, ActiveLinkColor = t.AccentHover };
            lic.LinkClicked += (s, e) =>
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LICENSE.txt");
                Shell.Open(File.Exists(f) ? f : AppInfo.WebUrl);
            };
            var auto = new CheckBox { Text = L.T("Automatisch nach Updates suchen (beim Start und alle 3 Stunden)"), AutoSize = true, Location = new Point(24, 280), Checked = Updater.AutoCheck, FlatStyle = FlatStyle.Flat };
            auto.CheckedChanged += (s, e) => { Updater.AutoCheck = auto.Checked; Updater.SaveState(); };
            var check = new ModernButton(L.T("Jetzt nach Updates suchen"), ButtonKind.Primary) { Location = new Point(24, 312) };
            check.Click += (s, e) => { CheckNow = true; Close(); };
            var close = new ModernButton(L.T("Schließen")) { Location = new Point(440, 312), DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { title, ver, text, link, lic, auto, check, close });
            CancelButton = close;
        }
    }
}
