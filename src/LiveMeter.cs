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
    }

    /// <summary>Analoges S-Meter im Kopfbereich. Vier Ansichten, Doppelklick schaltet weiter.
    /// Beim Senden (PO &gt; 0) zeigt Ansicht C die Leistung, die anderen SWR/PO als Text.</summary>
    public class SMeterControl : Control
    {
        public static readonly string[] StyleNames = { "Klassisch", "Dunkel", "Doppelskala S/PO", "Kantenzeiger" };

        private int style = 1;
        private double shownS = -0.03, shownP, targetS = -0.03, targetP;
        private int sRaw = -1, poRaw = -1, swrRaw = -1;
        private bool active;
        private readonly Timer anim = new Timer { Interval = 40 };
        private DateTime nameUntil = DateTime.MinValue;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);
        private readonly Font f13 = new Font("Segoe UI Semibold", 13f, GraphicsUnit.Pixel);
        private readonly ToolTip tip = new ToolTip();

        public event Action StyleChanged;

        public SMeterControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(200, 76);
            Cursor = Cursors.Hand;
            tip.SetToolTip(this, L.T("Doppelklick: Anzeige wechseln"));
            anim.Tick += (s, e) => Step();
            anim.Start();
        }

        public int MeterStyle
        {
            get { return style; }
            set { style = ((value % 4) + 4) % 4; Invalidate(); }
        }

        public bool Transmitting { get { return poRaw > 8; } }

        /// <summary>Neue Messwerte (Rohwerte 0–255, −1 = unbekannt). active = false: Zeiger fällt auf Ruhestellung.</summary>
        public void SetValues(bool live, int s, int po, int swr)
        {
            active = live; sRaw = s; poRaw = po; swrRaw = swr;
            targetS = live && s >= 0 && !Transmitting ? MeterCal.SPos(s) : -0.03;
            targetP = live && Transmitting ? Math.Min(1.03, MeterCal.PoWatts(po) / 100.0) : 0;
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            MeterStyle = style + 1;
            nameUntil = DateTime.Now.AddSeconds(1.5);
            var h = StyleChanged; if (h != null) h();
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
            if (disposing) { anim.Dispose(); f11.Dispose(); f13.Dispose(); tip.Dispose(); }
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
            Center(g, TxText() ?? "", f11, Color.FromArgb(246, 226, 180), 100, 73);
        }

        private void PaintDark(Graphics g)
        {
            Color ink = Color.FromArgb(174, 182, 194), red = Color.FromArgb(229, 83, 75);
            g.Clear(Color.FromArgb(12, 16, 23));
            ArcScale(g, 118, SScale, ink, red, 0.6, false);
            using (var b = new SolidBrush(ink)) g.DrawString("S", f11, b, 3, 63);
            Needle(g, shownS, Color.FromArgb(255, 159, 67));
            string txt = TxText() ?? (active && sRaw >= 0 ? MeterCal.SText(sRaw) : "–");
            Center(g, txt, f13, Color.FromArgb(232, 234, 237), 100, 70);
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
            string tx = TxText();
            if (tx != null) Center(g, tx, f11, ink, 100, 60);
            float x = px(Math.Max(-0.03, Math.Min(1.02, shownS)));
            using (var p = new Pen(Color.FromArgb(255, 77, 61), 2f)) g.DrawLine(p, x, 12, x, 68);
        }
    }
}
