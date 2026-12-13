using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Leiste für den Reiter Digital: Betriebsart wählen (Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, PSK31),
    /// passende Frequenzen je Band vorschlagen und per Klick am FT-991A einstellen.
    /// Den Decoder schaltet der Reiter Digital selbst um (Ereignisse ModeChanged und PresetTuned).
    /// </summary>
    public sealed class DigitalModeBar : Panel
    {
        private readonly RigControl rig;
        private readonly List<ModernButton> chips = new List<ModernButton>();
        private readonly FlowLayoutPanel chipRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
        private readonly FlowLayoutPanel optRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false };
        private readonly ModernCombo bandFilter = new ModernCombo { Width = 118 };
        private readonly CheckBox switchDecoder = new CheckBox { Text = L.T("Decoder beim Einstellen mitschalten"), AutoSize = true, Checked = true, Margin = new Padding(12, 8, 0, 0), FlatStyle = FlatStyle.Flat };
        private readonly Label badge = new Label { AutoSize = true, Margin = new Padding(0, 6, 10, 0), Padding = new Padding(8, 3, 8, 3) };
        private readonly Label info = new Label { AutoSize = true, Margin = new Padding(0, 9, 0, 0) };
        private readonly FlowLayoutPanel infoRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 24 };
        private readonly Panel card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly ModernButton listToggle = new ModernButton("") { Margin = new Padding(16, 3, 0, 0) };
        private bool listShown = true;

        /// <summary>Frequenzliste wurde ein- oder ausgeblendet.</summary>
        public event Action ListToggled;

        /// <summary>Höhe mit bzw. ohne Frequenzliste (für das Layout des Digital-Reiters).</summary>
        public const int HeightWithList = 250, HeightWithoutList = 40 + 38 + 34 + 8;

        /// <summary>Frequenzliste sichtbar; Setzen meldet ListToggled.</summary>
        public bool ListShown
        {
            get { return listShown; }
            set
            {
                if (value == listShown) return;
                listShown = value;
                card.Visible = value;
                ShowToggleText();
                var h = ListToggled; if (h != null) h();
            }
        }

        private void ShowToggleText()
        {
            listToggle.Text = listShown ? L.T("▴  Frequenzliste ausblenden") : L.T("▾  Frequenzliste zeigen");
            listToggle.Width = TextRenderer.MeasureText(listToggle.Text, listToggle.Font).Width + 24;
            listToggle.Invalidate();
        }
        private string mode = "AUTO";
        private string tunedKey = "";
        private long shownFrequency = -1;

        /// <summary>Betriebsart gewählt ("AUTO", "CW", "RTTY", "FAX", "SSTV", "WSPR", "FT8", "FT4", "PSK31").</summary>
        public event Action<string> ModeChanged;
        /// <summary>Frequenz wurde an das Gerät geschickt.</summary>
        public event Action<DigitalPreset> PresetTuned;

        /// <summary>Haken „Decoder beim Einstellen mitschalten“.</summary>
        public bool SwitchDecoder { get { return switchDecoder.Checked; } }

        /// <summary>Gewählte Betriebsart; Setzen löst ModeChanged nicht aus (z. B. wenn die Automatik etwas erkannt hat).</summary>
        public string Mode
        {
            get { return mode; }
            set { if (DigitalPresets.Modes.Any(m => m[0] == value)) { mode = value; Refresh(false); } }
        }

        // Spalten: Band, Dial, Mode, Hinweis, Knopf
        private static readonly int[] ColX = { 10, 76, 186, 262 };

        public DigitalModeBar(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Top;
            Height = 40 + 38 + 34 + 24 + 26 * 5 + 2 + 8;
            Padding = new Padding(0, 0, 0, 8);

            chipRow.Controls.Add(Muted(L.T("Betriebsart")));
            foreach (var m in DigitalPresets.Modes)
            {
                var b = new ModernButton(L.T(m[1])) { Margin = new Padding(0, 3, 6, 0), Tag = m[0] };
                b.Width = Math.Max(54, TextRenderer.MeasureText(b.Text, b.Font).Width + 24);
                b.Click += (s, e) => { mode = (string)b.Tag; Refresh(true); };
                chips.Add(b);
                chipRow.Controls.Add(b);
            }

            bandFilter.Items.Add(L.T("Alle Bänder"));
            foreach (var band in new[] { "160 m", "80 m", "60 m", "40 m", "30 m", "20 m", "17 m", "15 m", "12 m", "10 m", "6 m", "DWD" }) bandFilter.Items.Add(band);
            bandFilter.SelectedIndex = 0;
            bandFilter.Margin = new Padding(0, 4, 0, 0);
            optRow.Controls.Add(Muted("Band"));
            optRow.Controls.Add(bandFilter);
            optRow.Controls.Add(switchDecoder);
            optRow.Controls.Add(listToggle);
            ShowToggleText();
            listToggle.Click += (s, e) => ListShown = !ListShown;

            infoRow.Controls.Add(badge);
            infoRow.Controls.Add(info);

            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            card.Controls.Add(inner);

            Controls.Add(card);
            Controls.Add(infoRow);
            Controls.Add(optRow);
            Controls.Add(chipRow);

            header.Paint += PaintHeader;
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) => { int i = list.IndexFromPoint(e.Location); if (i >= 0) Tune((DigitalPreset)list.Items[i]); };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && list.SelectedItem is DigitalPreset p) Tune(p); };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            bandFilter.SelectedIndexChanged += (s, e) => Refresh(false);
            // nur bei Frequenzwechsel neu zeichnen (Status kommt mehrmals pro Sekunde)
            rig.StatusChanged += st =>
            {
                long f = st != null && st.Valid ? st.FrequencyHz : 0;
                if (f == shownFrequency) return;
                shownFrequency = f;
                if (IsHandleCreated) BeginInvoke(new Action(() => list.Invalidate()));
            };
            Refresh(false);
        }

        private void Refresh(bool raise)
        {
            foreach (var c in chips) { c.Kind = (string)c.Tag == mode ? ButtonKind.Primary : ButtonKind.Normal; c.Invalidate(); }
            bool dec = DigitalPresets.IsDecodable(mode);
            badge.Text = dec ? L.T("Decoder im Programm") : L.T("nur Abstimmen");
            info.Text = L.T(DigitalPresets.Info(mode));
            ColorBadge();
            string band = bandFilter.SelectedIndex > 0 ? Convert.ToString(bandFilter.SelectedItem) : null;
            var items = DigitalPresets.For(mode).Where(p => band == null || p.Band == band).ToList();
            // Band des Geräts zuerst
            string current = DigitalPresets.HamBand(rig.CurrentFrequencyHz);
            if (band == null && current.Length > 0) items = items.OrderBy(p => p.Band == current ? 0 : 1).ToList();
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(items.Cast<object>().ToArray());
            list.EndUpdate();
            if (raise) { var h = ModeChanged; if (h != null) h(mode); }
        }

        private void Tune(DigitalPreset p)
        {
            if (!rig.Tune(p.DialHz, p.RigMode, L.T(DigitalPresets.Modes.First(m => m[0] == p.Mode)[1]))) return;
            tunedKey = p.Key;
            list.Invalidate();
            var h = PresetTuned; if (h != null) h(p);
        }

        // ------------------------------------------------------------ Darstellung

        private void ColorBadge()
        {
            var t = Theme.Current;
            bool dec = DigitalPresets.IsDecodable(mode);
            var c = dec ? t.Success : t.Warn;
            badge.BackColor = Theme.Mix(t.Bg, c, 0.22f);
            badge.ForeColor = Theme.Mix(c, t.Text, t.IsDark ? 0.35f : 0f);
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Header);
            string[] titles = { "Band", L.T("Dial (kHz)"), "Mode", L.T("Hinweis") };
            using (var f = new Font("Segoe UI Semibold", 8.5f))
                for (int i = 0; i < titles.Length; i++)
                    TextRenderer.DrawText(e.Graphics, titles[i], f, new Rectangle(ColX[i], 0, (i + 1 < ColX.Length ? ColX[i + 1] : header.Width) - ColX[i], 24), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var p = (DigitalPreset)list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            long rf = rig.CurrentFrequencyHz;
            bool onFreq = rf > 0 && Math.Abs(p.DialHz - rf) < 300;
            var bg = sel ? t.Selection : onFreq ? Theme.Mix(t.Surface, t.Accent, 0.18f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (p.Key == tunedKey) using (var b = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 3, 3, e.Bounds.Height - 6);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            int btnW = 92;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font,
                    new Rectangle(r.X + ColX[i], r.Y, (i + 1 < ColX.Length ? ColX[i + 1] : r.Width - btnW) - ColX[i] - 8, r.Height), color, flags);
            cell(0, p.Band, t.Muted, null);
            using (var mono = new Font("Bahnschrift", 10f))
                cell(1, (p.DialHz / 1000.0).ToString("#,##0.0", CultureInfo.GetCultureInfo("de-DE")), onFreq ? t.Accent : t.Text, mono);
            cell(2, p.RigMode, t.Muted, null);
            cell(3, p.NoteText, t.Text, null);
            // „Einstellen“ als kleine Schaltfläche rechts (die ganze Zeile ist anklickbar)
            var br = new Rectangle(r.Right - btnW + 4, r.Y + 3, btnW - 12, r.Height - 6);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = Theme.RoundRect(br, 4))
            using (var b = new SolidBrush(Theme.Mix(t.Surface2, t.Accent, onFreq ? 0.5f : 0.15f)))
                e.Graphics.FillPath(b, path);
            using (var f = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(e.Graphics, onFreq ? L.T("eingestellt") : L.T("Einstellen"), f, br, t.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static Label Muted(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 10, 10, 0), Tag = "muted", Width = 84, MinimumSize = new Size(84, 0) };
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            foreach (var row in new Control[] { chipRow, optRow, infoRow }) { row.BackColor = t.Bg; foreach (Control c in row.Controls) { c.BackColor = t.Bg; c.ForeColor = "muted".Equals(c.Tag) ? t.Muted : t.Text; } }
            info.ForeColor = t.Muted;
            ColorBadge();
            bandFilter.BackColor = t.Surface2; bandFilter.ForeColor = t.Text;
            card.BackColor = t.Border;
            foreach (Control c in card.Controls) c.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            Theme.ApplyScrollbars(list, t.IsDark);
            foreach (var c in chips) c.Invalidate();
            header.Invalidate(); list.Invalidate();
        }
    }
}
