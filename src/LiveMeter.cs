using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Umrechnung der Rohwerte (0–255) von SM0/RM5/RM6 in S-Stufen, Watt und SWR.
    /// Tabellen wie in Hamlib (ft991.h / newcat.c) – dort als „TBC“ markiert, also Näherungswerte.</summary>
    public static class MeterCal
    {
        // {Rohwert, dB relativ zu S9}
        private static readonly int[,] Str = { { 0, -54 }, { 12, -48 }, { 27, -42 }, { 40, -36 }, { 55, -30 }, { 65, -24 }, { 80, -18 }, { 95, -12 }, { 112, -6 },
                                               { 130, 0 }, { 150, 10 }, { 172, 20 }, { 190, 30 }, { 220, 40 }, { 240, 50 }, { 255, 60 } };
        private static readonly double[,] Po = { { 0, 0 }, { 10, 0.8 }, { 50, 8 }, { 100, 26 }, { 150, 54 }, { 200, 92 }, { 250, 140 } };
        private static readonly double[,] Swr = { { 0, 1.0 }, { 12, 1.0 }, { 39, 1.35 }, { 65, 1.5 }, { 89, 2.0 }, { 242, 5.0 } };

        private static double Interp(double raw, Func<int, double> x, Func<int, double> y, int n)
        {
            if (raw <= x(0)) return y(0);
            for (int i = 1; i < n; i++)
                if (raw <= x(i)) return y(i - 1) + (y(i) - y(i - 1)) * (raw - x(i - 1)) / (x(i) - x(i - 1));
            return y(n - 1);
        }

        /// <summary>dB relativ zu S9 (S9 = 0, S0 = −54, S9+60 = 60).</summary>
        public static double SDb(int raw) { return Interp(raw, i => Str[i, 0], i => Str[i, 1], Str.GetLength(0)); }
        public static double PoWatts(int raw) { return Interp(raw, i => Po[i, 0], i => Po[i, 1], Po.GetLength(0)); }
        public static double SwrValue(int raw) { return Interp(raw, i => Swr[i, 0], i => Swr[i, 1], Swr.GetLength(0)); }

        /// <summary>Zeigerstellung 0…1: S1…S9 auf den ersten 60 %, S9…+60 dB auf den restlichen 40 %.</summary>
        public static double SPos(int raw)
        {
            double db = SDb(raw);
            if (db <= 0) return Math.Max(-0.03, (9 + db / 6 - 1) / 8 * 0.6);
            return 0.6 + db / 60 * 0.4;
        }

        public static string SText(int raw)
        {
            double db = SDb(raw);
            if (db <= 0) return "S" + Math.Max(0, (int)Math.Round(9 + db / 6));
            return "S9+" + (int)(Math.Round(db / 10) * 10);
        }

        /// <summary>Vorverstärkung in dB je Stellung von IPO/AMP (PA0: 0 = IPO, 1 = AMP1, 2 = AMP2) – Näherungswerte.</summary>
        public static int AmpGainDb(int amp) { return amp == 1 ? 10 : amp == 2 ? 20 : 0; }
        /// <summary>Dämpfung des Abschwächers (RA0 = 1) in dB – Näherungswert.</summary>
        public const int AttDb = 12;

        /// <summary>
        /// Ungefährer Empfangspegel in dBm. Bezug nach IARU: S9 = −73 dBm bis 30 MHz, −93 dBm darüber.
        /// Vorverstärker wird abgezogen, Abschwächer hinzugerechnet; unbekannte Stellung (−1) = keine Korrektur.
        /// </summary>
        public static double Dbm(int raw, long freqHz, int amp, int att)
        {
            double s9 = freqHz > 30000000 ? -93 : -73;
            return s9 + SDb(raw) - AmpGainDb(amp) + (att == 1 ? AttDb : 0);
        }

        /// <summary>„≈ −95 dBm“ (mit echtem Minuszeichen).</summary>
        public static string DbmText(double dbm)
        {
            int v = (int)Math.Round(dbm);
            return "≈ " + (v < 0 ? "−" + (-v) : v.ToString()) + " dBm";
        }

        /// <summary>Kürzel der eingerechneten Korrektur: „AMP1“, „AMP2“, „ATT“, „AMP1 · ATT“; leer ohne Korrektur.</summary>
        public static string GainMark(int amp, int att)
        {
            string a = amp == 1 ? "AMP1" : amp == 2 ? "AMP2" : "";
            if (att == 1) a = a.Length > 0 ? a + " · ATT" : "ATT";
            return a;
        }
    }

    /// <summary>Analoges S-Meter im Kopfbereich. Vier Ansichten, Doppelklick schaltet weiter.
    /// Beim Senden (PO &gt; 0) zeigt Ansicht C die Leistung, die anderen SWR/PO als Text.</summary>
    public class SMeterControl : Control
    {
        public static readonly string[] StyleNames = { "Klassisch", "Dunkel", "Doppelskala S/PO", "Kantenzeiger", "Balken" };
        public const int BarStyle = 4;

        private int style = 1;
        private double shownS = -0.03, shownP, targetS = -0.03, targetP;
        private int sRaw = -1, poRaw = -1, swrRaw = -1, alcRaw = -1;
        /// <summary>Stellung IPO/AMP (0–2) und ATT (0/1) laut Gerät, −1 = noch unbekannt; Frequenz für den dBm-Bezug.</summary>
        private int amp = -1, att = -1;
        private long freqHz;
        private bool active;
        private readonly Timer anim = new Timer { Interval = 40 };
        private DateTime nameUntil = DateTime.MinValue;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);
        private readonly Font f13 = new Font("Segoe UI Semibold", 13f, GraphicsUnit.Pixel);
        private readonly Font f9 = new Font("Segoe UI", 9f, GraphicsUnit.Pixel);
        private readonly Font f10 = new Font("Segoe UI", 10f, GraphicsUnit.Pixel);
        private readonly ToolTip tip = new ToolTip();

        public event Action MeterStyleChanged;

        public SMeterControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(200, RadioDisplay.HeaderBoxHeight);
            Cursor = Cursors.Hand;
            tip.SetToolTip(this, L.T("Doppelklick: Anzeige wechseln") + "\n" + L.T("dBm: Näherungswert aus dem S-Meter (nicht kalibriert), Vorverstärker und Abschwächer eingerechnet"));
            anim.Tick += (s, e) => Step();
            anim.Start();
        }

        public int MeterStyle
        {
            get { return style; }
            set { style = ((value % StyleNames.Length) + StyleNames.Length) % StyleNames.Length; Invalidate(); }
        }

        public bool Transmitting { get { return poRaw > 8; } }

        /// <summary>Neue Messwerte (Rohwerte 0–255, −1 = unbekannt). active = false: Zeiger fällt auf Ruhestellung.</summary>
        public void SetValues(bool live, int s, int po, int swr, int alc = -1, long frequencyHz = 0)
        {
            active = live; sRaw = s; poRaw = po; swrRaw = swr; alcRaw = alc;
            if (frequencyHz > 0 || !live) freqHz = frequencyHz;
            if (!live) amp = att = -1;
            targetS = live && s >= 0 && !Transmitting ? MeterCal.SPos(s) : -0.03;
            targetP = live && Transmitting ? Math.Min(1.03, MeterCal.PoWatts(po) / 100.0) : 0;
        }

        /// <summary>Stellung von Vorverstärker („AMP“) oder Abschwächer („ATT“) aus dem Live-Betrieb, für die dBm-Korrektur.</summary>
        public void SetGain(string key, string value)
        {
            int v;
            if (!int.TryParse(value, out v)) v = -1;
            if (key == "AMP" && v != amp) { amp = v; Invalidate(); }
            else if (key == "ATT" && v != att) { att = v; Invalidate(); }
        }

        /// <summary>Empfangsanzeige „S7 · ≈ −95 dBm“; nur S-Wert, solange die Frequenz unbekannt ist; null beim Senden oder ohne Wert.</summary>
        private string RxText()
        {
            if (!active || sRaw < 0 || Transmitting) return null;
            string s = MeterCal.SText(sRaw);
            return freqHz > 0 ? s + " · " + MeterCal.DbmText(MeterCal.Dbm(sRaw, freqHz, amp, att)) : s;
        }

        /// <summary>Kürzel oben rechts, welche Korrektur eingerechnet ist („AMP1“, „ATT“ …).</summary>
        private void GainMarkAt(Graphics g, Color c, float y)
        {
            if (RxText() == null || freqHz <= 0) return;
            string m = MeterCal.GainMark(amp, att);
            if (m.Length == 0) return;
            using (var b = new SolidBrush(c)) using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(m, f9, b, 196, y, sf);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            MeterStyle = style + 1;
            nameUntil = DateTime.Now.AddSeconds(1.5);
            var h = MeterStyleChanged; if (h != null) h();
        }

        private void Step()
        {
            bool showName = DateTime.Now < nameUntil;
            double ds = targetS - shownS, dp = targetP - shownP;
            if (Math.Abs(ds) < 0.002 && Math.Abs(dp) < 0.002 && !showName && nameShown == showName) return;
            shownS += ds * 0.25; shownP += dp * 0.25;
            nameShown = showName;
            Invalidate();
        }
        private bool nameShown;

        protected override void Dispose(bool disposing)
        {
            if (disposing) { anim.Dispose(); f11.Dispose(); f13.Dispose(); f9.Dispose(); f10.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- Zeichnen (logisch 200 × 80)

        private const float A0 = -0.72f, A1 = 0.72f, CX = 100, CY = 150;
        private static float Ang(double p) { return (float)(A0 + (A1 - A0) * p); }
        private static PointF P(float r, float a) { return new PointF(CX + r * (float)Math.Sin(a), CY - r * (float)Math.Cos(a)); }

        private struct Tick { public double Pos; public string Text; public bool Major; }

        private static Tick[] STicks()
        {
            var t = new System.Collections.Generic.List<Tick>();
            for (int n = 1; n <= 9; n++) t.Add(new Tick { Pos = (n - 1) / 8.0 * 0.6, Text = n % 2 == 1 ? n.ToString() : "", Major = n % 2 == 1 });
            for (int k = 1; k <= 6; k++) t.Add(new Tick { Pos = 0.6 + k / 6.0 * 0.4, Text = k % 2 == 0 ? "+" + k * 10 : "", Major = k % 2 == 0 });
            return t.ToArray();
        }
        private static readonly Tick[] SScale = STicks();
        private static readonly Tick[] PoScale =
        {
            new Tick { Pos = 0, Major = true }, new Tick { Pos = 0.1 }, new Tick { Pos = 0.25, Text = "25", Major = true },
            new Tick { Pos = 0.5, Text = "50", Major = true }, new Tick { Pos = 0.75, Text = "75", Major = true }, new Tick { Pos = 1, Major = true }
        };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            g.ScaleTransform(Width / 200f, Height / 80f);
            using (var face = new GraphicsPath())
            {
                face.AddArc(0, 0, 12, 12, 180, 90); face.AddArc(188, 0, 12, 12, 270, 90);
                face.AddArc(188, 68, 12, 12, 0, 90); face.AddArc(0, 68, 12, 12, 90, 90); face.CloseFigure();
                g.SetClip(face);
                switch (style)
                {
                    case 0: PaintClassic(g); break;
                    case 2: PaintDual(g); break;
                    case 3: PaintEdge(g); break;
                    case BarStyle:
                        string rx = RxText();
                        MeterBars.PaintRows(g, f11, 200, active, true, sRaw, poRaw, swrRaw, alcRaw, shownS, rx != null && rx.Contains(" · ") ? rx.Substring(rx.IndexOf(" · ") + 3) : null);
                        break;
                    default: PaintDark(g); break;
                }
                if (nameShown)
                {
                    string n = L.T(StyleNames[style]);
                    var sz = g.MeasureString(n, f11);
                    var r = new RectangleF(100 - sz.Width / 2 - 6, 2, sz.Width + 12, sz.Height + 2);
                    using (var b = new SolidBrush(Color.FromArgb(220, 20, 24, 30))) g.FillRectangle(b, r);
                    g.DrawString(n, f11, Brushes.White, r.X + 6, r.Y + 1);
                }
                g.ResetClip();
            }
        }

        private void ArcScale(Graphics g, float r, Tick[] ticks, Color ink, Color red, double redFrom, bool labelsInside)
        {
            float startDeg = -90 + A0 * 180 / (float)Math.PI, spanDeg = (A1 - A0) * 180 / (float)Math.PI;
            using (var p = new Pen(ink, 1.5f)) g.DrawArc(p, CX - r, CY - r, 2 * r, 2 * r, startDeg, spanDeg * (float)redFrom);
            if (redFrom < 1)
                using (var p = new Pen(red, 3.5f)) g.DrawArc(p, CX - r - 1, CY - r - 1, 2 * r + 2, 2 * r + 2, startDeg + spanDeg * (float)redFrom, spanDeg * (float)(1 - redFrom));
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                foreach (var k in ticks)
                {
                    float a = Ang(k.Pos);
                    var c = k.Pos > redFrom + 1e-6 ? red : ink;
                    float len = k.Major ? 7 : 4;
                    using (var p = new Pen(c, k.Major ? 1.6f : 1f))
                        g.DrawLine(p, P(r, a), P(labelsInside ? r + len - 1 : r - len, a));
                    if (!string.IsNullOrEmpty(k.Text))
                        using (var b = new SolidBrush(c)) g.DrawString(k.Text, f11, b, P(labelsInside ? r - 9 : r + 10, a), sf);
                }
        }

        private void Needle(Graphics g, double pos, Color c)
        {
            float a = Ang(Math.Max(-0.03, Math.Min(1.03, pos)));
            using (var p = new Pen(c, 1.6f)) g.DrawLine(p, P(40, a), P(124, a));
        }

        private string TxText()
        {
            if (!Transmitting) return null;
            string s = Math.Round(MeterCal.PoWatts(poRaw)) + " W";
            if (swrRaw >= 0) s += "  ·  SWR " + MeterCal.SwrValue(swrRaw).ToString("0.0");
            return s;
        }

        private static void Center(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(s, f, b, x, y, sf);
        }

        private void PaintClassic(Graphics g)
        {
            Color ink = Color.FromArgb(43, 33, 18), red = Color.FromArgb(179, 38, 30);
            g.Clear(active ? Color.FromArgb(236, 201, 122) : Color.FromArgb(150, 128, 84));
            ArcScale(g, 118, SScale, ink, red, 0.6, false);
            Needle(g, shownS, Color.FromArgb(26, 20, 10));
            using (var b = new SolidBrush(Color.FromArgb(90, 68, 32))) g.FillRectangle(b, 0, 66, 200, 14);
            using (var b = new SolidBrush(Color.FromArgb(246, 226, 180))) { g.DrawString("S", f11, b, 6, 66); g.DrawString("dB", f11, b, 178, 66); }
            Center(g, TxText() ?? RxText() ?? "", f11, Color.FromArgb(246, 226, 180), 100, 73);
            GainMarkAt(g, Color.FromArgb(90, 68, 32), 1);
        }

        private void PaintDark(Graphics g)
        {
            Color ink = Color.FromArgb(174, 182, 194), red = Color.FromArgb(229, 83, 75);
            g.Clear(Color.FromArgb(12, 16, 23));
            ArcScale(g, 118, SScale, ink, red, 0.6, false);
            using (var b = new SolidBrush(ink)) g.DrawString("S", f11, b, 3, 63);
            Needle(g, shownS, Color.FromArgb(255, 159, 67));
            string tx = TxText();
            if (tx != null || RxText() == null) Center(g, tx ?? "–", f13, Color.FromArgb(232, 234, 237), 100, 70);
            else
            {
                // S-Wert, darunter dBm kleiner und gedämpft
                Center(g, MeterCal.SText(sRaw), f13, Color.FromArgb(232, 234, 237), 100, 64);
                if (freqHz > 0) Center(g, MeterCal.DbmText(MeterCal.Dbm(sRaw, freqHz, amp, att)), f10, Color.FromArgb(128, 137, 150), 100, 75);
            }
            GainMarkAt(g, Color.FromArgb(111, 168, 238), 1);
        }

        private void PaintDual(Graphics g)
        {
            Color ink = Color.FromArgb(174, 182, 194), red = Color.FromArgb(229, 83, 75), blue = Color.FromArgb(111, 168, 238);
            g.Clear(Color.FromArgb(12, 16, 23));
            ArcScale(g, 118, SScale, ink, red, 0.6, false);
            ArcScale(g, 96, PoScale, blue, blue, 1, true);
            using (var b = new SolidBrush(blue)) g.DrawString("PO", f11, b, 3, 63);
            if (Transmitting && swrRaw >= 0)
                using (var b = new SolidBrush(ink)) g.DrawString("SWR " + MeterCal.SwrValue(swrRaw).ToString("0.0"), f11, b, 4, 1);
            else if (RxText() != null)
                using (var b = new SolidBrush(ink)) g.DrawString(RxText(), f11, b, 4, 1);
            GainMarkAt(g, blue, 3);
            Needle(g, Transmitting ? shownP : shownS, Color.FromArgb(255, 159, 67));
        }

        private void PaintEdge(Graphics g)
        {
            Color ink = Color.FromArgb(223, 231, 242), red = Color.FromArgb(255, 123, 114);
            g.Clear(Color.FromArgb(16, 41, 74));
            using (var b = new SolidBrush(Color.FromArgb(11, 29, 54))) { g.FillRectangle(b, 0, 0, 200, 9); g.FillRectangle(b, 0, 71, 200, 9); }
            const float L0 = 18, R0 = 182;
            Func<double, float> px = p => L0 + (R0 - L0) * (float)p;
            using (var p = new Pen(ink, 1.5f)) g.DrawLine(p, px(0), 44, px(0.6), 44);
            using (var p = new Pen(red, 3.5f)) g.DrawLine(p, px(0.6), 45, px(1), 45);
            foreach (var k in SScale)
            {
                var c = k.Pos > 0.6 + 1e-6 ? red : ink;
                using (var p = new Pen(c, k.Major ? 1.6f : 1f)) g.DrawLine(p, px(k.Pos), 44, px(k.Pos), 44 - (k.Major ? 8 : 4));
                if (!string.IsNullOrEmpty(k.Text)) Center(g, k.Text, f11, c, px(k.Pos), 26);
            }
            using (var b = new SolidBrush(ink)) { g.DrawString("S", f11, b, 3, 52); g.DrawString("dB", f11, b, 181, 52); }
            string tx = TxText() ?? RxText();
            if (tx != null) Center(g, tx, f11, ink, 100, 60);
            GainMarkAt(g, ink, -1);
            float x = px(Math.Max(-0.03, Math.Min(1.02, shownS)));
            using (var p = new Pen(Color.FromArgb(255, 77, 61), 2f)) g.DrawLine(p, x, 12, x, 68);
        }
    }

    /// <summary>Balkenanzeigen S / PO / SWR / ALC (logisch W × 80). Wird vom S-Meter (Ansicht „Balken“) und vom Block daneben benutzt.</summary>
    public static class MeterBars
    {
        private static readonly Color Face = Color.FromArgb(12, 16, 23), Track = Color.FromArgb(36, 40, 47), Ink = Color.FromArgb(174, 182, 194),
            Text = Color.FromArgb(232, 234, 237), Blue = Color.FromArgb(59, 139, 235), Red = Color.FromArgb(229, 83, 75),
            Green = Color.FromArgb(63, 185, 80), Amber = Color.FromArgb(210, 153, 34), Dim = Color.FromArgb(93, 100, 112);

        /// <param name="dbmText">„≈ −95 dBm“ unter dem S-Wert (statt der Skalenzahl „+60“), null = ohne.</param>
        public static void PaintRows(Graphics g, Font f, float w, bool active, bool withS, int sRaw, int poRaw, int swrRaw, int alcRaw, double sPos, string dbmText = null)
        {
            g.Clear(Face);
            bool tx = active && poRaw > 8;
            float x0 = 34, x1 = w - 48;
            using (var sfR = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var sfL = new StringFormat { LineAlignment = StringAlignment.Center })
            using (var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                Action<string, float, double, Color, string> row = (label, y, frac, col, value) =>
                {
                    using (var b = new SolidBrush(Ink)) g.DrawString(label, f, b, 4, y + 5, sfL);
                    using (var b = new SolidBrush(Track)) g.FillRectangle(b, x0, y, x1 - x0, 10);
                    if (frac > 0) using (var b = new SolidBrush(col)) g.FillRectangle(b, x0, y, (float)((x1 - x0) * Math.Min(1, frac)), 10);
                    using (var b = new SolidBrush(value == "–" ? Dim : Text)) g.DrawString(value, f, b, w - 4, y + 5, sfR);
                };
                float y = 6;
                if (withS)
                {
                    double p = Math.Max(0, Math.Min(1, sPos));
                    using (var b = new SolidBrush(Ink)) g.DrawString("S", f, b, 4, y + 5, sfL);
                    using (var b = new SolidBrush(Track)) g.FillRectangle(b, x0, y, x1 - x0, 10);
                    float split = x0 + (x1 - x0) * 0.6f;
                    if (active && !tx && p > 0)
                    {
                        using (var b = new SolidBrush(Blue)) g.FillRectangle(b, x0, y, (float)((x1 - x0) * Math.Min(p, 0.6)), 10);
                        if (p > 0.6) using (var b = new SolidBrush(Red)) g.FillRectangle(b, split, y, (float)((x1 - x0) * (p - 0.6)), 10);
                    }
                    string[] lab = { "1", "3", "5", "7", "9", "+20", "+60" };
                    double[] pos = { 0, 0.15, 0.3, 0.45, 0.6, 0.7333, 1 };
                    bool dbm = dbmText != null && active && !tx;
                    for (int i = 0; i < lab.Length - (dbm ? 1 : 0); i++)
                        using (var b = new SolidBrush(pos[i] > 0.6 ? Red : Dim)) g.DrawString(lab[i], f, b, x0 + (x1 - x0) * (float)pos[i], y + 18, sfC);
                    using (var b = new SolidBrush(active && !tx && sRaw >= 0 ? Text : Dim))
                        g.DrawString(active && !tx && sRaw >= 0 ? MeterCal.SText(sRaw) : "–", f, b, w - 4, y + 5, sfR);
                    if (dbm) using (var b = new SolidBrush(Ink)) g.DrawString(dbmText, f, b, w - 4, y + 18, sfR);
                    y = 32;
                }
                else y = 8;
                float step = withS ? 15 : 23;
                double watts = tx ? MeterCal.PoWatts(poRaw) : 0;
                row("PO", y, watts / 100, Blue, tx ? Math.Round(watts) + " W" : "–");
                double swr = tx && swrRaw >= 0 ? MeterCal.SwrValue(swrRaw) : 1;
                row("SWR", y + step, tx && swrRaw >= 0 ? (swr - 1) / 2 : 0, swr < 1.5 ? Green : swr < 3 ? Amber : Red, tx && swrRaw >= 0 ? swr.ToString("0.0") : "–");
                double alc = tx && alcRaw >= 0 ? Math.Min(1, alcRaw / 64.0) : 0;
                row("ALC", y + 2 * step, alc, alc < 0.5 ? Blue : Amber, tx && alcRaw >= 0 ? (int)Math.Round(alc * 100) + " %" : "–");
            }
        }
    }

    /// <summary>Block mit PO / SWR / ALC neben den analogen S-Meter-Ansichten.</summary>
    public class MeterBarsControl : Control
    {
        private bool active; private int poRaw = -1, swrRaw = -1, alcRaw = -1;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);

        public MeterBarsControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(170, RadioDisplay.HeaderBoxHeight);
        }

        public void SetValues(bool live, int po, int swr, int alc)
        {
            if (live == active && po == poRaw && swr == swrRaw && alc == alcRaw) return;
            active = live; poRaw = po; swrRaw = swr; alcRaw = alc; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            float k = Height / 80f, w = Width / k;
            g.ScaleTransform(k, k);
            using (var face = new GraphicsPath())
            {
                face.AddArc(0, 0, 12, 12, 180, 90); face.AddArc(w - 12, 0, 12, 12, 270, 90);
                face.AddArc(w - 12, 68, 12, 12, 0, 90); face.AddArc(0, 68, 12, 12, 90, 90); face.CloseFigure();
                g.SetClip(face);
                MeterBars.PaintRows(g, f11, w, active, false, -1, poRaw, swrRaw, alcRaw, 0);
                g.ResetClip();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) f11.Dispose();
            base.Dispose(disposing);
        }
    }
}
