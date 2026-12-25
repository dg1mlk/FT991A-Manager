using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Reiter „KW-Hörplan“: Kurzwellensendungen nach Sprache (EiBi), Klick stellt die Frequenz in AM ein.</summary>
    public sealed class KwSchedulePage : Panel
    {
        private readonly RigControl rig;
        private List<Broadcast> all = new List<Broadcast>();
        private string source = "";
        private bool downloading, autoChecked;

        /// <summary>Beim ersten Öffnen veralteten Plan selbst nachladen (aus im Demo-/Bildschirmfoto-Modus).</summary>
        public bool AutoUpdate = true;

        private readonly ModernCombo bandFilter = new ModernCombo { Width = 118 };
        private readonly ModernCombo langFilter = new ModernCombo { Width = 150, MaxDropDownItems = 24 };
        /// <summary>Land des Senderstandorts (aus der EiBi-Standortliste, sonst Land der Station).</summary>
        private readonly ModernCombo countryFilter = new ModernCombo { Width = 170, MaxDropDownItems = 24 };
        private readonly List<string> countryCodes = new List<string>();
        private readonly Dictionary<Broadcast, string> txCountry = new Dictionary<Broadcast, string>();
        private readonly Dictionary<Broadcast, string> siteNames = new Dictionary<Broadcast, string>();
        private bool fillingCountries;
        private readonly TextBox search = new TextBox { Width = 130, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f) };
        private readonly CheckBox onlyNow = new CheckBox { Text = L.T("nur jetzt auf Sendung"), AutoSize = true, Margin = new Padding(8, 8, 0, 0), FlatStyle = FlatStyle.Flat };
        private readonly ModernButton refresh = new ModernButton(L.T("Aktualisieren"));
        private readonly Label state = new Label { AutoSize = true, Margin = new Padding(12, 9, 0, 0) };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 26 };
        private readonly Label hint = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Panel card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        /// <summary>Angaben zur gewählten Sendung: Standort, Leistung, Entfernung/Richtung, Sprachen, Ziel, Gültigkeit.</summary>
        private readonly Panel detail = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12, 6, 12, 4) };
        private readonly Label detailTitle = new Label { Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI Semibold", 9.5f), AutoEllipsis = true };
        private readonly Label detailText = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        private readonly FlowLayoutPanel locatorBox = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 190, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        private readonly TextBox locator = new TextBox { Width = 76, BorderStyle = BorderStyle.FixedSingle, CharacterCasing = CharacterCasing.Upper, MaxLength = 6 };
        private readonly ToolTip rowTip = new ToolTip { InitialDelay = 600, AutoPopDelay = 15000 };
        private int tipIndex = -1;
        private readonly Timer minuteTimer = new Timer { Interval = 30000 };
        private readonly FlowLayoutPanel stateRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, WrapContents = false };
        private string tunedKey = "";
        private long shownFrequency = -1;

        // Spalten: Status, UTC, Ortszeit, Frequenz, Band, Sender, Standort, Restzeit, Tage, Land, Ziel, Empfang (geschätzt), WebSDR
        private static readonly int[] ColX = { 10, 30, 132, 258, 336, 396, 0, 0, 0, 0, 0, 0, 0 };
        private const int ColWebSdr = 12;

        public KwSchedulePage(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = new Padding(16, 10, 16, 10);

            bandFilter.Items.Add(L.T("Alle Bänder"));
            bandFilter.Items.AddRange(ShortwaveSchedule.BandNames);
            bandFilter.SelectedIndex = 0;
            langFilter.Items.Add(L.T("Alle Sprachen"));
            foreach (var l in ShortwaveSchedule.LanguageChoices) langFilter.Items.Add(L.T(l[1]));
            int li = Array.FindIndex(ShortwaveSchedule.LanguageChoices, l => l[0] == ShortwaveSchedule.DefaultLanguage());
            langFilter.SelectedIndex = li + 1;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false };
            top.Controls.Add(MutedLabel(L.T("Sprache")));
            langFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(langFilter);
            top.Controls.Add(MutedLabel(L.T("Land")));
            countryFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(countryFilter);
            top.Controls.Add(MutedLabel("Band"));
            bandFilter.Margin = new Padding(0, 4, 12, 0); top.Controls.Add(bandFilter);
            search.PlaceholderText = L.T("Sender, Land, kHz");
            top.Controls.Add(MutedLabel(L.T("Suchen")));
            search.Margin = new Padding(0, 6, 8, 0); top.Controls.Add(search);
            top.Controls.Add(onlyNow);
            refresh.Margin = new Padding(16, 1, 0, 0); top.Controls.Add(refresh);
            state.Margin = new Padding(0, 6, 0, 0);
            stateRow.Controls.Add(state); // eigene Zeile: oben wäre der Text abgeschnitten

            var inner = new Panel { Dock = DockStyle.Fill };
            locator.Text = ShortwaveInfo.MyLocator;
            locator.Margin = new Padding(0, 4, 0, 0);
            locatorBox.Controls.Add(locator);
            locatorBox.Controls.Add(new Label { Text = L.T("Mein Locator"), AutoSize = true, Margin = new Padding(0, 7, 6, 0), Tag = "muted" });
            detail.Controls.Add(detailText);
            detail.Controls.Add(detailTitle);
            detail.Controls.Add(locatorBox);
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            inner.Controls.Add(detail);
            inner.Controls.Add(hint);
            card.Controls.Add(inner);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
            body.Controls.Add(card);
            Controls.Add(body);
            Controls.Add(stateRow);
            Controls.Add(top);

            hint.Text = "  " + RigProfiles.Brand(L.T("Klick auf eine Sendung = Frequenz in AM am FT-991A einstellen")) + "   ·   " + L.T("Zeiten in UTC und Ortszeit") + "   ·   " + L.T("Daten: EiBi (www.eibispace.de)");

            header.Paint += PaintHeader;
            list.SelectedIndexChanged += (s, e) => ShowDetail(list.SelectedItem as Broadcast);
            list.MouseMove += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                list.Cursor = i >= 0 && OnWebSdr(e.X) ? Cursors.Hand : Cursors.Default;
                if (i == tipIndex) return;
                tipIndex = i;
                if (i < 0) { rowTip.SetToolTip(list, ""); return; }
                string title;
                string text = DetailText((Broadcast)list.Items[i], out title);
                rowTip.SetToolTip(list, title + "\n" + text.Replace("   ·   ", "\n"));
            };
            list.MouseLeave += (s, e) => { tipIndex = -1; rowTip.SetToolTip(list, ""); };
            locator.TextChanged += (s, e) =>
            {
                double la, lo;
                bool okLoc = locator.Text.Length == 0 || ShortwaveInfo.LocatorToLatLon(locator.Text, out la, out lo);
                locator.ForeColor = okLoc ? Theme.Current.Text : Theme.Current.Danger;
                if (okLoc) { ShortwaveInfo.MyLocator = locator.Text; ShowDetail(list.SelectedItem as Broadcast); }
            };
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) =>
            {
                int i = list.IndexFromPoint(e.Location);
                if (i < 0) return;
                if (OnWebSdr(e.X)) Shell.Open(WebSdrUrl((Broadcast)list.Items[i])); else TuneTo((Broadcast)list.Items[i]);
            };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && list.SelectedItem is Broadcast b) TuneTo(b); };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            bandFilter.SelectedIndexChanged += (s, e) => ApplyFilter();
            langFilter.SelectedIndexChanged += (s, e) => { FillCountries(); ApplyFilter(); };
            countryFilter.SelectedIndexChanged += (s, e) => { if (!fillingCountries) ApplyFilter(); };
            search.TextChanged += (s, e) => ApplyFilter();
            onlyNow.CheckedChanged += (s, e) => ApplyFilter();
            refresh.Click += (s, e) => Download();
            minuteTimer.Tick += (s, e) => { if (onlyNow.Checked) ApplyFilter(); else list.Invalidate(); };
            minuteTimer.Start();
            // Nur neu zeichnen, wenn sich die Gerätefrequenz geändert hat (Status kommt mehrmals pro Sekunde – sonst flimmert die Liste)
            rig.StatusChanged += st =>
            {
                long f = st != null && st.Valid ? st.FrequencyHz : 0;
                if (f == shownFrequency) return;
                shownFrequency = f;
                BeginInvokeSafe(() => list.Invalidate());
            };
            VisibleChanged += (s, e) =>
            {
                if (!Visible || autoChecked) return;
                autoChecked = true;
                if (AutoUpdate && ShortwaveSchedule.CacheOutdated()) Download();
            };

            Reload();
            ShowDetail(null);
        }

        /// <summary>Gespeicherten bzw. mitgelieferten Plan anzeigen.</summary>
        private void Reload()
        {
            all = ShortwaveSchedule.Load(out source);
            txCountry.Clear();
            siteNames.Clear();
            FillCountries();
            ApplyFilter();
        }

        private async void Download()
        {
            if (downloading) return;
            downloading = true;
            refresh.Enabled = false;
            ShowState(L.T("Sendeplan wird geladen …"), Theme.Current.Muted);
            try
            {
                int n = await ShortwaveSchedule.DownloadAsync();
                if (IsDisposed) return;
                downloading = false; // vor Reload, sonst bleibt „Sendeplan wird geladen …“ stehen
                Reload();
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                ShowState(L.T("Laden fehlgeschlagen") + ": " + ex.Message, Theme.Current.Danger);
                downloading = false; refresh.Enabled = true;
                return;
            }
            downloading = false; refresh.Enabled = true;
        }

        /// <summary>Land, von dem aus gesendet wird: Standortland laut EiBi, sonst Land der Station.</summary>
        private string TxCountry(Broadcast b)
        {
            string c;
            if (txCountry.TryGetValue(b, out c)) return c;
            var site = ShortwaveInfo.SiteOf(b);
            c = site != null ? site.Country : b.Itu;
            txCountry[b] = c;
            return c;
        }

        /// <summary>Länderauswahl passend zur Sprache füllen (mit Anzahl der Sendungen), Auswahl behalten.</summary>
        private void FillCountries()
        {
            var now = DateTime.UtcNow;
            string keep = countryFilter.SelectedIndex > 0 && countryFilter.SelectedIndex <= countryCodes.Count ? countryCodes[countryFilter.SelectedIndex - 1] : null;
            string lang = SelectedLanguage;
            var groups = all.Where(b => b.ActiveInSeason(now) && !b.Expired(now) && b.HasLanguage(lang))
                .GroupBy(TxCountry).Select(g => new { Code = g.Key, Name = ShortwaveInfo.CountryName(g.Key), Count = g.Count() })
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            fillingCountries = true;
            countryFilter.BeginUpdate();
            countryFilter.Items.Clear();
            countryCodes.Clear();
            countryFilter.Items.Add(L.T("Alle Länder"));
            foreach (var g in groups) { countryCodes.Add(g.Code); countryFilter.Items.Add(g.Name + "  (" + g.Count + ")"); }
            int i = keep != null ? countryCodes.IndexOf(keep) : -1;
            countryFilter.SelectedIndex = i >= 0 ? i + 1 : 0;
            countryFilter.EndUpdate();
            fillingCountries = false;
        }

        private void ApplyFilter()
        {
            var now = DateTime.UtcNow;
            string band = bandFilter.SelectedIndex > 0 ? Convert.ToString(bandFilter.SelectedItem) : null;
            string lang = SelectedLanguage;
            string country = countryFilter.SelectedIndex > 0 && countryFilter.SelectedIndex <= countryCodes.Count ? countryCodes[countryFilter.SelectedIndex - 1] : null;
            string q = search.Text.Trim();
            var wanted = all.Where(b => b.ActiveInSeason(now) && !b.Expired(now)
                                   && b.HasLanguage(lang)
                                   && (country == null || TxCountry(b) == country)
                                   && (band == null || b.Band == band)
                                   && (q.Length == 0 || b.Station.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || b.Khz.ToString(CultureInfo.InvariantCulture).StartsWith(q)
                                       || string.Equals(b.Itu, q, StringComparison.OrdinalIgnoreCase) || b.Target.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                                       || (q.Length >= 3 && ShortwaveInfo.CountryName(b.Itu).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0)
                                       || (q.Length >= 3 && SiteName(b).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))
                                   && (!onlyNow.Checked || b.OnAir(now))).ToList();
            var selected = list.SelectedItem as Broadcast;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(wanted.Cast<object>().ToArray());
            if (selected != null) { int i = wanted.FindIndex(b => b.Key == selected.Key); if (i >= 0) list.SelectedIndex = i; }
            list.EndUpdate();
            if (!downloading)
            {
                int live = wanted.Count(b => b.OnAir(now));
                ShowState(L.F("{0} Sendungen, {1} jetzt auf Sendung", wanted.Count, live) + "   ·   " + source, Theme.Current.Muted);
            }
        }

        private void TuneTo(Broadcast b)
        {
            if (rig.Tune(b.Hz, "AM", b.Station))
            {
                tunedKey = b.Key;
                list.Invalidate();
            }
        }

        private void ShowState(string text, Color color)
        {
            state.Text = text;
            state.ForeColor = color;
        }

        // ------------------------------------------------------------ Angaben zur Sendung

        private void ShowDetail(Broadcast b)
        {
            if (b == null) { detailTitle.Text = L.T("Sendung anklicken – hier stehen Standort, Leistung und Entfernung."); detailText.Text = ""; return; }
            string title;
            detailText.Text = DetailText(b, out title);
            detailTitle.Text = title;
        }

        /// <summary>Zeile mit Standort, Leistung, Entfernung/Richtung, Sprachen, Ziel und Gültigkeit (Detailzeile und Tooltip).</summary>
        public static string DetailText(Broadcast b, out string title)
        {
            title = b.Station + "   ·   " + b.Khz.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) + " kHz   ·   " + b.TimeText + " UTC   ·   " + DaysText(b.Days);
            var parts = new List<string>();
            var site = ShortwaveInfo.SiteOf(b);
            string country = site != null ? ShortwaveInfo.CountryName(site.Country) : ShortwaveInfo.CountryName(b.Itu);
            parts.Add(L.T("Standort") + ": " + (site != null ? site.Name + ", " + country : L.F("unbekannt ({0})", country)));
            parts.Add(L.T("Leistung") + ": " + (site != null && site.Power.Length > 0 ? site.Power : L.T("nicht angegeben")));
            double la, lo;
            if (site != null && site.HasPosition && ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo))
            {
                double km, deg;
                ShortwaveInfo.DistanceBearing(la, lo, site.Lat, site.Lon, out km, out deg);
                parts.Add(L.F("{0} km, Richtung {1}°", Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture), Math.Round(deg)));
                parts.Add(L.F("Empfang (geschätzt): {0}", Propagation.ScoreText(Propagation.Score(b.Khz / 1000.0, la, lo, site.Lat, site.Lon, DateTime.UtcNow, Propagation.Kilowatt(site.Power)))));
            }
            parts.Add(L.T("Sprache") + ": " + ShortwaveInfo.LanguageNames(b.Languages));
            if (b.Target.Length > 0) parts.Add(L.T("Ziel") + ": " + ShortwaveInfo.TargetName(b.Target));
            if (b.StartDate.Length == 4 && b.StopDate.Length == 4)
                parts.Add(L.F("gültig {0} bis {1}", b.StartDate.Substring(0, 2) + "." + b.StartDate.Substring(2) + ".", b.StopDate.Substring(0, 2) + "." + b.StopDate.Substring(2) + "."));
            else if (b.StopDate.Length == 4) parts.Add(L.F("gültig bis {0}", b.StopDate.Substring(0, 2) + "." + b.StopDate.Substring(2) + "."));
            return string.Join("   ·   ", parts);
        }

        // ------------------------------------------------------------ Darstellung

        /// <summary>Geschätzte Empfangsqualität 0–4 (Ausbreitung), -1 ohne eigenen Locator oder Senderstandort.</summary>
        private static int QualityOf(Broadcast b, DateTime utc)
        {
            double lat, lon;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator ?? "", out lat, out lon)) return -1;
            var site = ShortwaveInfo.SiteOf(b);
            if (site == null || !site.HasPosition) return -1;
            return Propagation.Score(b.Khz / 1000.0, lat, lon, site.Lat, site.Lon, utc, Propagation.Kilowatt(site.Power));
        }

        /// <summary>WebSDR der Universität Twente (0–29 MHz), direkt auf die Frequenz der Sendung in AM.</summary>
        public static string WebSdrUrl(Broadcast b)
        {
            return "http://websdr.ewi.utwente.nl:8901/?tune=" + b.Khz.ToString("0.##", CultureInfo.InvariantCulture) + "am";
        }

        private bool OnWebSdr(int mouseX)
        {
            return mouseX >= Columns(list.ClientSize.Width)[ColWebSdr];
        }

        private static int[] Columns(int width)
        {
            var x = (int[])ColX.Clone();
            // Sender bekommt den Rest; Restzeit, Tage, Land, Ziel rechts
            x[12] = Math.Max(x[5] + 450, width - 90);
            x[11] = x[12] - 66;
            x[10] = x[11] - 150;
            x[9] = x[10] - 130;
            x[8] = x[9] - 80;
            x[7] = x[8] - 100;
            // Standort nur, solange dem Sender mindestens 220 px bleiben (schmales Fenster: schmaler bzw. ausgeblendet)
            int free = x[7] - x[5] - 220;
            x[6] = x[7] - (free >= 130 ? 130 : free >= 70 ? free : 0);
            return x;
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Header);
            string[] titles = { "", "UTC", L.T("Ortszeit"), "kHz", "Band", L.T("Sender"), L.T("Standort"), L.T("Restzeit"), L.T("Tage"), L.T("Land"), L.T("Ziel"), L.T("Empfang"), "WebSDR" };
            var x = Columns(list.ClientSize.Width);
            using (var f = new Font("Segoe UI Semibold", 8.5f))
                for (int i = 0; i < titles.Length; i++)
                    if (i + 1 >= x.Length || x[i + 1] > x[i])
                        TextRenderer.DrawText(e.Graphics, titles[i], f, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i], 26), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var b = (Broadcast)list.Items[e.Index];
            var now = DateTime.UtcNow;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            bool onAir = b.OnAir(now);
            long rf = rig.CurrentFrequencyHz;
            bool onFreq = rf > 0 && Math.Abs(b.Hz - rf) < 600;
            var bg = sel ? t.Selection : onFreq ? Theme.Mix(t.Surface, t.Accent, 0.18f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            if (b.Key == tunedKey) using (var br = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(br, e.Bounds.X, e.Bounds.Y + 3, 3, e.Bounds.Height - 6);

            var x = Columns(e.Bounds.Width);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
            {
                int w = (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - 8;
                if (w > 0) TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, w, r.Height), color, flags);
            };

            if (onAir)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(t.Success)) e.Graphics.FillEllipse(br, r.X + x[0], r.Y + r.Height / 2 - 4, 8, 8);
            }
            var timeColor = onAir ? t.Success : t.Text;
            cell(1, b.TimeText, timeColor, null);
            cell(2, LocalText(b, now), t.Muted, null);
            using (var mono = new Font("Bahnschrift", 10f))
                cell(3, b.Khz.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")), t.Text, mono);
            cell(4, b.Band, t.Muted, null);
            using (var bold = new Font("Segoe UI Semibold", 10f))
                cell(5, b.Station + (b.Languages != SelectedLanguage ? "  (" + b.Languages.Replace(",", ", ") + ")" : ""), onAir ? t.Accent : t.Text, bold);
            cell(6, SiteName(b), t.Muted, null);
            int? left = b.MinutesLeft(now), until = left == null ? b.MinutesUntilStart(now) : null;
            cell(7, RemainText(b, now), left != null ? t.Success : until != null && until <= 60 ? t.Text : t.Muted, null);
            cell(8, DaysText(b.Days), t.Muted, null);
            cell(9, ShortwaveInfo.CountryName(b.Itu), t.Muted, null);
            cell(10, ShortwaveInfo.TargetName(b.Target), t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[11], r.Y, 40, r.Height), QualityOf(b, now), t.Muted);
            cell(ColWebSdr, "Twente ↗", t.Accent, null);
        }

        /// <summary>Name des Senderstandorts (z. B. „Nauen“), leer wenn unbekannt. Zwischengespeichert, weil auch die Suche ihn braucht.</summary>
        private string SiteName(Broadcast b)
        {
            string name;
            if (siteNames.TryGetValue(b, out name)) return name;
            var site = ShortwaveInfo.SiteOf(b);
            name = site != null ? site.Name : "";
            siteNames[b] = name;
            return name;
        }

        /// <summary>Restzeit: „noch 2:15 h“ bei laufender Sendung, „in 40 min“ / „in 3 Tagen“ bis zum nächsten Beginn, leer rund um die Uhr.</summary>
        public static string RemainText(Broadcast b, DateTime utc)
        {
            int? left = b.MinutesLeft(utc);
            if (left != null) return L.F("noch {0}", Duration(left.Value));
            int? until = b.MinutesUntilStart(utc);
            if (until == null) return "";
            if (until < 1440) return L.F("in {0}", Duration(until.Value));
            int days = (until.Value + 720) / 1440;
            return days <= 1 ? L.T("in 1 Tag") : L.F("in {0} Tagen", days);
        }

        /// <summary>Dauer: „45 min“ bzw. „2:15 h“.</summary>
        private static string Duration(int min)
        {
            return min < 60 ? min + " min" : (min / 60) + ":" + (min % 60).ToString("00") + " h";
        }

        private static string LocalText(Broadcast b, DateTime utc)
        {
            Func<int, string> local = m =>
            {
                var lt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Date.AddMinutes(m % 1440), DateTimeKind.Utc), TimeZoneInfo.Local);
                return lt.ToString("HH:mm", CultureInfo.InvariantCulture);
            };
            if (b.StartMin == b.EndMin || (b.StartMin == 0 && b.EndMin >= 1440)) return L.T("rund um die Uhr");
            string end = b.EndMin >= 1440 ? local(0) : local(b.EndMin);
            return local(b.StartMin) + "–" + end;
        }

        /// <summary>EiBi-Tagesangaben lesbar: „1234567“ → „Mo–So“, „SaSu“ → „Sa, So“, leer = täglich.</summary>
        public static string DaysText(string d)
        {
            if (string.IsNullOrEmpty(d)) return L.T("täglich");
            string[] names = { L.T("Mo"), L.T("Di"), L.T("Mi"), L.T("Do"), L.T("Fr"), L.T("Sa"), L.T("So") };
            string[] en = { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" };
            if (System.Text.RegularExpressions.Regex.IsMatch(d, "^[1-7]+$"))
                return string.Join(", ", d.Select(ch => names[ch - '1']));
            if (d == "irr") return L.T("unregelmäßig");
            var date = System.Text.RegularExpressions.Regex.Match(d, "^(\\d{1,2})(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)$");
            if (date.Success) return date.Groups[1].Value + "." + (Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, date.Groups[2].Value) + 1) + ".";
            string s = d;
            for (int i = 0; i < 7; i++) s = s.Replace(en[i], names[i] + " ");
            s = s.Trim().Replace(" -", "–").Replace("- ", "–").Replace(" ", ", ").Replace(".,", ".");
            return s;
        }

        private static Label MutedLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 9, 8, 0), Tag = "muted" };
        }

        private void BeginInvokeSafe(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        /// <summary>Gewählte Sprache als EiBi-Code, null = alle.</summary>
        private string SelectedLanguage { get { return langFilter.SelectedIndex > 0 ? ShortwaveSchedule.LanguageChoices[langFilter.SelectedIndex - 1][0] : null; } }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            stateRow.BackColor = Theme.Current.Bg;
            BackColor = t.Bg; ForeColor = t.Text;
            card.BackColor = t.Border;
            foreach (Control inner in card.Controls) inner.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            detail.BackColor = locatorBox.BackColor = t.Surface2; detailTitle.ForeColor = t.Text; detailText.ForeColor = t.Muted;
            locator.BackColor = t.Surface; locator.ForeColor = t.Text;
            search.BackColor = t.Surface2; search.ForeColor = t.Text;
            bandFilter.BackColor = t.Surface2; bandFilter.ForeColor = t.Text;
            langFilter.BackColor = t.Surface2; langFilter.ForeColor = t.Text;
            countryFilter.BackColor = t.Surface2; countryFilter.ForeColor = t.Text;
            onlyNow.ForeColor = t.Text;
            if (state.ForeColor != t.Danger) state.ForeColor = t.Muted;
            foreach (Control c in Controls) ColorMuted(c, t);
            Theme.ApplyScrollbars(list, t.IsDark);
            header.Invalidate(); list.Invalidate();
        }

        private static void ColorMuted(Control c, Theme t)
        {
            if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (Control ch in c.Controls) ColorMuted(ch, t);
        }

        /// <summary>Für Bildschirmfotos: nichts aus dem Internet laden, eine Sendung als eingestellt markieren.</summary>
        public void Demo()
        {
            AutoUpdate = false;
            all = ShortwaveSchedule.Parse(ShortwaveSchedule.BuiltIn());
            txCountry.Clear();
            siteNames.Clear();
            FillCountries();
            source = "EiBi B26";
            ApplyFilter();
            var first = list.Items.Cast<Broadcast>().FirstOrDefault(b => b.OnAir(DateTime.UtcNow)) ?? list.Items.Cast<Broadcast>().FirstOrDefault();
            if (first != null) tunedKey = first.Key;
            // Detailzeile zeigen: eine Sendung mit bekanntem Standort wählen
            var withSite = list.Items.Cast<Broadcast>().FirstOrDefault(b => b.OnAir(DateTime.UtcNow) && ShortwaveInfo.SiteOf(b) != null && ShortwaveInfo.SiteOf(b).HasPosition);
            if (withSite != null) list.SelectedItem = withSite;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) minuteTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
