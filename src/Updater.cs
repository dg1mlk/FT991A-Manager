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

    /// <summary>Informationen zu einem GitHub-Release.</summary>
    public sealed class ReleaseInfo
    {
        public Version Version;
        public string Tag, Name, Notes, PageUrl, SetupUrl, SetupName, ChecksumUrl;
        public long SetupSize;
        /// <summary>Version so, wie sie im Tag steht (z. B. 0.0.02 statt 0.0.2).</summary>
        public string Display { get { return Tag == null ? Convert.ToString(Version) : Tag.TrimStart('v', 'V'); } }
    }

    /// <summary>
    /// Update-Prüfung über GitHub Releases (github.com/dg1mlk/FT991A-Manager).
    /// Erwartete Release-Assets: FT991A-Manager-Setup-X.Y.Z.exe und SHA256SUMS.txt.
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
        private static string skipped = "";

        public static void LoadState()
        {
            try
            {
                if (!File.Exists(StateFile)) return;
                var l = File.ReadAllLines(StateFile);
                if (l.Length > 0) AutoCheck = l[0] != "0";
                if (l.Length > 1) DateTime.TryParse(l[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out lastCheck);
                if (l.Length > 2) skipped = l[2];
            }
            catch { }
        }

        public static void SaveState()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StateFile));
                File.WriteAllLines(StateFile, new[] { AutoCheck ? "1" : "0", lastCheck.ToString("o", CultureInfo.InvariantCulture), skipped ?? "" });
            }
            catch { }
        }

        public static bool DueForAutoCheck { get { return AutoCheck && (DateTime.UtcNow - lastCheck).TotalHours >= 20; } }

        // ---------------------------------------------------------------- Abfrage

        private static readonly System.Net.Http.HttpClient Http = CreateClient();

        private static System.Net.Http.HttpClient CreateClient()
        {
            var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.GitHubRepo + "/" + AppInfo.Version);
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return h;
        }

        /// <summary>Neuestes Release abfragen (blockierend). Liefert null, wenn keines veröffentlicht ist.</summary>
        public static ReleaseInfo FetchLatest()
        {
            string json;
            using (var resp = Http.GetAsync("https://api.github.com/repos/" + AppInfo.GitHubOwner + "/" + AppInfo.GitHubRepo + "/releases/latest").GetAwaiter().GetResult())
            {
                if (resp.StatusCode == HttpStatusCode.NotFound) return null; // noch kein Release
                resp.EnsureSuccessStatusCode();
                json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
            lastCheck = DateTime.UtcNow;
            SaveState();

            using (var doc = System.Text.Json.JsonDocument.Parse(json))
            {
                var d = doc.RootElement;
                Func<System.Text.Json.JsonElement, string, string> str = (e, n) =>
                {
                    System.Text.Json.JsonElement v;
                    return e.TryGetProperty(n, out v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : "";
                };
                var info = new ReleaseInfo { Tag = str(d, "tag_name"), Name = str(d, "name"), Notes = str(d, "body"), PageUrl = str(d, "html_url") };
                Version ver;
                if (!Version.TryParse(info.Tag.TrimStart('v', 'V'), out ver)) return null;
                info.Version = ver;
                System.Text.Json.JsonElement assets;
                if (d.TryGetProperty("assets", out assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var a in assets.EnumerateArray())
                    {
                        string name = str(a, "name"), url = str(a, "browser_download_url");
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            info.SetupName = name; info.SetupUrl = url;
                            System.Text.Json.JsonElement size;
                            if (a.TryGetProperty("size", out size)) info.SetupSize = size.GetInt64();
                        }
                        else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) info.ChecksumUrl = url;
                    }
                return info;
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
                            MessageBox.Show(ui, r == null ? L.T("Es ist noch keine Version auf GitHub veröffentlicht.") :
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
                long total = 0; int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n); total += n;
                    if (r.SetupSize > 0) progress((int)(total * 100 / r.SetupSize));
                }
            }

            if (r.ChecksumUrl == null) throw new IOException(L.T("Das Release enthält keine Prüfsummen-Datei (SHA256SUMS.txt) – Update aus Sicherheitsgründen abgebrochen."));
            string sums = Http.GetStringAsync(r.ChecksumUrl).GetAwaiter().GetResult();
            string expected = sums.Split('\n').Select(l => l.Trim()).Where(l => l.EndsWith(r.SetupName, StringComparison.OrdinalIgnoreCase))
                                  .Select(l => l.Split(' ')[0].Trim().ToLowerInvariant()).FirstOrDefault();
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
            ClientSize = new Size(560, 380);
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);

            var head = new Label
            {
                Dock = DockStyle.Top, Height = 64, Padding = new Padding(20, 16, 20, 0), Font = new Font("Segoe UI Semibold", 12f),
                Text = L.F("Version {0} ist verfügbar (installiert: {1})", r.Display, AppInfo.Version)
            };
            var notes = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = t.LogBg, ForeColor = t.Text, Font = new Font("Segoe UI", 9.5f),
                Text = string.IsNullOrWhiteSpace(r.Notes) ? L.T("(keine Versionshinweise)") : r.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n")
            };
            var notesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 0, 20, 10), BackColor = t.Surface };
            notesHost.Controls.Add(notes);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10), BackColor = t.Surface };
            var install = new ModernButton(L.T("⬇  Jetzt aktualisieren"), ButtonKind.Primary) { DialogResult = DialogResult.Yes };
            var later = new ModernButton(L.T("Später")) { DialogResult = DialogResult.Cancel };
            var skip = new ModernButton(L.T("Diese Version überspringen"), ButtonKind.Ghost) { DialogResult = DialogResult.Ignore };
            var page = new ModernButton(L.T("Auf GitHub ansehen"), ButtonKind.Ghost);
            page.Click += (s, e) => { Shell.Open(r.PageUrl); };
            bar.Controls.AddRange(new Control[] { install, later, skip, page });
            Controls.Add(notesHost);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = install; CancelButton = later;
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
                       L.T("Copyright © 2026 DG1MLK – veröffentlicht unter der Apache License 2.0.") + "\n" +
                       L.T("Die Software wird ohne Gewährleistung bereitgestellt (siehe LICENSE).") + "\n\n" +
                       L.T("Yaesu und FT-991A sind Marken der Yaesu Musen Co., Ltd. Dies ist kein offizielles Yaesu-Produkt.")
            };
            var link = new LinkLabel { Text = AppInfo.RepoUrl, AutoSize = true, Location = new Point(24, 222), LinkColor = t.Accent, ActiveLinkColor = t.AccentHover };
            link.LinkClicked += (s, e) => { Shell.Open(AppInfo.RepoUrl); };
            var lic = new LinkLabel { Text = L.T("Lizenz anzeigen"), AutoSize = true, Location = new Point(24, 248), LinkColor = t.Accent, ActiveLinkColor = t.AccentHover };
            lic.LinkClicked += (s, e) =>
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LICENSE.txt");
                Shell.Open(File.Exists(f) ? f : AppInfo.RepoUrl + "/blob/main/LICENSE");
            };
            var auto = new CheckBox { Text = L.T("Beim Start automatisch nach Updates suchen (höchstens einmal am Tag)"), AutoSize = true, Location = new Point(24, 280), Checked = Updater.AutoCheck, FlatStyle = FlatStyle.Flat };
            auto.CheckedChanged += (s, e) => { Updater.AutoCheck = auto.Checked; Updater.SaveState(); };
            var check = new ModernButton(L.T("Jetzt nach Updates suchen"), ButtonKind.Primary) { Location = new Point(24, 312) };
            check.Click += (s, e) => { CheckNow = true; Close(); };
            var close = new ModernButton(L.T("Schließen")) { Location = new Point(440, 312), DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { title, ver, text, link, lic, auto, check, close });
            CancelButton = close;
        }
    }
}
