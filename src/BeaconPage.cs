using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Bake des internationalen Bakenprojekts (NCDXF/IARU).</summary>
    public sealed class Beacon
    {
        public int Slot;              // 1…18 = Reihenfolge der Sendungen
        public string Call, Country, Itu, Place, Locator;
        public Beacon(int slot, string call, string itu, string country, string place, string locator)
        { Slot = slot; Call = call; Itu = itu; Country = country; Place = place; Locator = locator; }
    }

    /// <summary>
    /// Sendeplan der NCDXF/IARU-Baken (Quelle: ncdxf.org/beacon). 18 Baken senden reihum auf 5 Frequenzen je 10 Sekunden:
    /// Rufzeichen mit 100 W, danach vier Striche mit 100 W, 10 W, 1 W und 0,1 W. Danach wechselt jede Bake auf das nächsthöhere Band,
    /// auf ihrer bisherigen Frequenz beginnt die nächste Bake der Liste. Ein Durchlauf dauert 3 Minuten.
    /// </summary>
    public static class BeaconSchedule
    {
        public static readonly long[] FrequenciesHz = { 14100000, 18110000, 21150000, 24930000, 28200000 };
        public static readonly string[] BandNames = { "20 m", "17 m", "15 m", "12 m", "10 m" };
        public const int SlotSeconds = 10, Count = 18;

        public static readonly Beacon[] All =
        {
            new Beacon(1, "4U1UN", "UN", "Vereinte Nationen", "New York", "FN30AS"),
            new Beacon(2, "VE8AT", "CAN", "Kanada", "Inuvik, NT", "CP38GH"),
            new Beacon(3, "W6WX", "USA", "USA", "Mt. Umunhum, Kalifornien", "CM97BD"),
            new Beacon(4, "KH6RS", "HWA", "Hawaii", "Maui", "BL10TS"),
            new Beacon(5, "ZL6B", "NZL", "Neuseeland", "Masterton", "RE78TW"),
            new Beacon(6, "VK6RBP", "AUS", "Australien", "Rolystone", "OF87AV"),
            new Beacon(7, "JA2IGY", "J", "Japan", "Mt. Asama", "PM84JK"),
            new Beacon(8, "RR9O", "RUS", "Russland", "Nowosibirsk", "NO14KX"),
            new Beacon(9, "VR2B", "HKG", "Hongkong", "Hongkong", "OL72BG"),
            new Beacon(10, "4S7B", "CLN", "Sri Lanka", "Colombo", "MJ96WV"),
            new Beacon(11, "ZS6DN", "AFS", "Südafrika", "Pretoria", "KG33XI"),
            new Beacon(12, "5Z4B", "KEN", "Kenia", "Kimathi", "KI88KV"),
            new Beacon(13, "4X6TU", "ISR", "Israel", "Tel Aviv", "KM72JB"),
            new Beacon(14, "OH2B", "FIN", "Finnland", "Lohja", "KP20EH"),
            new Beacon(15, "CS3B", "MDR", "Madeira", "São Jorge", "IM12JT"),
            new Beacon(16, "LU4AA", "ARG", "Argentinien", "Buenos Aires", "GF05TJ"),
            new Beacon(17, "OA4B", "PRU", "Peru", "Lima", "FH17MW"),
            new Beacon(18, "YV5B", "VEN", "Venezuela", "Caracas", "FK60ND"),
        };

        private static long SlotNumber(DateTime utc) { return (long)Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds / SlotSeconds); }

        /// <summary>Welche Bake sendet gerade auf Frequenz <paramref name="band"/> (0 = 14,100 MHz)?</summary>
        public static Beacon OnAir(int band, DateTime utc)
        {
            int n = (int)(SlotNumber(utc) % Count);
            return All[(Count + n - band) % Count];
        }

        /// <summary>Sekunden bis zum Beginn der nächsten Sendung der Bake auf dem Band; 0 = sendet gerade.</summary>
        public static int SecondsUntil(Beacon b, int band, DateTime utc)
        {
            long slot = SlotNumber(utc);
            int n = (int)(slot % Count);
            int wait = ((b.Slot - 1 + band - n) % Count + Count) % Count;
            if (wait == 0) return 0;
            double inSlot = (utc - DateTime.UnixEpoch).TotalSeconds - slot * SlotSeconds;
            return (int)Math.Ceiling(wait * SlotSeconds - inSlot);
        }

        /// <summary>Restliche Sekunden der laufenden Sendung (1…10).</summary>
        public static int SecondsLeft(DateTime utc)
        {
            double s = (utc - DateTime.UnixEpoch).TotalSeconds;
            return (int)Math.Ceiling(SlotSeconds - (s - Math.Floor(s / SlotSeconds) * SlotSeconds));
        }

        /// <summary>Entfernung und Richtung vom eigenen Locator; false ohne gültigen Locator.</summary>
        public static bool DistanceFromMe(Beacon b, out double km, out double deg)
        {
            km = deg = 0;
            double la, lo, bl, bo;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo)) return false;
            ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
            return true;
        }
    }

    /// <summary>Reiter „Baken“: NCDXF/IARU-Baken, wer gerade auf welcher Frequenz sendet; Klick stellt die Frequenz in CW ein.</summary>
    public sealed class BeaconPage : Panel
    {
        private readonly RigControl rig;
        private int band;
        /// <summary>Für Bildschirmfotos: feste Uhrzeit statt der aktuellen.</summary>
        private DateTime? fixedTime;
        private DateTime Now { get { return fixedTime ?? DateTime.UtcNow; } }

        private readonly Panel nowPanel = new Panel { Dock = DockStyle.Top, Height = 88 };
        private DateTime nextListenerTry = DateTime.MinValue;
        private readonly FlowLayoutPanel bandBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
        private readonly ModernButton[] bandButtons = new ModernButton[5];
        /// <summary>Dauerbaken je Band: 0 = 10 m, 1 = 2 m, 2 = 70 cm.</summary>
        private readonly ModernButton[] extraButtons = new ModernButton[3];
        private int extraBand;
        private static readonly string[] ExtraNames = { "10 m", "2 m", "70 cm" };
        /// <summary>true: Liste der 10-m-Dauerbaken statt NCDXF-Sendeplan.</summary>
        private bool extra;
        private string ncdxfHint = "";
        // Spalten der Dauerbaken: kHz, Rufzeichen, Land, Standort, Locator, Entfernung, Richtung, Betriebsart, Empfang, Leistung
        private static readonly int[] ColX2 = { 14, 90, 180, 300, 450, 530, 620, 690, 780, 850 };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 26 };
        private readonly Label hint = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Panel card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        private readonly FlowLayoutPanel locatorBox = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 200, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        private readonly TextBox locator = new TextBox { Width = 76, BorderStyle = BorderStyle.FixedSingle, CharacterCasing = CharacterCasing.Upper, MaxLength = 6 };
        private readonly Timer tick = new Timer { Interval = 250 };
        private long lastSecond = -1;

        // Spalten: Folge, Rufzeichen, Land, Standort, Locator, Entfernung, Richtung, Betriebsart, Empfang (geschätzt), Gehört (CW-Auswertung), Sendung auf dem gewählten Band
        private static readonly int[] ColX = { 14, 52, 140, 262, 420, 500, 590, 660, 740, 810, 1000 };
        private readonly Digital.BeaconListener listener = new Digital.BeaconListener();
        private readonly System.Collections.Generic.Dictionary<string, Digital.BeaconHearing> heard = new System.Collections.Generic.Dictionary<string, Digital.BeaconHearing>();

        public BeaconPage(RigControl rigControl)
        {
            rig = rigControl;

            // Karten flackerfrei: Doppelpuffer (Panel bietet ihn nur geschützt an)

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(nowPanel, true);
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = new Padding(16, 10, 16, 10);

            bandBar.Controls.Add(MutedLabel(L.T("Band")));
            for (int i = 0; i < 5; i++)
            {
                int k = i;
                var b = new ModernButton(BeaconSchedule.BandNames[i] + "  " + (BeaconSchedule.FrequenciesHz[i] / 1e6).ToString("0.000", CultureInfo.CurrentCulture), ButtonKind.Normal)
                { Width = 120, Height = 30, Margin = new Padding(0, 4, 6, 0) };
                b.Click += (s, e) => SelectBand(k, true);
                bandButtons[i] = b;
                bandBar.Controls.Add(b);
            }
            var dl = MutedLabel(L.T("Dauerbaken")); dl.Margin = new Padding(14, 11, 8, 0);

            bandBar.Controls.Add(dl);

            for (int i = 0; i < 3; i++)

            {

                int k = i;

                var eb = new ModernButton(ExtraNames[i], ButtonKind.Normal) { Height = 30, Margin = new Padding(0, 4, 6, 0) };

                eb.Width = TextRenderer.MeasureText(eb.Text, eb.Font).Width + 28;

                eb.Click += (s, e) => SelectExtra(k);

                extraButtons[i] = eb;

                bandBar.Controls.Add(eb);

            }

            locator.Text = ShortwaveInfo.MyLocator;
            locator.Margin = new Padding(0, 8, 0, 0);
            locatorBox.Controls.Add(locator);
            locatorBox.Controls.Add(new Label { Text = L.T("Mein Locator"), AutoSize = true, Margin = new Padding(0, 11, 6, 0), Tag = "muted" });
            bandBar.Controls.Add(locatorBox);

            FillList();
            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            inner.Controls.Add(hint);
            card.Controls.Add(inner);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            body.Controls.Add(card);
            Controls.Add(body);
            Controls.Add(nowPanel);
            Controls.Add(bandBar);

            hint.Text = ncdxfHint = "  " + L.T("Jede Bake: Rufzeichen und Strich mit 100 W, dann Striche mit 10 W, 1 W und 0,1 W – je 10 Sekunden, alle 3 Minuten")
                 + "   ·   " + L.T("Gehört: Auswertung des USB-Audios, Kästchen = hörbare Striche 100 W … 0,1 W")+ "   ·   " + L.T("Klick = Frequenz in CW einstellen") + "   ·   " + L.T("Daten: NCDXF/IARU (www.ncdxf.org)");

            header.Paint += PaintHeader;

            header.MouseClick += (s, e) => SortBy(HeaderColumn(e.X));


            header.Cursor = Cursors.Hand;
            nowPanel.Paint += PaintNow;
            nowPanel.MouseClick += (s, e) => { int i = NowIndex(e.Location); if (i >= 0) SelectBand(i, true); };
            nowPanel.Resize += (s, e) => nowPanel.Invalidate();
            nowPanel.Cursor = Cursors.Hand;
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) => { if (list.IndexFromPoint(e.Location) >= 0) { if (extra) TuneExtra(); else Tune(); } };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { if (extra) TuneExtra(); else Tune(); } };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            locator.TextChanged += (s, e) =>
            {
                double la, lo;
                bool okLoc = locator.Text.Length == 0 || ShortwaveInfo.LocatorToLatLon(locator.Text, out la, out lo);
                locator.ForeColor = okLoc ? Theme.Current.Text : Theme.Current.Danger;
                if (okLoc) { ShortwaveInfo.MyLocator = locator.Text; list.Invalidate(); }
            };
            VisibleChanged += (s, e) =>
            {
                tick.Enabled = Visible;
                if (Visible) { string l = ShortwaveInfo.MyLocator; if (l != locator.Text && !locator.Focused) locator.Text = l; }
            };
            tick.Tick += (s, e) =>
            {
                long sec = (long)(Now - DateTime.UnixEpoch).TotalSeconds;
                if (sec == lastSecond) return;
                lastSecond = sec;
                // ruhig zeichnen: jede Sekunde nur Karten (doppelt gepuffert) und Countdown-Spalte, die ganze Liste beim Bakenwechsel

                if (!extra)

                {

                    nowPanel.Invalidate();

                    if (sec % BeaconSchedule.SlotSeconds == 0) { if (sortCol >= 8) FillList(); else list.Invalidate(); }

                    else { var cx = Columns(list.ClientSize.Width); list.Invalidate(new Rectangle(cx[10], 0, list.ClientSize.Width - cx[10], list.ClientSize.Height)); }

                }

                else if (sec % 10 == 0) list.Invalidate();
                UpdateListener();
            };
            listener.Heard += (slot, res) => { try { BeginInvoke((Action)(() => OnHeard(slot, res))); } catch (InvalidOperationException) { } };
            SelectBand(0, false);
        }

        private void SelectBand(int i, bool tune)
        {
            if (extra) ShowNcdxf();
            band = i;
            if (sortCol >= 8) FillList();
            for (int k = 0; k < 5; k++) { bandButtons[k].Kind = k == i ? ButtonKind.Primary : ButtonKind.Normal; bandButtons[k].Invalidate(); }
            header.Invalidate(); nowPanel.Invalidate(); list.Invalidate();
            if (tune) Tune();
        }

        private void ShowNcdxf()
        {
            extra = false;
            foreach (var eb in extraButtons) { eb.Kind = ButtonKind.Normal; eb.Invalidate(); }
            nowPanel.Visible = true;
            sortCol = -1; FillList();
            hint.Text = ncdxfHint;
        }

        /// <summary>Liste der Dauerbaken eines Bands (eigene Frequenzen, senden ohne Zeitplan).</summary>
        private void SelectExtra(int which)
        {
            extra = true;
            for (int k = 0; k < 5; k++) { bandButtons[k].Kind = ButtonKind.Normal; bandButtons[k].Invalidate(); }
            extraBand = which;

            for (int k = 0; k < 3; k++) { extraButtons[k].Kind = k == which ? ButtonKind.Primary : ButtonKind.Normal; extraButtons[k].Invalidate(); }
            nowPanel.Visible = false;
            sortCol = -1; FillList();
            hint.Text = "  " + L.T("Dauerbaken senden ohne Zeitplan auf eigener Frequenz") + "   ·   " + L.T("Klick = Frequenz in CW einstellen") + "   ·   "
                + (which == 0 ? L.T("Daten: RSGB-Bakenliste, Stand 25.10.2026") : L.T("Empfang: Schätzung für Normalbedingungen (Troposphäre) nach Entfernung") + "   ·   " + VhfBeacons.Source);
            header.Invalidate(); list.Invalidate();
        }

        private void TuneExtra()
        {
            var b = list.SelectedItem as TenMeterBeacon;
            if (b == null) return;
            rig.Tune(b.Hz, "CW-U", b.Call);
        }

        private void Tune()
        {
            rig.Tune(BeaconSchedule.FrequenciesHz[band], "CW-U", L.F("Baken {0}", BeaconSchedule.BandNames[band]));
            nowPanel.Invalidate();
        }

        // ------------------------------------------------------------ Darstellung

        private Rectangle NowRect(int i)
        {
            int gap = 8, w = (nowPanel.Width - gap * 4) / 5;
            return new Rectangle(i * (w + gap), 6, w, nowPanel.Height - 12);
        }

        private int NowIndex(Point p)
        {
            for (int i = 0; i < 5; i++) if (NowRect(i).Contains(p)) return i;
            return -1;
        }

        private void PaintNow(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            var now = Now;
            int left = BeaconSchedule.SecondsLeft(now);
            long rf = rig.CurrentFrequencyHz;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var small = new Font("Segoe UI", 8.5f))
            using (var call = new Font("Bahnschrift", 15f, FontStyle.Bold))
            using (var place = new Font("Segoe UI", 9f))
                for (int i = 0; i < 5; i++)
                {
                    var r = NowRect(i);
                    var b = BeaconSchedule.OnAir(i, now);
                    bool sel = i == band, tuned = rf > 0 && Math.Abs(rf - BeaconSchedule.FrequenciesHz[i]) < 1000;
                    using (var br = new SolidBrush(sel ? Theme.Mix(t.Surface, t.Accent, 0.16f) : t.Surface)) e.Graphics.FillRectangle(br, r);
                    using (var pen = new Pen(sel ? t.Accent : t.Border)) e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                    var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                    string head = BeaconSchedule.BandNames[i] + "  ·  " + (BeaconSchedule.FrequenciesHz[i] / 1e3).ToString("#,##0", CultureInfo.GetCultureInfo("de-DE")) + " kHz" + (tuned ? "  ·  " + (listener.Running ? L.T("hört mit") : L.T("eingestellt")) : "");
                    TextRenderer.DrawText(e.Graphics, head, small, new Rectangle(r.X + 10, r.Y + 6, r.Width - 20, 16), tuned ? t.Success : t.Muted, flags);
                    TextRenderer.DrawText(e.Graphics, b.Call, call, new Rectangle(r.X + 10, r.Y + 22, r.Width - 20, 28), sel ? t.Accent : t.Text, flags);
                    TextRenderer.DrawText(e.Graphics, L.T(b.Country) + ", " + L.T(b.Place), place, new Rectangle(r.X + 10, r.Y + 50, r.Width - 20, 18), t.Muted, flags);
                    // Fortschritt der 10-Sekunden-Sendung
                    int pw = (int)((r.Width - 2) * (BeaconSchedule.SlotSeconds - left + 1) / (double)BeaconSchedule.SlotSeconds);
                    using (var br = new SolidBrush(t.Success)) e.Graphics.FillRectangle(br, r.X + 1, r.Bottom - 4, Math.Min(pw, r.Width - 2), 3);
                }
        }

        private int[] Columns(int width)
        {
            var x = (int[])ColX.Clone();
            x[10] = Math.Max(x[9] + 150, width - 190);
            return x;
        }

        // ------------------------------------------------------------ Sortieren (Klick auf Spaltenkopf)

        private int sortCol = -1;
        private bool sortDesc;

        private string Arrow(int col) { return col == sortCol ? (sortDesc ? "  ▼" : "  ▲") : ""; }

        private int HeaderColumn(int mx)
        {
            var x = extra ? ColX2 : Columns(header.Width);
            for (int i = x.Length - 1; i >= 0; i--) if (mx >= x[i]) return i;
            return -1;
        }

        /// <summary>Erster Klick: aufsteigend, zweiter Klick: absteigend.</summary>
        private void SortBy(int col)
        {
            if (col < 0) return;
            if (col == sortCol) sortDesc = !sortDesc; else { sortCol = col; sortDesc = false; }
            FillList();
        }

        private void FillList()
        {
            System.Collections.Generic.IEnumerable<object> items = !extra ? BeaconSchedule.All
                : extraBand == 0 ? TenMeterBeacons.All : extraBand == 1 ? VhfBeacons.TwoMeter : VhfBeacons.SeventyCm;
            if (sortCol >= 0)
            {
                var keyed = items.Select(o => new { o, k = SortKey(o, sortCol) }).ToList();
                var cmp = Comparer<object>.Create((a, b) => a is string sa && b is string sb ? string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase) : Comparer<object>.Default.Compare(a, b));
                items = (sortDesc ? keyed.OrderByDescending(p => p.k, cmp) : keyed.OrderBy(p => p.k, cmp)).Select(p => p.o).ToList();
            }
            object sel = list.SelectedItem;
            list.BeginUpdate(); list.Items.Clear(); foreach (var o in items) list.Items.Add(o); list.EndUpdate();
            if (sel != null && list.Items.Contains(sel)) list.SelectedItem = sel;
            header.Invalidate(); list.Invalidate();
        }

        private double Dist(string loc, bool bearing)
        {
            double la, lo, bl, bo, km, deg;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(loc, out bl, out bo)) return double.MaxValue;
            ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
            return bearing ? deg : km;
        }

        private object SortKey(object o, int col)
        {
            var b = o as Beacon;
            if (b != null)
                switch (col)
                {
                    case 0: return (double)b.Slot;
                    case 1: return b.Call;
                    case 2: return L.T(b.Country);
                    case 3: return L.T(b.Place);
                    case 4: return b.Locator;
                    case 5: return Dist(b.Locator, false);
                    case 6: return Dist(b.Locator, true);
                    case 8: return (double)QualityOf(b, band, Now);
                    case 9: { Digital.BeaconHearing h; return heard.TryGetValue(b.Call + "|" + band, out h) ? (double)h.Dashes : -1.0; }
                    case 10: return (double)BeaconSchedule.SecondsUntil(b, band, Now);
                    default: return 0.0;
                }
            var c = (TenMeterBeacon)o;
            switch (col)
            {
                case 0: return c.Khz;
                case 1: return c.Call;
                case 2: return L.T(c.Country);
                case 3: return c.Place;
                case 4: return c.Locator;
                case 5: return Dist(c.Locator, false);
                case 6: return Dist(c.Locator, true);
                case 7: return c.Mode;
                case 8:
                {
                    double km = Dist(c.Locator, false);
                    if (km == double.MaxValue) return -1.0;
                    if (c.Khz > 100000) return (double)Propagation.VhfScore(km);
                    double la, lo, bl, bo;
                    ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo); ShortwaveInfo.LocatorToLatLon(c.Locator, out bl, out bo);
                    return (double)Propagation.Score(c.Khz / 1000.0, la, lo, bl, bo, Now);
                }
                case 9: { double w; return double.TryParse((c.Power ?? "").Split('–')[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out w) ? w : -1.0; }
                default: return 0.0;
            }
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(Theme.Mix(t.Surface, t.Surface2, 0.6f));
            var x = Columns(header.Width);
            if (extra)
            {
                string[] t2 = { "kHz", L.T("Rufzeichen"), L.T("Land"), L.T("Standort"), "Locator", L.T("Entfernung"), L.T("Richtung"), L.T("Betriebsart"), L.T("Empfang"), L.T("Leistung") };
                using (var f2 = new Font("Segoe UI Semibold", 9f))
                    for (int i = 0; i < t2.Length; i++)
                        TextRenderer.DrawText(e.Graphics, t2[i] + Arrow(i), f2, new Rectangle(ColX2[i], 0, (i + 1 < ColX2.Length ? ColX2[i + 1] : header.Width) - ColX2[i], 26), t.Muted,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                return;
            }
            string[] titles = { "#", L.T("Rufzeichen"), L.T("Land"), L.T("Standort"), "Locator", L.T("Entfernung"), L.T("Richtung"), L.T("Betriebsart"), L.T("Empfang"), L.T("Gehört"), L.F("Sendung auf {0}", BeaconSchedule.BandNames[band]) };
            using (var f = new Font("Segoe UI Semibold", 9f))
                for (int i = 0; i < titles.Length; i++)
                    TextRenderer.DrawText(e.Graphics, titles[i] + Arrow(i), f, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i], 26), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            if (extra) { DrawExtraRow(e); return; }
            var t = Theme.Current;
            var b = (Beacon)list.Items[e.Index];
            var now = Now;
            int wait = BeaconSchedule.SecondsUntil(b, band, now);
            bool onAir = wait == 0;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var bg = sel ? t.Selection : onAir ? Theme.Mix(t.Surface, t.Success, 0.16f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var x = Columns(e.Bounds.Width);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - 8, r.Height), color, flags);
            cell(0, b.Slot.ToString(CultureInfo.InvariantCulture), t.Muted, null);
            using (var bold = new Font("Bahnschrift", 10.5f, FontStyle.Bold)) cell(1, b.Call, onAir ? t.Success : t.Text, bold);
            cell(2, L.T(b.Country), t.Text, null);
            cell(3, L.T(b.Place), t.Muted, null);
            cell(4, b.Locator.Substring(0, 4) + b.Locator.Substring(4).ToLowerInvariant(), t.Muted, null);
            double km, deg;
            if (BeaconSchedule.DistanceFromMe(b, out km, out deg))
            {
                cell(5, Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture) + " km", t.Text, null);
                cell(6, Math.Round(deg) + "°", t.Text, null);
            }
            else { cell(5, "–", t.Muted, null); cell(6, "–", t.Muted, null); }
            cell(7, "CW", t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[8], r.Y, 40, r.Height), QualityOf(b, band, now), t.Muted);
            DrawHeard(e.Graphics, new Rectangle(r.X + x[9], r.Y, x[10] - x[9] - 8, r.Height), b);
            if (onAir)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(t.Success)) e.Graphics.FillEllipse(br, r.X + x[10], r.Y + r.Height / 2 - 4, 8, 8);
                var rr = new Rectangle(r.X + x[10] + 14, r.Y, r.Width - x[10] - 14, r.Height);
                TextRenderer.DrawText(e.Graphics, L.F("sendet jetzt (noch {0} s)", BeaconSchedule.SecondsLeft(now)), list.Font, rr, t.Success, flags);
            }
            else cell(10, L.F("in {0}:{1:00} min", wait / 60, wait % 60), t.Muted, null);
        }

        /// <summary>Geschätzte Empfangsqualität 0–4 der Bake auf dem gewählten Band (100 W), -1 ohne eigenen Locator.</summary>
        private static int QualityOf(Beacon b, int band, DateTime utc)
        {
            double la, lo, bl, bo;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo)) return -1;
            return Propagation.Score(BeaconSchedule.FrequenciesHz[band] / 1e6, la, lo, bl, bo, utc);
        }

        private void DrawExtraRow(DrawItemEventArgs e)
        {
            var t = Theme.Current;
            var b = (TenMeterBeacon)list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            long rf = rig.CurrentFrequencyHz;
            bool tuned = rf > 0 && Math.Abs(rf - b.Hz) < 300;
            var bg = sel ? t.Selection : tuned ? Theme.Mix(t.Surface, t.Success, 0.16f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var r = e.Bounds; var x = ColX2;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - 8, r.Height), color, flags);
            cell(0, b.Khz.ToString("#,##0.0", CultureInfo.CurrentCulture), t.Text, null);
            using (var bold = new Font("Bahnschrift", 10.5f, FontStyle.Bold)) cell(1, b.Call, tuned ? t.Success : t.Text, bold);
            cell(2, L.T(b.Country), t.Text, null);
            cell(3, b.Place, t.Muted, null);
            cell(4, b.Locator.Length > 4 ? b.Locator.Substring(0, 4) + b.Locator.Substring(4).ToLowerInvariant() : b.Locator, t.Muted, null);
            double la, lo, bl = 0, bo = 0, km, deg;
            bool hasLoc = ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) && ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo);
            int q = -1;
            if (hasLoc)
            {
                ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
                cell(5, Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture) + " km", t.Text, null);
                cell(6, Math.Round(deg) + "°", t.Text, null);
                q = b.Khz > 100000 ? Propagation.VhfScore(km) : Propagation.Score(b.Khz / 1000.0, la, lo, bl, bo, Now);
            }
            else { cell(5, "–", t.Muted, null); cell(6, "–", t.Muted, null); }
            cell(7, b.Mode, t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[8], r.Y, 40, r.Height), q, t.Muted);
            cell(9, b.Power.Length > 0 ? b.Power + " W" : L.T("wechselnd"), t.Muted, null);
        }

        // ------------------------------------------------------------ Mithören (CW-Auswertung)

        /// <summary>Auswertung läuft, solange der Reiter sichtbar ist und der FT-991A auf einer Bakenfrequenz steht.</summary>
        private void UpdateListener()
        {
            if (fixedTime != null) return;
            bool want = Visible && TunedBand() >= 0;
            if (want && !listener.Running && DateTime.UtcNow >= nextListenerTry)

            {

                listener.Start();

                if (!listener.Running) nextListenerTry = DateTime.UtcNow.AddSeconds(30); // kein USB-Audio: nicht jede Sekunde neu suchen

            }
            else if (!want && listener.Running) listener.Stop();
        }

        private int TunedBand()
        {
            long rf = rig.CurrentFrequencyHz;
            for (int i = 0; i < 5; i++) if (rf > 0 && Math.Abs(rf - BeaconSchedule.FrequenciesHz[i]) < 1000) return i;
            return -1;
        }

        private void OnHeard(DateTime slot, Digital.BeaconHearing res)
        {
            int b = TunedBand();
            if (b < 0) return;
            var bc = BeaconSchedule.OnAir(b, slot.AddSeconds(1));
            heard[bc.Call + "|" + b] = res;
            list.Invalidate();
        }

        /// <summary>Vier Kästchen für 100 W, 10 W, 1 W, 0,1 W und das dekodierte Rufzeichen (grün, wenn es passt).</summary>
        private void DrawHeard(Graphics g, Rectangle r, Beacon b)
        {
            var t = Theme.Current;
            Digital.BeaconHearing h;
            if (!heard.TryGetValue(b.Call + "|" + band, out h)) return;
            int x = r.X, y = r.Y + r.Height / 2 - 5;
            for (int i = 0; i < 4; i++)
                using (var br = new SolidBrush(i < h.Dashes ? (i == 0 ? t.Success : i == 1 ? Color.FromArgb(150, 200, 70) : i == 2 ? Color.FromArgb(239, 170, 40) : Color.FromArgb(226, 90, 70)) : Color.FromArgb(60, t.Muted)))
                    g.FillRectangle(br, x + i * 9, y, 7, 10);
            bool match = h.Decoded.Replace(" ", "").IndexOf(b.Call, StringComparison.OrdinalIgnoreCase) >= 0;
            string txt = h.Heard ? (h.Decoded.Length > 0 ? h.Decoded : "?") + "  " + h.SlotUtc.ToString("HH:mm", CultureInfo.InvariantCulture) : L.T("nichts gehört") + "  " + h.SlotUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
            TextRenderer.DrawText(g, txt, list.Font, new Rectangle(x + 42, r.Y, r.Width - 42, r.Height), match ? t.Success : t.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private static Label MutedLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 11, 8, 0), Tag = "muted" };
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg; ForeColor = t.Text;
            nowPanel.BackColor = t.Bg; bandBar.BackColor = locatorBox.BackColor = t.Bg;
            card.BackColor = t.Border;
            foreach (Control inner in card.Controls) inner.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            locator.BackColor = t.Surface2; locator.ForeColor = t.Text;
            foreach (Control c in Controls) ColorMuted(c, t);
            Theme.ApplyScrollbars(list, t.IsDark);
            foreach (var b in bandButtons) b.Invalidate();
            header.Invalidate(); list.Invalidate(); nowPanel.Invalidate();
        }

        private static void ColorMuted(Control c, Theme t)
        {
            if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (Control ch in c.Controls) ColorMuted(ch, t);
        }

        /// <summary>Für Bildschirmfotos: feste Zeit (Sekunde 4 einer Sendung).</summary>
        public void Demo()
        {
            fixedTime = new DateTime(2026, 12, 13, 14, 0, 34, DateTimeKind.Utc);
            SelectBand(0, false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tick.Dispose();
            base.Dispose(disposing);
        }
    }
}
