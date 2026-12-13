using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Amateurfunkband mit Grenzen und Startwert für den Bandknopf.</summary>
    public sealed class HamBand
    {
        public string Name; public long LowHz, HighHz, DefaultHz; public string DefaultMode;
        public bool Contains(long hz) { return hz >= LowHz && hz <= HighHz; }

        public static readonly HamBand[] All =
        {
            B("160 m", 1810, 2000, 1840, "LSB"), B("80 m", 3500, 3800, 3650, "LSB"), B("60 m", 5351.5, 5366.5, 5357, "USB"),
            B("40 m", 7000, 7200, 7100, "LSB"), B("30 m", 10100, 10150, 10120, "CW-U"), B("20 m", 14000, 14350, 14200, "USB"),
            B("17 m", 18068, 18168, 18130, "USB"), B("15 m", 21000, 21450, 21250, "USB"), B("12 m", 24890, 24990, 24940, "USB"),
            B("10 m", 28000, 29700, 28500, "USB"), B("6 m", 50000, 52000, 50150, "USB"), B("2 m", 144000, 146000, 145500, "FM"),
            B("70 cm", 430000, 440000, 433500, "FM")
        };

        private static HamBand B(string n, double lowKhz, double highKhz, double defKhz, string mode)
        {
            return new HamBand { Name = n, LowHz = (long)(lowKhz * 1000), HighHz = (long)(highKhz * 1000), DefaultHz = (long)(defKhz * 1000), DefaultMode = mode };
        }

        public static HamBand Of(long hz) { return All.FirstOrDefault(b => b.Contains(hz)); }
    }

    /// <summary>
    /// Live-Reiter: Frequenz eingeben, abstimmen (−/+ mit Schrittweite), Betriebsart und Band wählen.
    /// Nur FA/MD0 (und MA aus dem Speicherbetrieb) über RigControl – es wird nie gesendet und kein Speicher geschrieben.
    /// Bandknöpfe merken sich je Band die zuletzt benutzte Frequenz und Betriebsart (Datei bandstack.txt).
    /// </summary>
    public sealed class TuningPanel : Panel
    {
        private static readonly string[] Modes = { "LSB", "USB", "CW-U", "CW-L", "AM", "FM", "FM-N", "DATA-USB", "DATA-LSB", "RTTY-LSB", "RTTY-USB", "C4FM" };
        private static readonly long[] Steps = { 10, 100, 500, 1000, 2500, 5000, 9000, 10000, 12500, 25000, 100000 };

        private readonly RigControl rig;
        private readonly Panel inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 8) };
        private readonly Label head = new Label { Text = L.T("Frequenz und Betriebsart"), Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 10.5f) };
        private readonly FlowLayoutPanel rowFreq = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false };
        private readonly FlowLayoutPanel rowMode = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        private readonly FlowLayoutPanel rowBand = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        private readonly TextBox freq = new TextBox { Width = 170, Font = new Font("Bahnschrift SemiBold", 15f), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right, Margin = new Padding(0, 2, 6, 0) };
        private readonly Label unit = new Label { Text = "MHz", AutoSize = true, Margin = new Padding(0, 11, 10, 0) };
        private readonly ModernButton apply = new ModernButton(L.T("Einstellen"), ButtonKind.Primary) { Margin = new Padding(0, 3, 18, 0) };
        private readonly ModernButton down = new ModernButton("−") { Width = 40, Margin = new Padding(0, 3, 4, 0) };
        private readonly ModernCombo step = new ModernCombo { Width = 96, Margin = new Padding(0, 6, 4, 0) };
        private readonly ModernButton up = new ModernButton("+") { Width = 40, Margin = new Padding(0, 3, 14, 0) };
        /// <summary>Kompakt: Band und Betriebsart als Auswahl; die Knopfreihen klappen mit „more“ auf.</summary>
        private readonly ModernCombo bandPick = new ModernCombo { Width = 86, Margin = new Padding(0, 6, 6, 0), MaxDropDownItems = 16 };
        private readonly ModernCombo modePick = new ModernCombo { Width = 100, Margin = new Padding(0, 6, 6, 0), MaxDropDownItems = 16 };
        private readonly ModernButton more = new ModernButton("▾") { Width = 34, Margin = new Padding(0, 3, 0, 0) };
        private bool picking;
        /// <summary>Knopfreihen für Betriebsart und Band zeigen (gilt bis zum Programmende).</summary>
        public static bool Expanded;
        private readonly List<ModernButton> modeButtons = new List<ModernButton>();
        private readonly List<ModernButton> bandButtons = new List<ModernButton>();
        private readonly Dictionary<string, Tuple<long, string>> stack = new Dictionary<string, Tuple<long, string>>();
        private readonly ToolTip tip = new ToolTip();
        private string currentMode = "", currentBand = "";
        private long shownHz = -1;

        /// <summary>Bildschirmfotos/Selbsttest: Bandspeicher nicht schreiben.</summary>
        public static bool NoSave;

        public TuningPanel(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Top;
            Padding = new Padding(1);
            Margin = new Padding(0);

            foreach (var s in Steps) step.Items.Add(StepText(s));
            step.SelectedIndex = Array.IndexOf(Steps, 1000L);
            foreach (var band in HamBand.All) bandPick.Items.Add(band.Name);
            foreach (var m in Modes) modePick.Items.Add(m);
            rowFreq.Controls.AddRange(new Control[] { freq, unit, apply, down, step, up, bandPick, modePick, more });
            tip.SetToolTip(bandPick, L.T("Band wählen – letzte Frequenz und Betriebsart dort"));
            tip.SetToolTip(modePick, L.T("Betriebsart wählen"));
            tip.SetToolTip(more, L.T("Knöpfe für Betriebsart und Band ein-/ausblenden"));
            bandPick.SelectedIndexChanged += (s, e) => { if (!picking && bandPick.SelectedIndex >= 0) GoBand(HamBand.All[bandPick.SelectedIndex]); };
            modePick.SelectedIndexChanged += (s, e) => { if (!picking && modePick.SelectedIndex >= 0 && rig.SetMode(Modes[modePick.SelectedIndex])) { currentMode = Modes[modePick.SelectedIndex]; Mark(); } };
            more.Click += (s, e) => { Expanded = !Expanded; ShowRows(); };
            tip.SetToolTip(freq, L.T("z. B. 7074 (kHz), 7,074 oder 145.500 (MHz) – Enter stellt ein, Pfeiltasten stimmen ab"));
            tip.SetToolTip(step, L.T("Schrittweite für − / + und die Pfeiltasten"));

            foreach (var m in Modes)
            {
                var b = new ModernButton(m.Replace("DATA-USB", "DATA-U").Replace("DATA-LSB", "DATA-L").Replace("RTTY-LSB", "RTTY-L").Replace("RTTY-USB", "RTTY-U")) { Tag = m, Margin = new Padding(0, 4, 4, 0), Height = 28 };
                b.Width = Math.Max(46, TextRenderer.MeasureText(b.Text, b.Font).Width + 16);
                b.Click += (s, e) => { if (rig.SetMode((string)b.Tag)) { currentMode = (string)b.Tag; Mark(); } };
                modeButtons.Add(b); rowMode.Controls.Add(b);
            }

            foreach (var band in HamBand.All)
            {
                var b = new ModernButton(band.Name) { Tag = band, Margin = new Padding(0, 6, 4, 0), Height = 28 };
                b.Width = Math.Max(46, TextRenderer.MeasureText(b.Text, b.Font).Width + 16);
                b.Click += (s, e) => GoBand((HamBand)b.Tag);
                bandButtons.Add(b); rowBand.Controls.Add(b);
            }

            inner.Controls.Add(rowBand);
            inner.Controls.Add(rowMode);
            inner.Controls.Add(rowFreq);
            inner.Controls.Add(head);
            Controls.Add(inner);
            head.Visible = false; // Platz sparen: die Zeile erklärt sich selbst
            ShowRows();

            apply.Click += (s, e) => Commit();
            down.Click += (s, e) => rig.StepFrequency(-StepHz);
            up.Click += (s, e) => rig.StepFrequency(StepHz);
            freq.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); }
                else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; if (rig.StepFrequency(e.KeyCode == Keys.Up ? StepHz : -StepHz)) freq.SelectAll(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; shownHz = -1; ShowFrequency(rig.DisplayFrequencyHz, true); freq.SelectAll(); }
            };
            freq.TextChanged += (s, e) => { if (freq.Focused) freq.BackColor = Theme.Current.Surface2; };
            rig.FrequencyPreview += hz => ShowFrequency(hz, true);
            rowMode.SizeChanged += (s, e) => FitHeight();
            rowBand.SizeChanged += (s, e) => FitHeight();
            LoadStack();
            Disposed += (s, e) => SaveStack();
            SetConnected(false);
        }

        private long StepHz { get { return Steps[Math.Max(0, step.SelectedIndex)]; } }

        private static string StepText(long hz)
        {
            return hz < 1000 ? hz + " Hz" : (hz / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) + " kHz";
        }

        private void ShowRows()
        {
            rowMode.Visible = rowBand.Visible = Expanded;
            more.Text = Expanded ? "▴" : "▾";
            more.Invalidate();
            FitHeight();
        }

        private void FitHeight()
        {
            Height = 2 + inner.Padding.Vertical + (head.Visible ? head.Height : 0) + rowFreq.Height + (Expanded ? rowMode.Height + rowBand.Height : 0) + 4;
        }

        private void Commit()
        {
            long hz = RigControl.ParseFrequency(freq.Text);
            if (hz == 0 || !RigControl.InRxRange(hz))
            {
                freq.BackColor = Theme.Mix(Theme.Current.Surface2, Theme.Current.Danger, 0.35f);
                return;
            }
            freq.BackColor = Theme.Current.Surface2;
            if (rig.Tune(hz, null, L.T("Eingabe"))) { shownHz = -1; freq.SelectAll(); }
        }

        private void GoBand(HamBand band)
        {
            RememberCurrent();
            Tuple<long, string> last;
            long hz = stack.TryGetValue(band.Name, out last) && band.Contains(last.Item1) ? last.Item1 : band.DefaultHz;
            string mode = last != null && band.Contains(last.Item1) ? last.Item2 : band.DefaultMode;
            if (rig.Tune(hz, mode, band.Name)) SaveStack();
        }

        /// <summary>Laufender Gerätestatus (aus dem Hauptfenster).</summary>
        public void ShowStatus(RadioStatus st)
        {
            bool on = st != null && st.Valid;
            SetConnected(on);
            if (!on) return;
            currentMode = MemoryFields.ModeText(st.Mode);
            var band = HamBand.Of(st.FrequencyHz);
            currentBand = band != null ? band.Name : "";
            if (band != null) stack[band.Name] = Tuple.Create(st.FrequencyHz, currentMode);
            ShowFrequency(rig.DisplayFrequencyHz, false);
            Mark();
        }

        private void ShowFrequency(long hz, bool force)
        {
            if (hz <= 0 || (hz == shownHz && !force) || (freq.Focused && !force)) return;
            shownHz = hz;
            freq.Text = RigControl.FormatMHz(hz);
        }

        private void SetConnected(bool on)
        {
            foreach (Control c in rowFreq.Controls) if (c != freq && c != unit && c != step) c.Enabled = on;
            foreach (var b in modeButtons.Concat(bandButtons)) b.Enabled = on;
            bandPick.Enabled = modePick.Enabled = on;
        }

        private void Mark()
        {
            picking = true;
            int bi = Array.FindIndex(HamBand.All, b => b.Name == currentBand), mi = Array.IndexOf(Modes, currentMode);
            if (bandPick.SelectedIndex != bi) bandPick.SelectedIndex = bi;
            if (modePick.SelectedIndex != mi) modePick.SelectedIndex = mi;
            picking = false;
            foreach (var b in modeButtons)
            {
                var k = (string)b.Tag == currentMode ? ButtonKind.Primary : ButtonKind.Normal;
                if (b.Kind != k) { b.Kind = k; b.Invalidate(); }
            }
            foreach (var b in bandButtons)
            {
                var k = ((HamBand)b.Tag).Name == currentBand ? ButtonKind.Primary : ButtonKind.Normal;
                if (b.Kind != k) { b.Kind = k; b.Invalidate(); }
            }
        }

        private void RememberCurrent()
        {
            long hz = rig.CurrentFrequencyHz;
            var band = HamBand.Of(hz);
            if (band != null && currentMode.Length > 0) stack[band.Name] = Tuple.Create(hz, currentMode);
        }

        // ------------------------------------------------------------ Bandspeicher (je Band letzte Frequenz und Betriebsart)

        private static string StackFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup", "bandstack.txt"); } }

        private void LoadStack()
        {
            try
            {
                if (!File.Exists(StackFile)) return;
                foreach (var line in File.ReadAllLines(StackFile))
                {
                    var p = line.Split(';');
                    long hz;
                    if (p.Length == 3 && long.TryParse(p[1], out hz) && RigControl.ModeCode(p[2], hz) != '\0') stack[p[0]] = Tuple.Create(hz, p[2]);
                }
            }
            catch { }
        }

        private void SaveStack()
        {
            try
            {
                if (NoSave) return;
                RememberCurrent();
                Directory.CreateDirectory(Path.GetDirectoryName(StackFile));
                File.WriteAllLines(StackFile, stack.Select(kv => kv.Key + ";" + kv.Value.Item1 + ";" + kv.Value.Item2));
            }
            catch { }
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Border;
            inner.BackColor = rowFreq.BackColor = rowMode.BackColor = rowBand.BackColor = t.Surface;
            head.ForeColor = t.Text; head.BackColor = t.Surface;
            unit.ForeColor = t.Muted; unit.BackColor = t.Surface;
            freq.BackColor = t.Surface2; freq.ForeColor = t.Text;
            step.BackColor = t.Surface2; step.ForeColor = t.Text;
            bandPick.BackColor = modePick.BackColor = t.Surface2; bandPick.ForeColor = modePick.ForeColor = t.Text;
            more.Invalidate();
            foreach (var b in modeButtons.Concat(bandButtons)) b.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: Anzeige wie mit verbundenem Gerät.</summary>
        public void Demo(long hz, string mode)
        {
            NoSave = true;
            SetConnected(true);
            currentMode = mode; var band = HamBand.Of(hz); currentBand = band != null ? band.Name : "";
            ShowFrequency(hz, true); Mark();
        }
    }
}
