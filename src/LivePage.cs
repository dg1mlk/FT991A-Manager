using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Eintrag der Speicherliste im Live-Betrieb.</summary>
    public sealed class MemItem
    {
        public int Channel;
        public string Label, Name, Mode;
        public long FrequencyHz;
        public string Band
        {
            get { return FrequencyHz < 30000000 ? "KW" : FrequencyHz < 54000000 ? "6 m" : FrequencyHz < 148000000 ? "2 m" : "70 cm"; }
        }
    }

    /// <summary>Schieberegler im Theme-Stil. Committed wird beim Loslassen bzw. kurz nach dem Mausrad ausgelöst.</summary>
    public sealed class MiniSlider : Control
    {
        public int Min, Max = 100, Step = 1;
        private int value;
        private bool drag;
        private readonly Timer wheelTimer = new Timer { Interval = 450 };
        public event Action<int> Changing;
        public event Action<int> Committed;

        public MiniSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = 22; Cursor = Cursors.Hand;
            wheelTimer.Tick += (s, e) => { wheelTimer.Stop(); var h = Committed; if (h != null) h(value); };
        }

        public int Value { get { return value; } set { this.value = Math.Max(Min, Math.Min(Max, value)); Invalidate(); } }
        public bool Dragging { get { return drag || wheelTimer.Enabled; } }

        private void SetFromX(int x)
        {
            double f = Math.Max(0, Math.Min(1, (x - 6) / (double)Math.Max(1, Width - 12)));
            int v = Min + (int)Math.Round(f * (Max - Min) / Step) * Step;
            if (v != value) { Value = v; var h = Changing; if (h != null) h(v); }
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (!Enabled) return; drag = true; Focus(); SetFromX(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromX(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (drag) { drag = false; var h = Committed; if (h != null) h(value); } base.OnMouseUp(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!Enabled) return;
            Value = value + (e.Delta > 0 ? Step : -Step);
            var h = Changing; if (h != null) h(value);
            wheelTimer.Stop(); wheelTimer.Start();
        }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            float y = Height / 2f;
            float f = Max > Min ? (value - Min) / (float)(Max - Min) : 0;
            float x = 6 + f * (Width - 12);
            using (var p = new Pen(t.Surface2, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, 6, y, Width - 6, y);
            using (var p = new Pen(Enabled ? t.Accent : t.Muted, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, 6, y, x, y);
            using (var b = new SolidBrush(Enabled ? t.Text : t.Muted)) g.FillEllipse(b, x - 6, y - 6, 12, 12);
        }
    }

    /// <summary>Reiter „Live-Betrieb“: Speicherliste links, Funktionen (ohne Blättern) rechts.</summary>
    public sealed class LivePage : Panel
    {
        private sealed class Row
        {
            public LiveFunc Func;
            public Control Panel; // Zeile (Panel) oder Knopf im Raster
            public Label Name, Value;
            public ModernButton Button;
            public MiniSlider Slider;
        }

        private sealed class Tile
        {
            public LiveFunc Func;
            public Panel Panel;
            public Label Caption, Value;
        }

        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        private readonly List<Row> rows = new List<Row>();
        private readonly List<Tile> tiles = new List<Tile>();
        private readonly List<Panel> cards = new List<Panel>();
        private readonly List<Label> heads = new List<Label>();
        private List<MemItem> memories = new List<MemItem>();
        private string bandFilter = "Alle";
        private int currentChannel = -1;
        private bool liveOn;

        // oben
        private readonly Panel top = new Panel { Dock = DockStyle.Top, Height = 44 };
        public readonly ModernButton BtnLive = new ModernButton(L.T("▶  Live starten"), ButtonKind.Primary);
        private readonly Label lblState = new Label { AutoSize = true, Text = L.T("Live-Betrieb pausiert – der COM-Port ist frei.") };
        private readonly TextBox txtSearch = new TextBox { Width = 200, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f) };
        private readonly Label lblSearch = new Label { AutoSize = true, Text = L.T("Funktion suchen") };

        // links: Speicher
        private readonly Panel left = new Panel { Dock = DockStyle.Left, Width = 330, Padding = new Padding(10) };
        private readonly Label lblMem = new Label { Text = L.T("Speicher"), Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 11f) };
        private readonly FlowLayoutPanel bandBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 28, BorderStyle = BorderStyle.None, IntegralHeight = false };
        private readonly FlowLayoutPanel memButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        private readonly ModernButton btnUp = new ModernButton(L.T("▲  Kanal"));
        private readonly ModernButton btnDown = new ModernButton(L.T("▼  Kanal"));
        private readonly Label lblMemHint = new Label { Dock = DockStyle.Bottom, Height = 34, Text = L.T("Klick = Kanal am Gerät aufrufen"), TextAlign = ContentAlignment.MiddleLeft };
        private readonly Panel leftCard = new Panel { Dock = DockStyle.Left, Width = 362, Padding = new Padding(1) };
        private readonly Panel gap = new Panel { Dock = DockStyle.Left, Width = 12 };

        // rechts: Funktionen
        private readonly Panel right = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly FlowLayoutPanel favBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 70, WrapContents = false };
        private readonly TableLayoutPanel groups = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 4, AutoSize = true };
        /// <summary>Knopf-Raster je Spalte (Schalter und Auswahl), Breite folgt der Spalte.</summary>
        private readonly List<FlowLayoutPanel> chipFlows = new List<FlowLayoutPanel>();
        /// <summary>Platz für den Filter-Block (Bandbreite, IF-Shift) in der Spalte „Filter“.</summary>
        private readonly Panel filterHost = new Panel { Height = 0, Margin = new Padding(0) };

        /// <summary>Spalten des Live-Reiters: Überschrift, dann Funktionen – Regler werden Zeilen, Schalter/Auswahl Knöpfe.</summary>
        private static readonly string[][] ColumnLayout =
        {
            new[] { "Empfang", "AF", "DNRL", "NBL", "AGC", "AMP", "ATT", "DNR", "DNF", "NB" },
            new[] { "Filter", "NAR", "NOTCH", "CONT", "APF" },
            new[] { "Senden", "PWR", "MICG", "MONIL", "PROC", "MICEQ", "VOX", "MONI" },
            new[] { "FM, CW und Anzeige", "SQL", "SPEED", "PITCH", "TONE", "TFREQ", "RPT", "METER", "TUNER", "KEYER", "BKIN", "MOX" },
        };
        /// <summary>Stehen im Filter-Block statt als eigene Zeile.</summary>
        private static readonly string[] InFilterBlock = { "WIDTH", "SHIFT" };
        private readonly ContextMenuStrip choiceMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip rowMenu = new ContextMenuStrip();
        private readonly ToolTip tip = new ToolTip();

        public LiveController Controller;
        public List<string> Favorites = new List<string> { "AF", "METER", "PWR", "MICG", "SQL" };
        public event Action FavoritesChanged;
        public event Action<string> Info;

        public LivePage()
        {
            Dock = DockStyle.Fill;
            choiceMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            rowMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());

            // oben
            BtnLive.Location = new Point(0, 4);
            lblState.Location = new Point(BtnLive.Right + 14, 13);
            top.Controls.Add(BtnLive);
            top.Controls.Add(lblState);
            top.Controls.Add(lblSearch);
            top.Controls.Add(txtSearch);
            top.Resize += (s, e) => { txtSearch.Location = new Point(top.Width - txtSearch.Width, 8); lblSearch.Location = new Point(txtSearch.Left - lblSearch.Width - 8, 12); };
            BtnLive.SizeChanged += (s, e) => lblState.Left = BtnLive.Right + 14;
            txtSearch.TextChanged += (s, e) => ApplySearch();

            // links
            foreach (var b in new[] { "Alle", "KW", "2 m", "70 cm" })
            {
                var btn = new ModernButton(L.T(b), ButtonKind.Tab) { Height = 30, Checked = b == "Alle", Margin = new Padding(0, 0, 2, 0) };
                string band = b;
                btn.Click += (s, e) =>
                {
                    bandFilter = band;
                    foreach (ModernButton x in bandBar.Controls) { x.Checked = x.Text == band; x.Invalidate(); }
                    FillList();
                };
                bandBar.Controls.Add(btn);
            }
            list.DrawItem += DrawMemItem;
            list.MouseClick += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                if (i < 0) return;
                var m = (MemItem)list.Items[i];
                Send("MC" + m.Channel.ToString("000") + ";", L.F("Kanal {0} aufrufen", m.Label) + (string.IsNullOrEmpty(m.Name) ? "" : " (" + m.Name + ")"));
            };
            btnUp.Click += (s, e) => Send("CH0;", L.T("Kanal ▲"));
            btnDown.Click += (s, e) => Send("CH1;", L.T("Kanal ▼"));
            memButtons.Controls.Add(btnUp);
            memButtons.Controls.Add(btnDown);
            left.Controls.Add(list);
            left.Controls.Add(lblMemHint);
            left.Controls.Add(memButtons);
            left.Controls.Add(bandBar);
            left.Controls.Add(lblMem);
            leftCard.Controls.Add(left);
            left.Dock = DockStyle.Fill;

            // rechts
            for (int i = 0; i < 4; i++) groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            var placed = new HashSet<string>(InFilterBlock);
            foreach (var colDef in ColumnLayout) foreach (var k in colDef.Skip(1)) placed.Add(k);
            var rest = LiveFuncs.All.Where(x => !placed.Contains(x.Key)).Select(x => x.Key).ToArray(); // neue Funktionen landen in der letzten Spalte
            for (int col = 0; col < ColumnLayout.Length; col++)
            {
                var def = ColumnLayout[col];
                var keys = def.Skip(1).Concat(col == ColumnLayout.Length - 1 ? rest : new string[0]).Select(LiveFuncs.ByKey).Where(x => x != null).ToList();
                var card = new Panel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10, 6, 10, 8), Margin = new Padding(0, 0, 8, 8) };
                var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
                var head = new Label { Text = L.T(def[0]), AutoSize = true, Font = new Font("Segoe UI Semibold", 9f), Margin = new Padding(0, 2, 0, 4) };
                heads.Add(head);
                inner.Controls.Add(head);
                foreach (var f in keys.Where(x => x.Kind == LiveKind.Level)) inner.Controls.Add(MakeRow(f));
                if (def[0] == "Filter") inner.Controls.Add(filterHost);
                var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0) };
                foreach (var f in keys.Where(x => x.Kind != LiveKind.Level)) chips.Controls.Add(MakeChip(f));
                chipFlows.Add(chips);
                inner.Controls.Add(chips);
                card.Controls.Add(inner);
                cards.Add(card);
                groups.Controls.Add(card, col, 0);
            }
            inner_resize();
            right.Controls.Add(groups);
            right.Controls.Add(favBar);
            right.Resize += (s, e) => inner_resize();

            Controls.Add(right);
            Controls.Add(gap);
            Controls.Add(leftCard);
            Controls.Add(top);
            BuildFavorites();
            SetLive(false, null);
            right.HandleCreated += (s, e) => Theme.ApplyScrollbars(right, Theme.Current.IsDark);
            list.HandleCreated += (s, e) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        }

        private void inner_resize()
        {
            // Spaltenbreite minus Außenabstand (8) und Innenabstand (2 × 10) der Gruppenkarte
            int w = Math.Max(150, (right.ClientSize.Width - SystemInformation.VerticalScrollBarWidth) / 4 - 8 - 20 - 4);
            foreach (var r in rows) if (r.Name != null) r.Panel.Width = w;
            foreach (var c in chipFlows) { c.MaximumSize = new Size(w, 0); c.MinimumSize = new Size(w, 0); }
            filterHost.Width = w;
            foreach (Control c in filterHost.Controls) c.Width = w;
        }

        /// <summary>Filter-Block (Bandbreite, IF-Shift) in die Spalte „Filter“ setzen.</summary>
        public void SetFilter(Control filter)
        {
            filter.Location = Point.Empty;
            filterHost.Controls.Add(filter);
            filterHost.Height = filter.Height + filter.Margin.Bottom;
            inner_resize();
        }

        // ---------------------------------------------------------------- Funktionszeilen

        private Control MakeRow(LiveFunc f)
        {
            var r = new Row { Func = f };
            r.Panel = new Panel { Height = 32, Width = 260, Margin = new Padding(0) };
            r.Name = new Label { Text = f.Label, AutoSize = false, Location = new Point(0, 0), Size = new Size(f.Kind == LiveKind.Level ? 88 : 120, 32), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 9f) };
            tip.SetToolTip(r.Name, f.Hint + (f.ReadCmd != null ? L.T("   (CAT ") + f.ReadCmd + ")" : ""));
            r.Panel.Controls.Add(r.Name);
            if (f.Kind == LiveKind.Choice)
            {
                r.Button = new ModernButton("…") { Height = 26, Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Button.Click += (s, e) => ChoiceClicked(f, r.Button);
                r.Panel.Controls.Add(r.Button);
                r.Panel.Resize += (s, e) => { r.Button.Left = r.Panel.Width - r.Button.Width; r.Button.Top = 3; };
            }
            else if (f.Kind == LiveKind.Level)
            {
                r.Slider = new MiniSlider { Min = f.Min, Max = f.Max, Step = f.Step, Width = 100, Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Value = new Label { AutoSize = false, Width = 52, Height = 32, TextAlign = ContentAlignment.MiddleRight, Text = "…", Font = new Font("Segoe UI Semibold", 9f) };
                r.Slider.Changing += v =>
                {
                    r.Value.Text = f.Display(v.ToString(CultureInfo.InvariantCulture));
                    if (Controller != null && liveOn) Controller.SetLive(f, v.ToString(CultureInfo.InvariantCulture)); // beim Ziehen sofort hören
                };
                r.Slider.Committed += v => SetValue(f, v.ToString(CultureInfo.InvariantCulture));
                r.Panel.Controls.Add(r.Slider);
                r.Panel.Controls.Add(r.Value);
                r.Panel.Resize += (s, e) =>
                {
                    int w = r.Panel.Width;
                    if (w < 250)
                    {
                        // schmale Spalte: Name und Wert oben, Regler darunter über die ganze Breite
                        if (r.Panel.Height != 46) r.Panel.Height = 46;
                        r.Name.SetBounds(0, 0, w - 60, 22);
                        r.Value.SetBounds(w - 58, 0, 58, 22);
                        r.Slider.SetBounds(0, 22, w, 22);
                    }
                    else
                    {
                        if (r.Panel.Height != 32) r.Panel.Height = 32;
                        r.Name.SetBounds(0, 0, 88, 32);
                        r.Value.SetBounds(w - 52, 0, 52, 32);
                        r.Slider.SetBounds(90, 5, Math.Max(60, w - 90 - 52 - 4), 22);
                    }
                };
            }
            else
            {
                r.Value = new Label { AutoSize = false, Width = 140, Height = 32, TextAlign = ContentAlignment.MiddleRight, Text = L.T("🔒 gesperrt"), Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Panel.Controls.Add(r.Value);
                r.Panel.Resize += (s, e) => r.Value.Left = r.Panel.Width - r.Value.Width;
            }
            if (f.Kind != LiveKind.Fixed)
            {
                MouseEventHandler fav = (s, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;
                    rowMenu.Items.Clear();
                    bool isFav = Favorites.Contains(f.Key);
                    rowMenu.Items.Add(isFav ? L.T("☆  Aus den Favoriten entfernen") : L.T("★  Als Favorit oben anzeigen"), null, (s2, e2) => ToggleFavorite(f.Key));
                    foreach (ToolStripItem i in rowMenu.Items) i.ForeColor = Theme.Current.Text;
                    rowMenu.BackColor = Theme.Current.Surface;
                    rowMenu.Show((Control)s, e.Location);
                };
                r.Name.MouseUp += fav;
                r.Panel.MouseUp += fav;
            }
            rows.Add(r);
            return r.Panel;
        }

        /// <summary>
        /// Schalter oder Auswahl als kleiner Knopf im Raster: Ein/Aus zeigt nur den Namen (blau = an),
        /// Auswahl zeigt Name und Wert („AGC AUTO“) und öffnet beim Klick die Liste. MOX bleibt gesperrt.
        /// </summary>
        private Control MakeChip(LiveFunc f)
        {
            var r = new Row { Func = f };
            r.Button = new ModernButton(ChipText(f, null)) { Height = 28, Margin = new Padding(0, 0, 6, 6), AutoSize = false };
            r.Button.Width = ChipWidth(r.Button);
            r.Panel = r.Button;
            tip.SetToolTip(r.Button, f.Hint + (f.ReadCmd != null ? L.T("   (CAT ") + f.ReadCmd + ")" : ""));
            if (f.Kind == LiveKind.Fixed)
            {
                r.Button.Text = f.Label + "  🔒";
                r.Button.Width = ChipWidth(r.Button);
                r.Button.Enabled = false;
            }
            else
            {
                r.Button.Click += (s, e) => ChoiceClicked(f, r.Button);
                r.Button.MouseUp += (s, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;
                    rowMenu.Items.Clear();
                    bool isFav = Favorites.Contains(f.Key);
                    rowMenu.Items.Add(isFav ? L.T("☆  Aus den Favoriten entfernen") : L.T("★  Als Favorit oben anzeigen"), null, (s2, e2) => ToggleFavorite(f.Key));
                    foreach (ToolStripItem i in rowMenu.Items) i.ForeColor = Theme.Current.Text;
                    rowMenu.BackColor = Theme.Current.Surface;
                    rowMenu.Show(r.Button, e.Location);
                };
            }
            rows.Add(r);
            return r.Button;
        }

        /// <summary>Ein/Aus-Schalter (zwei Möglichkeiten OFF/ON) zeigen nur den Namen.</summary>
        private static bool IsSwitch(LiveFunc f)
        {
            return f.Kind == LiveKind.Choice && f.Options.Length == 2 && f.Options.Any(o => o[1] == "OFF");
        }

        private static string ChipText(LiveFunc f, string value)
        {
            if (f.Kind == LiveKind.Fixed || IsSwitch(f)) return f.Label;
            string shown = value == null ? "…" : f.Display(value);
            return f.Key == "TFREQ" || f.Key == "AMP" ? shown : f.Label + "  " + shown; // „67,0 Hz“ bzw. „IPO“/„AMP1“ sagt genug
        }

        private static int ChipWidth(ModernButton b)
        {
            return Math.Max(44, TextRenderer.MeasureText(b.Text, b.Font).Width + 18);
        }

        private void ChoiceClicked(LiveFunc f, Control anchor)
        {
            string cur;
            values.TryGetValue(f.Key, out cur);
            if (f.Options.Length == 2)
            {
                var other = f.Options.FirstOrDefault(o => o[0] != cur) ?? f.Options[0];
                SetValue(f, other[0]);
                return;
            }
            choiceMenu.Items.Clear();
            foreach (var o in f.Options)
            {
                string v = o[0];
                var item = new ToolStripMenuItem(o[1], null, (s, e) => SetValue(f, v)) { Checked = v == cur, ForeColor = Theme.Current.Text };
                choiceMenu.Items.Add(item);
            }
            choiceMenu.BackColor = Theme.Current.Surface;
            choiceMenu.MaximumSize = new Size(300, 420);
            choiceMenu.Show(anchor, new Point(0, anchor.Height));
        }

        private void SetValue(LiveFunc f, string value)
        {
            if (Controller == null || !liveOn)
            {
                Notify(L.T("Live-Betrieb ist pausiert – zuerst „Live starten“."));
                ShowValue(f.Key, values.ContainsKey(f.Key) ? values[f.Key] : null);
                return;
            }
            Controller.Set(f, value);
        }

        private void Send(string cmd, string text)
        {
            if (Controller == null || !liveOn) { Notify(L.T("Live-Betrieb ist pausiert – zuerst „Live starten“.")); return; }
            Controller.Enqueue(cmd, text);
        }

        private void Notify(string s) { var h = Info; if (h != null) h(s); }

        /// <summary>Neuer Wert vom Gerät (oder eben gesetzt).</summary>
        public void ShowValue(string key, string value)
        {
            if (value != null) values[key] = value;
            var t = Theme.Current;
            foreach (var r in rows.Where(x => x.Func.Key == key))
            {
                if (r.Button != null && r.Name == null)
                {
                    // Knopf im Raster
                    if (r.Func.Kind == LiveKind.Fixed) continue;
                    r.Button.Text = ChipText(r.Func, value);
                    r.Button.Width = ChipWidth(r.Button);
                    r.Button.Kind = r.Func.IsOn(value) ? ButtonKind.Primary : ButtonKind.Normal;
                    r.Button.Enabled = value != "?";
                    r.Button.Invalidate();
                }
                else if (r.Button != null)
                {
                    r.Button.Text = r.Func.Display(value);
                    r.Button.Kind = r.Func.IsOn(value) ? ButtonKind.Primary : ButtonKind.Normal;
                    r.Button.Enabled = value != "?";
                    r.Button.Left = r.Panel.Width - r.Button.Width;
                    r.Button.Invalidate();
                }
                else if (r.Slider != null)
                {
                    r.Value.Text = r.Func.Display(value);
                    int v;
                    if (value != null && !r.Slider.Dragging && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) r.Slider.Value = v;
                    r.Slider.Enabled = value != "?";
                }
            }
            foreach (var tl in tiles.Where(x => x.Func.Key == key)) tl.Value.Text = tl.Func.Display(value);
        }

        // ---------------------------------------------------------------- Favoriten

        private void ToggleFavorite(string key)
        {
            if (Favorites.Contains(key)) Favorites.Remove(key);
            else { Favorites.Add(key); if (Favorites.Count > 6) Favorites.RemoveAt(0); }
            BuildFavorites();
            var h = FavoritesChanged; if (h != null) h();
        }

        public void BuildFavorites()
        {
            favBar.Controls.Clear();
            tiles.Clear();
            foreach (var key in Favorites)
            {
                var f = LiveFuncs.ByKey(key);
                if (f == null) continue;
                var tl = new Tile { Func = f };
                tl.Panel = new Panel { Width = 150, Height = 58, Margin = new Padding(0, 0, 10, 0), Cursor = Cursors.Hand, Padding = new Padding(1) };
                tl.Caption = new Label { Text = f.Label, Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.BottomCenter, Font = new Font("Segoe UI", 8.5f) };
                tl.Value = new Label { Text = f.Display(values.ContainsKey(key) ? values[key] : null), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Bahnschrift SemiBold", 13f) };
                tl.Panel.Controls.Add(tl.Value);
                tl.Panel.Controls.Add(tl.Caption);
                tip.SetToolTip(tl.Value, f.Kind == LiveKind.Level ? L.T("Mausrad: Wert ändern   ·   Rechtsklick: Favorit entfernen") : L.T("Klick: umschalten   ·   Rechtsklick: Favorit entfernen"));
                EventHandler click = (s, e) => { if (f.Kind == LiveKind.Choice) ChoiceClicked(f, tl.Panel); };
                MouseEventHandler up = (s, e) => { if (e.Button == MouseButtons.Right) ToggleFavorite(f.Key); };
                MouseEventHandler wheel = (s, e) =>
                {
                    if (f.Kind != LiveKind.Level) return;
                    string cur; int v;
                    if (!values.TryGetValue(f.Key, out cur) || !int.TryParse(cur, out v)) return;
                    v = Math.Max(f.Min, Math.Min(f.Max, v + (e.Delta > 0 ? f.Step : -f.Step)));
                    SetValue(f, v.ToString(CultureInfo.InvariantCulture));
                };
                foreach (Control c in new Control[] { tl.Panel, tl.Caption, tl.Value })
                {
                    c.Click += click; c.MouseUp += up; c.MouseWheel += wheel;
                    c.MouseEnter += (s, e) => tl.Panel.Focus();
                }
                tiles.Add(tl);
                favBar.Controls.Add(tl.Panel);
            }
            var hint = new Label { AutoSize = true, Margin = new Padding(4, 22, 0, 0), Text = L.T("★ Rechtsklick = Favorit") };
            hint.ForeColor = Theme.Current.Muted;
            favBar.Controls.Add(hint);
            ApplyTheme();
        }

        // ---------------------------------------------------------------- Speicher

        public void SetMemories(IEnumerable<MemItem> items)
        {
            memories = items.OrderBy(m => m.Channel).ToList();
            FillList();
        }

        private void FillList()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var m in memories.Where(m => bandFilter == "Alle" || m.Band == bandFilter)) list.Items.Add(m);
            list.EndUpdate();
            lblMemHint.Text = memories.Count == 0 ? L.T("Noch keine Kanäle – „Aus Gerät lesen“ oder eine Sicherung öffnen.") : L.T("Klick = Kanal am Gerät aufrufen") + "   ·   " + L.F("{0} Kanäle", list.Items.Count);
        }

        private void DrawMemItem(object sender, DrawItemEventArgs e)
        {
            var t = Theme.Current;
            if (e.Index < 0) return;
            var m = (MemItem)list.Items[e.Index];
            bool cur = m.Channel == currentChannel;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            Color bg = cur ? t.Selection : sel ? t.Hover : list.BackColor;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds;
            var f1 = new Font("Segoe UI Semibold", 9.5f);
            TextRenderer.DrawText(e.Graphics, m.Label, f1, new Rectangle(r.X + 8, r.Y, 46, r.Height), t.Accent, TextFormatFlags.VerticalCenter);
            string freq = (m.FrequencyHz / 1e6).ToString("0.0000", CultureInfo.GetCultureInfo("de-DE"));
            TextRenderer.DrawText(e.Graphics, freq, list.Font, new Rectangle(r.X + 52, r.Y, 86, r.Height), t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            TextRenderer.DrawText(e.Graphics, m.Name ?? "", list.Font, new Rectangle(r.X + 146, r.Y, r.Width - 190, r.Height), t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, m.Mode, new Font("Segoe UI", 8.5f), new Rectangle(r.Right - 44, r.Y, 40, r.Height), t.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        /// <summary>Aktueller Gerätezustand: Kanal in der Liste hervorheben.</summary>
        public void ShowStatus(RadioStatus s)
        {
            int ch = -1;
            if (s != null && s.Valid && s.State != '0') int.TryParse(s.Channel, out ch);
            if (ch == currentChannel) return;
            currentChannel = ch;
            for (int i = 0; i < list.Items.Count; i++)
                if (((MemItem)list.Items[i]).Channel == ch) { list.TopIndex = Math.Max(0, i - 3); break; }
            list.Invalidate();
        }

        // ---------------------------------------------------------------- Zustand / Theme

        public void SetLive(bool on, string text)
        {
            liveOn = on;
            BtnLive.Text = on ? L.T("⏸  Live pausieren") : L.T("▶  Live starten");
            BtnLive.Kind = on ? ButtonKind.Normal : ButtonKind.Primary;
            BtnLive.Invalidate();
            lblState.Text = text ?? (on ? L.T("● Live – Werte werden laufend vom Gerät gelesen") : L.T("Live-Betrieb pausiert – der COM-Port ist frei."));
            lblState.ForeColor = on ? Theme.Current.Success : Theme.Current.Muted;
            if (!on)
            {
                currentChannel = -1;
                list.Invalidate();
            }
        }

        private void ApplySearch()
        {
            string q = txtSearch.Text.Trim().ToLowerInvariant();
            foreach (var r in rows)
                r.Panel.Visible = q.Length == 0 || r.Func.Label.ToLowerInvariant().Contains(q) || (r.Func.Hint ?? "").ToLowerInvariant().Contains(q);
        }

        /// <summary>Block „Frequenz und Betriebsart“ oben rechts über den Favoriten einsetzen.</summary>
        public void AddTuning(Control tuning)
        {
            right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, Tag = "gap" });
            right.Controls.Add(tuning);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            top.BackColor = t.Bg;
            right.BackColor = groups.BackColor = favBar.BackColor = t.Bg;
            foreach (Control c in right.Controls) if ("gap".Equals(c.Tag)) c.BackColor = t.Bg;
            leftCard.BackColor = t.Border;
            left.BackColor = t.Surface;
            gap.BackColor = t.Bg;
            bandBar.BackColor = memButtons.BackColor = t.Surface;
            list.BackColor = t.RadioStyle ? t.Display : t.Surface;
            list.ForeColor = t.Text;
            lblMem.ForeColor = t.Text;
            lblMemHint.ForeColor = lblSearch.ForeColor = t.Muted;
            txtSearch.BackColor = t.Surface2; txtSearch.ForeColor = t.Text;
            lblState.ForeColor = liveOn ? t.Success : t.Muted;
            foreach (var c in cards) { c.BackColor = t.Surface; foreach (Control ch in c.Controls) ch.BackColor = t.Surface; }
            foreach (var c in chipFlows) c.BackColor = t.Surface;
            filterHost.BackColor = t.Surface;
            foreach (var h in heads) { h.ForeColor = t.Muted; h.BackColor = t.Surface; }
            foreach (var r in rows)
            {
                if (r.Name == null) { r.Button.Invalidate(); continue; } // Knopf im Raster zeichnet sich selbst
                r.Panel.BackColor = t.Surface;
                r.Name.ForeColor = t.Text;
                if (r.Value != null) r.Value.ForeColor = r.Func.Kind == LiveKind.Fixed ? t.Muted : t.Accent;
                if (r.Slider != null) r.Slider.Invalidate();
                if (r.Button != null) r.Button.Invalidate();
            }
            foreach (var tl in tiles)
            {
                tl.Panel.BackColor = Theme.Mix(t.RadioStyle ? t.Display : t.Surface, t.Accent, 0.45f);
                tl.Caption.BackColor = tl.Value.BackColor = t.RadioStyle ? t.Display : t.Surface;
                tl.Caption.ForeColor = t.Muted;
                tl.Value.ForeColor = t.Accent;
            }
            foreach (Control c in favBar.Controls) if (c is Label) c.ForeColor = t.Muted;
            foreach (ModernButton b in bandBar.Controls) b.Invalidate();
            Theme.ApplyScrollbars(right, t.IsDark);
            Theme.ApplyScrollbars(list, t.IsDark);
            list.Invalidate();
        }
    }
}
