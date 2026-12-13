using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Ft991aBackup
{
    public sealed class Theme
    {
        public bool IsDark;
        public Color Bg, Surface, Surface2, Hover, Border, Text, Muted, Accent, AccentHover, Warn, WarnHover,
                     Changed, Error, Selection, GridLine, Header, LogBg, Success, Danger;

        public static readonly Theme Dark = new Theme
        {
            IsDark = true,
            Bg = Hex("#1B1D21"), Surface = Hex("#22252A"), Surface2 = Hex("#2C3036"), Hover = Hex("#383D45"),
            Border = Hex("#3A3F47"), Text = Hex("#E8EAED"), Muted = Hex("#9AA0A6"),
            Accent = Hex("#4C8DF6"), AccentHover = Hex("#6AA1F8"), Warn = Hex("#E0892B"), WarnHover = Hex("#EBA052"),
            Changed = Hex("#4A4120"), Error = Hex("#5C2B2B"), Selection = Hex("#2D4A73"), GridLine = Hex("#2E3238"),
            Header = Hex("#262A2F"), LogBg = Hex("#17191C"), Success = Hex("#3FB950"), Danger = Hex("#F85149")
        };

        public static readonly Theme Light = new Theme
        {
            IsDark = false,
            Bg = Hex("#F3F4F6"), Surface = Hex("#FFFFFF"), Surface2 = Hex("#EEF0F3"), Hover = Hex("#E0E4EA"),
            Border = Hex("#D5D9DF"), Text = Hex("#1F2328"), Muted = Hex("#6B7280"),
            Accent = Hex("#2563EB"), AccentHover = Hex("#1D4ED8"), Warn = Hex("#D97706"), WarnHover = Hex("#B45309"),
            Changed = Hex("#FFF4C2"), Error = Hex("#FFD9D9"), Selection = Hex("#CFE3FB"), GridLine = Hex("#ECEEF1"),
            Header = Hex("#F6F7F9"), LogBg = Hex("#FAFAFB"), Success = Hex("#1A7F37"), Danger = Hex("#CF222E")
        };

        public static Theme Current = Dark;

        /// <summary>"dark", "light" oder "radio".</summary>
        public string Name = "dark";
        /// <summary>FT-991A-Stil: Tasten mit Verlauf, Display-Flächen schwarz.</summary>
        public bool RadioStyle;
        public Color Display = Color.Black;

        /// <summary>Farben laut Menü 006 DISPLAY COLOR: 0 BLUE … 6 SKY BLUE.</summary>
        public static readonly string[] DisplayColorNames = { "Blau", "Grau", "Grün", "Orange", "Lila", "Rot", "Himmelblau" };
        private static readonly string[] DisplayColorHex = { "#2F8CFF", "#AEB8C6", "#3DDC84", "#FF9A2E", "#B07CFF", "#FF5A52", "#4FD1FF" };

        static Theme() { Dark.Name = "dark"; Light.Name = "light"; }

        /// <summary>Design im Stil des FT-991A: Graphit-Gehäuse, schwarzes Display, Akzent in der Display-Farbe.</summary>
        public static Theme Radio(int displayColor)
        {
            if (displayColor < 0 || displayColor >= DisplayColorHex.Length) displayColor = 0;
            var acc = Hex(DisplayColorHex[displayColor]);
            return new Theme
            {
                Name = "radio", IsDark = true, RadioStyle = true,
                Bg = Hex("#121315"), Surface = Hex("#1C1D20"), Surface2 = Hex("#2A2C30"), Hover = Hex("#3A3D42"),
                Border = Hex("#34373C"), Text = Hex("#E6E9EE"), Muted = Hex("#8E949C"),
                Accent = acc, AccentHover = Mix(acc, Color.White, 0.2f),
                Warn = Hex("#C8372D"), WarnHover = Hex("#DE4C41"),
                Changed = Mix(Hex("#05070A"), Hex("#FFC84A"), 0.22f), Error = Hex("#4E1F1F"),
                Selection = Mix(Hex("#05070A"), acc, 0.32f), GridLine = Mix(Hex("#05070A"), acc, 0.12f),
                Header = Mix(Hex("#05070A"), acc, 0.18f), LogBg = Hex("#05070A"),
                Success = Hex("#3DDC84"), Danger = Hex("#FF5A52"), Display = Hex("#05070A")
            };
        }

        public static Theme ByName(string name, int displayColor)
        {
            if (name == "light") return Light;
            if (name == "radio") return Radio(displayColor);
            return Dark;
        }

        public static Color Mix(Color a, Color b, float amount)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }

        private static Color Hex(string h) { return ColorTranslator.FromHtml(h); }

        /// <summary>Windows-Einstellung „App-Modus dunkel“?</summary>
        public static bool WindowsUsesDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return true; }
        }

        // ------------------------------------------------------------ Windows-Integration

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dunkle Titelleiste (Windows 10 1809+ / 11).</summary>
        public static void ApplyTitleBar(Form f, bool dark)
        {
            if (!f.IsHandleCreated) return;
            int v = dark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
            }
            catch { }
        }

        /// <summary>Dunkle Bildlaufleisten für ein Steuerelement und seine Kinder.</summary>
        public static void ApplyScrollbars(Control c, bool dark)
        {
            try
            {
                if (c.IsHandleCreated) SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
                foreach (Control ch in c.Controls)
                    if (ch is ScrollBar && ch.IsHandleCreated) SetWindowTheme(ch.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Farben für Kontextmenüs.</summary>
    public sealed class ThemedColorTable : ProfessionalColorTable
    {
        private Theme T { get { return Theme.Current; } }
        public override Color ToolStripDropDownBackground { get { return T.Surface; } }
        public override Color MenuBorder { get { return T.Border; } }
        public override Color MenuItemBorder { get { return T.Selection; } }
        public override Color MenuItemSelected { get { return T.Selection; } }
        public override Color ImageMarginGradientBegin { get { return T.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return T.Surface; } }
        public override Color ImageMarginGradientEnd { get { return T.Surface; } }
        public override Color SeparatorDark { get { return T.Border; } }
        public override Color SeparatorLight { get { return T.Border; } }
    }

    public enum ButtonKind { Normal, Primary, Warn, Tab, Ghost }

    /// <summary>Flache Schaltfläche mit abgerundeten Ecken.</summary>
    public class ModernButton : Button
    {
        public ButtonKind Kind = ButtonKind.Normal;
        public bool Checked; // für Tab-Schaltflächen
        private bool hover, down;

        public ModernButton(string text, ButtonKind kind = ButtonKind.Normal)
        {
            Text = text;
            Kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Font = kind == ButtonKind.Primary || kind == ButtonKind.Warn ? new Font("Segoe UI Semibold", 9.5f) : new Font("Segoe UI", 9.5f);
            Height = kind == ButtonKind.Tab ? 38 : 34;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, 8, 0);
            FitWidth();
        }

        public void FitWidth()
        {
            Width = TextRenderer.MeasureText(Text, Font).Width + (Kind == ButtonKind.Tab ? 24 : 30);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitWidth(); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);

            Color bg, fg;
            switch (Kind)
            {
                case ButtonKind.Primary: bg = hover ? t.AccentHover : t.Accent; fg = Color.White; break;
                case ButtonKind.Warn: bg = hover ? t.WarnHover : t.Warn; fg = Color.White; break;
                case ButtonKind.Tab: bg = hover && !Checked ? t.Surface2 : Color.Transparent; fg = Checked ? t.Text : t.Muted; break;
                case ButtonKind.Ghost: bg = hover ? t.Surface2 : Color.Transparent; fg = t.Text; break;
                default: bg = hover ? t.Hover : t.Surface2; fg = t.Text; break;
            }
            if (!Enabled) { fg = t.Muted; if (Kind != ButtonKind.Tab && Kind != ButtonKind.Ghost) bg = Blend(bg, Parent != null ? Parent.BackColor : t.Bg, 0.55f); }
            if (down && Enabled && bg.A > 0) bg = Blend(bg, Color.Black, 0.15f);

            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (bg.A > 0 && t.RadioStyle && Kind != ButtonKind.Tab)
            {
                // Taste wie am Gerät: leichter Verlauf, dunkler Rand, heller Lichtrand oben
                using (var path = Theme.RoundRect(r, 4))
                {
                    using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width, Height),
                               Theme.Mix(bg, Color.White, 0.10f), Theme.Mix(bg, Color.Black, 0.25f), 90f))
                        g.FillPath(b, path);
                    using (var p = new Pen(Theme.Mix(bg, Color.Black, 0.45f))) g.DrawPath(p, path);
                }
                using (var p = new Pen(Color.FromArgb(45, 255, 255, 255))) g.DrawLine(p, 4, 1.5f, Width - 5, 1.5f);
            }
            else if (bg.A > 0)
                using (var path = Theme.RoundRect(r, 6))
                using (var b = new SolidBrush(bg)) g.FillPath(b, path);

            var textRect = new Rectangle(0, 0, Width, Kind == ButtonKind.Tab ? Height - 4 : Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (Kind == ButtonKind.Tab && Checked)
                using (var b = new SolidBrush(t.Accent))
                using (var path = Theme.RoundRect(new RectangleF(10, Height - 4, Width - 20, 3), 1.5f)) g.FillPath(b, path);

            if (Focused && ShowFocusCues && Kind != ButtonKind.Tab)
                using (var p = new Pen(t.Accent, 1.5f))
                using (var path = Theme.RoundRect(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), 5)) g.DrawPath(p, path);
        }

        private static Color Blend(Color a, Color b, float amount)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));
        }
    }

    /// <summary>Auswahlliste, die den Farben des Themes folgt.</summary>
    public class ModernCombo : ComboBox
    {
        public ModernCombo()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = 24;
            Font = new Font("Segoe UI", 9.5f);
            Margin = new Padding(0, 4, 14, 0);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var t = Theme.Current;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool sel = (e.State & DrawItemState.Selected) != 0 && !edit;
            using (var b = new SolidBrush(sel ? t.Selection : t.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, Convert.ToString(Items[e.Index]), Font,
                    new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height),
                    Enabled ? t.Text : t.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Anzeige im Stil des FT-991A-Displays: Betriebsart, Kanal, Frequenz, Mode.</summary>
    public class RadioDisplay : Control
    {
        /// <summary>Gemeinsame Höhe aller Anzeigen im Kopfbereich (Display, S-Meter, Balken, Wasserfall).</summary>
        public const int HeaderBoxHeight = 68;
        private RadioStatus status;
        private string modeText = "";
        private readonly Font big = new Font("Bahnschrift SemiBold", 22f);
        private readonly Font small = new Font("Bahnschrift", 9f);
        private readonly Font tag = new Font("Bahnschrift SemiBold", 8.5f);

        public RadioDisplay()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(290, HeaderBoxHeight); // reicht für „470.000.00“ plus VFO/MEM links und Betriebsart rechts
        }

        public void SetStatus(RadioStatus s, string mode)
        {
            status = s; modeText = mode ?? "";
            if (PreviewHz > 0 && s != null && s.Valid && s.FrequencyHz == PreviewHz) PreviewHz = 0;
            Invalidate();
        }

        // ------------------------------------------------------------ Bedienung: Frequenz eingeben, mit dem Mausrad abstimmen, Betriebsart wählen

        /// <summary>Beim schnellen Abstimmen das Ziel anzeigen, bis das Gerät es meldet; 0 = Gerätestand.</summary>
        public long PreviewHz;
        /// <summary>Eingegebene Frequenz (Hz) – Enter im Eingabefeld.</summary>
        public event Action<long> FrequencyEntered;
        /// <summary>Mausrad über einer Ziffer: neue Frequenz (Hz).</summary>
        public event Action<long> FrequencyStepped;
        /// <summary>Betriebsart aus dem Menü gewählt (z. B. "USB", "DATA-USB").</summary>
        public event Action<string> ModeSelected;
        /// <summary>Ungültige Eingabe oder Hinweis für das Protokoll.</summary>
        public event Action<string> Info;

        private string shownFreq = "";
        private int freqX, freqY;
        private TextBox editor;
        private readonly ContextMenuStrip modeMenu = new ContextMenuStrip();
        private readonly ToolTip tip = new ToolTip();

        private bool On { get { return status != null && status.Valid; } }
        private long ShownHz { get { return PreviewHz > 0 ? PreviewHz : On ? status.FrequencyHz : 0; } }
        private Rectangle ModeRect { get { return new Rectangle(Width - 58, 0, 58, Height); } }
        private Rectangle FreqRect { get { return new Rectangle(60, 0, Width - 60 - 58, Height); } }

        /// <summary>Schrittweite (Hz) der Ziffer unter x im Frequenztext „145.600.00“; 0 = keine Ziffer.</summary>
        private long StepAt(int x)
        {
            if (shownFreq.Length == 0) return 0;
            using (var g = CreateGraphics())
            {
                int digitsRight = shownFreq.Count(char.IsDigit);
                for (int i = 0; i < shownFreq.Length; i++)
                {
                    if (!char.IsDigit(shownFreq[i])) continue;
                    digitsRight--;
                    int x0 = freqX + (i == 0 ? 0 : TextRenderer.MeasureText(g, shownFreq.Substring(0, i), big, Size.Empty, TextFormatFlags.NoPadding).Width);
                    int x1 = freqX + TextRenderer.MeasureText(g, shownFreq.Substring(0, i + 1), big, Size.Empty, TextFormatFlags.NoPadding).Width;
                    if (x >= x0 - 2 && x < x1 + 2) return (long)Math.Pow(10, digitsRight + 1); // letzte Ziffer = 10 Hz
                }
            }
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = On && (ModeRect.Contains(e.Location) || FreqRect.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            tip.SetToolTip(this, L.T("Klick auf die Frequenz: eingeben  ·  Mausrad über einer Ziffer: abstimmen  ·  Klick auf die Betriebsart: wählen"));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!On || editor != null) return;
            long step = StepAt(e.X);
            if (step == 0) step = 1000;
            long f = ShownHz + Math.Sign(e.Delta) * step;
            if (!RigControl.InRxRange(f)) return;
            PreviewHz = f; Invalidate();
            var h = FrequencyStepped; if (h != null) h(f);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (!On || e.Button != MouseButtons.Left) return;
            if (ModeRect.Contains(e.Location)) ShowModeMenu();
            else if (FreqRect.Contains(e.Location)) BeginEdit();
        }

        private void ShowModeMenu()
        {
            modeMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            modeMenu.Items.Clear();
            modeMenu.BackColor = Theme.Current.Surface;
            foreach (var m in MemoryFields.ModeTexts)
            {
                bool cur = m == modeText;
                var it = new ToolStripMenuItem(m) { Checked = cur, ForeColor = cur ? Theme.Current.Accent : Theme.Current.Text };
                if (cur) it.Font = new Font(modeMenu.Font, FontStyle.Bold);
                string mode = m;
                it.Click += (s, e) => { var h = ModeSelected; if (h != null) h(mode); };
                modeMenu.Items.Add(it);
            }
            modeMenu.Show(this, new Point(Width - 58, Height));
        }

        /// <summary>Eingabefeld über der Frequenz öffnen (auch per Tastenkürzel aus dem Hauptfenster).</summary>
        public void BeginEdit()
        {
            if (!On || editor != null) return;
            var t = Theme.Current;
            editor = new TextBox
            {
                Font = new Font("Bahnschrift SemiBold", 16f), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right,
                BackColor = Color.FromArgb(20, 24, 30), ForeColor = Color.White, Text = RigControl.FormatMHz(ShownHz)
            };
            editor.SetBounds(64, (Height - 34) / 2, Width - 64 - 62, 34);
            editor.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndEdit(); }
            };
            editor.LostFocus += (s, e) => BeginInvoke(new Action(EndEdit));
            Controls.Add(editor);
            editor.Focus(); editor.SelectAll();
        }

        private void CommitEdit()
        {
            if (editor == null) return;
            long hz = RigControl.ParseFrequency(editor.Text);
            if (hz == 0 || !RigControl.InRxRange(hz))
            {
                editor.BackColor = Color.FromArgb(90, 24, 24);
                var i = Info; if (i != null) i(L.F("Ungültige Frequenz: „{0}“ – Empfangsbereich 0,03–56 MHz, 118–164 MHz, 420–470 MHz.", editor.Text));
                return;
            }
            EndEdit();
            var h = FrequencyEntered; if (h != null) h(hz);
        }

        private void EndEdit()
        {
            if (editor == null) return;
            var ed = editor; editor = null;
            Controls.Remove(ed); ed.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : t.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color panel = t.RadioStyle ? t.Display : (t.IsDark ? Color.FromArgb(12, 14, 17) : Color.FromArgb(24, 28, 34));
            using (var path = Theme.RoundRect(r, 6))
            {
                using (var b = new SolidBrush(panel)) g.FillPath(b, path);
                using (var p = new Pen(Theme.Mix(panel, t.Accent, 0.45f))) g.DrawPath(p, path);
            }
            bool on = status != null && status.Valid;
            Color fg = on ? Color.FromArgb(235, 242, 250) : Color.FromArgb(90, 96, 104);
            Color acc = on ? t.Accent : Color.FromArgb(70, 76, 84);

            // links: Betriebsart (VFO/MEM/MT) und Kanal
            string st = on ? status.StateText : "– –";
            int dy = (Height - 52) / 2; // Inhalt ist für 52 px ausgelegt und wird mittig gesetzt
            var tagRect = new RectangleF(10, 9 + dy, 44, 15);
            using (var path = Theme.RoundRect(tagRect, 3))
            using (var b = new SolidBrush(acc)) g.FillPath(b, path);
            TextRenderer.DrawText(g, st, tag, Rectangle.Round(tagRect), on ? Color.Black : panel,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string ch = on && status.State != '0' ? "CH " + Ft991a.ChannelLabel(int.Parse(status.Channel)) : on ? "VFO-A" : "";
            TextRenderer.DrawText(g, ch, small, new Point(10, 27 + dy), acc, TextFormatFlags.NoPadding);

            // Mitte: Frequenz im Gerätestil 145.600.00
            string f = on ? FormatFreq(ShownHz) : "---.---.--";
            var sz = TextRenderer.MeasureText(g, f, big, Size.Empty, TextFormatFlags.NoPadding);
            int fx = Width - 62 - sz.Width;
            shownFreq = on ? f : ""; freqX = fx; freqY = (Height - sz.Height) / 2;
            TextRenderer.DrawText(g, f, big, new Point(fx, (Height - sz.Height) / 2), fg, TextFormatFlags.NoPadding);

            // rechts: Mode
            bool meter = on && status.SMeter >= 0;
            TextRenderer.DrawText(g, on ? modeText + " ▾" : "", tag, new Rectangle(Width - 60, meter ? 6 + dy : 0, 58, meter ? 18 : Height), acc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (meter)
            {
                // S-Meter (SM0, 0–255) als kleiner Balken, darunter die Sendeleistung
                var bar = new RectangleF(Width - 54, 27 + dy, 44, 5);
                using (var b = new SolidBrush(Theme.Mix(panel, acc, 0.25f))) g.FillRectangle(b, bar);
                using (var b = new SolidBrush(acc)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * Math.Min(1f, status.SMeter / 255f), bar.Height);
                if (status.PowerW > 0)
                    TextRenderer.DrawText(g, status.PowerW + " W", small, new Rectangle(Width - 58, 33 + dy, 52, 14), Color.FromArgb(150, 158, 168),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }

        private static string FormatFreq(long hz)
        {
            long mhz = hz / 1000000, khz = hz / 1000 % 1000, rest = hz % 1000 / 10;
            return mhz + "." + khz.ToString("000") + "." + rest.ToString("00");
        }
    }

    /// <summary>Schmaler Fortschrittsbalken.</summary>
    public class ProgressLine : Control
    {
        private int value, maximum = 100;
        public ProgressLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 4;
        }
        public int Value { get { return value; } set { this.value = Math.Max(0, Math.Min(value, maximum)); Invalidate(); } }
        public int Maximum { get { return maximum; } set { maximum = Math.Max(1, value); Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(Value > 0 ? t.Surface2 : (Parent != null ? Parent.BackColor : t.Bg));
            if (Value > 0)
                using (var b = new SolidBrush(t.Accent))
                    e.Graphics.FillRectangle(b, 0, 0, (int)(Width * (Value / (double)Maximum)), Height);
        }
    }
}
