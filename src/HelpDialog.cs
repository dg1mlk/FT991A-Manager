using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Hilfe: Anleitung (docs\Anleitung.{sprache}.md, eingebettet) mit Kapitelliste und Suche, dazu alle Versionen aus CHANGELOG.md.
    /// Übersetzungen der Anleitung müssen die Reihenfolge der Kapitel (## …) beibehalten – F1 springt über den Kapitelindex.
    /// </summary>
    public sealed class HelpDialog : Form
    {
        /// <summary>Kapitelindex in der Anleitung je Reiter (Reihenfolge wie MainForm.ShowPage: Live, DX, Digital, Speicher, Menü, KW).</summary>
        public static readonly int[] ChapterForTab = { 4, 5, 6, 9, 10, 7, 8 };

        public sealed class Chapter { public string Title; public string Body; public bool IsChangelog; public override string ToString() { return Title; } }

        private static HelpDialog open;
        private readonly List<Chapter> chapters;
        private readonly ListBox toc = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30, IntegralHeight = false };
        private readonly TextBox search = new TextBox { Dock = DockStyle.Top, BorderStyle = BorderStyle.FixedSingle };
        private readonly RichTextBox view = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };

        /// <summary>Zeigt die Hilfe (ein Fenster, nicht modal) beim angegebenen Kapitel; -1 = letztes gewähltes.</summary>
        public static void ShowAt(IWin32Window owner, int chapter)
        {
            if (open == null || open.IsDisposed) { open = new HelpDialog(); open.Show(owner); }
            else { if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal; open.Activate(); }
            if (chapter >= 0) open.SelectChapter(chapter);
        }

        public HelpDialog()
        {
            var t = Theme.Current;
            Text = L.T("Hilfe") + " – " + AppInfo.Name + " " + AppInfo.Version;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = true; MinimizeBox = true;
            ClientSize = new Size(1040, 720); MinimumSize = new Size(700, 450);
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);

            chapters = LoadChapters();
            var left = new Panel { Dock = DockStyle.Left, Width = 270, Padding = new Padding(12, 12, 8, 12), BackColor = t.Surface };
            search.BackColor = t.Surface2; search.ForeColor = t.Text;
            search.PlaceholderText = L.T("In der Hilfe suchen");
            var gap = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = t.Surface };
            toc.BackColor = t.Surface; toc.ForeColor = t.Text;
            left.Controls.Add(toc); left.Controls.Add(gap); left.Controls.Add(search);
            var line = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = t.Border };
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 16, 12, 8), BackColor = t.LogBg };
            view.BackColor = t.LogBg; view.ForeColor = t.Text;
            right.Controls.Add(view);
            Controls.Add(right); Controls.Add(line); Controls.Add(left);

            toc.DrawItem += DrawToc;
            toc.SelectedIndexChanged += (s, e) => { if (toc.SelectedItem is Chapter c) Render(c, search.Text.Trim()); };
            search.TextChanged += (s, e) => Filter();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.Handled = true; }
            };
            FormClosed += (s, e) => { if (open == this) open = null; };
            Filter();
            ThemeControls.Apply(this);
        }

        public void SelectChapter(int chapter)
        {
            if (search.Text.Length > 0) search.Text = "";
            if (chapter < chapters.Count) toc.SelectedItem = chapters[chapter];
        }

        private void Filter()
        {
            string q = search.Text.Trim();
            var keep = toc.SelectedItem as Chapter;
            toc.BeginUpdate();
            toc.Items.Clear();
            foreach (var c in chapters)
                if (q.Length == 0 || c.Title.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 || c.Body.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    toc.Items.Add(c);
            toc.EndUpdate();
            if (toc.Items.Count == 0) { view.Clear(); view.AppendText(L.T("Nichts gefunden.")); return; }
            toc.SelectedItem = keep != null && toc.Items.Contains(keep) ? keep : toc.Items[0];
            if (toc.SelectedItem is Chapter cur) Render(cur, q);
        }

        // ------------------------------------------------------------ Inhalt laden

        /// <summary>Kapitel der Anleitung (Sprache der Oberfläche, sonst deutsch) und als letztes Kapitel die Versionen.</summary>
        public static List<Chapter> LoadChapters()
        {
            var list = new List<Chapter>();
            string md = Resource("Ft991aBackup.Anleitung." + L.Code + ".md") ?? Resource("Ft991aBackup.Anleitung.de.md") ?? "";
            foreach (Match m in Regex.Matches(md.Replace("\r\n", "\n"), @"(?ms)^## ([^\n]+)\n(.*?)(?=^## |\z)"))
                list.Add(new Chapter { Title = m.Groups[1].Value.Trim(), Body = m.Groups[2].Value.Trim() });
            string log = Resource("Ft991aBackup.CHANGELOG.md") ?? "";
            int first = log.IndexOf("\n## [", StringComparison.Ordinal);
            log = first >= 0 ? log.Substring(first + 1) : log;
            // leere Abschnitte (z. B. „Unveröffentlicht“) weglassen; Versionen als Unterüberschriften
            log = Regex.Replace(log.Replace("\r\n", "\n"), @"(?m)^## \[[^\]]+\][^\n]*\n(?=\s*(^## |\z))", "");
            log = Regex.Replace(log, @"(?m)^## \[([^\]]+)\]\s*[–-]?\s*([^\n]*)$", m2 => "### " + L.T("Version") + " " + m2.Groups[1].Value + (m2.Groups[2].Value.Length > 0 ? "  (" + m2.Groups[2].Value.Trim() + ")" : ""));
            log = Regex.Replace(log, @"(?m)^### (Neu|Geändert|Behoben|Entfernt)\s*$", m3 => "**" + L.T(m3.Groups[1].Value) + "**");
            list.Add(new Chapter { Title = L.T("Versionen und Änderungen"), Body = log.Trim(), IsChangelog = true });
            return list;
        }

        private static string Resource(string name)
        {
            using (var s = typeof(HelpDialog).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s, System.Text.Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        // ------------------------------------------------------------ Darstellung

        private void DrawToc(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var c = (Chapter)toc.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Theme.Mix(t.Surface, t.Accent, 0.25f) : t.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
            if (sel) using (var b = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 5, 3, e.Bounds.Height - 10);
            if (c.IsChangelog) using (var p = new Pen(t.Border)) e.Graphics.DrawLine(p, e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Right - 8, e.Bounds.Y);
            var r = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, c.Title, sel ? new Font(toc.Font, FontStyle.Bold) : toc.Font, r, t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private void Render(Chapter c, string highlight)
        {
            var t = Theme.Current;
            var body = new Font("Segoe UI", 10.5f);
            var bold = new Font("Segoe UI Semibold", 10.5f);
            var mono = new Font("Consolas", 10f);
            view.SuspendLayout();
            view.Clear();
            Append(c.Title + "\n", new Font("Segoe UI Semibold", 17f), t.Text);
            Append("\n", new Font("Segoe UI", 5f), t.Text);
            foreach (var raw in c.Body.Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.StartsWith("### ")) { Append("\n" + line.Substring(4) + "\n", new Font("Segoe UI Semibold", 13f), t.Accent); continue; }
                if (line.Length == 0) { Append("\n", new Font("Segoe UI", 5f), t.Text); continue; }
                string indent = "";
                var bullet = Regex.Match(line, @"^(\s*)- (.*)$");
                var num = Regex.Match(line, @"^(\s*)(\d+)\. (.*)$");
                int level = 0;
                if (bullet.Success) { level = bullet.Groups[1].Value.Length > 0 ? 2 : 1; indent = (level == 2 ? "◦" : "•") + "\t"; line = bullet.Groups[2].Value; }
                else if (num.Success) { level = num.Groups[1].Value.Length > 0 ? 2 : 1; indent = num.Groups[2].Value + ".\t"; line = num.Groups[3].Value; }
                // Absatz mit hängendem Einzug, damit umbrochene Zeilen bündig unter dem Text stehen
                view.SelectionStart = view.TextLength;
                view.SelectionIndent = level == 0 ? 0 : level * 22 - 8;
                view.SelectionHangingIndent = level == 0 ? 0 : 22;
                view.SelectionTabs = level == 0 ? new int[0] : new[] { level * 22 + 14 };
                if (indent.Length > 0) Append(indent, body, t.Accent);
                // **fett** und `code` inline
                foreach (Match part in Regex.Matches(line, @"\*\*(.+?)\*\*|`(.+?)`|[^*`]+|[*`]"))
                {
                    if (part.Groups[1].Success) Append(part.Groups[1].Value, bold, t.Text);
                    else if (part.Groups[2].Success) Append(part.Groups[2].Value, mono, Theme.Mix(t.Text, t.Accent, 0.5f));
                    else Append(part.Value, body, t.Text);
                }
                Append("\n", body, t.Text);
            }
            if (highlight.Length > 1)
            {
                int at = 0, firstHit = -1;
                while ((at = view.Find(highlight, at, RichTextBoxFinds.None)) >= 0)
                {
                    view.SelectionBackColor = Theme.Mix(t.LogBg, t.Warn, 0.45f);
                    if (firstHit < 0) firstHit = at;
                    at += highlight.Length;
                }
                view.Select(firstHit >= 0 ? firstHit : 0, 0);
                view.ScrollToCaret();
            }
            else { view.Select(0, 0); view.ScrollToCaret(); }
            view.ResumeLayout();
        }

        private void Append(string text, Font font, Color color)
        {
            view.SelectionStart = view.TextLength;
            view.SelectionLength = 0;
            view.SelectionFont = font;
            view.SelectionColor = color;
            view.SelectionBackColor = view.BackColor;
            view.AppendText(text);
        }
    }
}
