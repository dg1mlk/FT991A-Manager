using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Kleines NF-Anzeigefeld im Kopfbereich (neben dem NF-Spektrum). Doppelklick wechselt die Ansicht:
    /// Oszilloskop (Standard), Spektrum als Kurve (0–3 kHz) und Pegelanzeige mit Spitzenwert.
    /// Die Samples liefert der NF-Wasserfall (gemeinsamer Audioeingang).
    /// </summary>
    public sealed class AudioScope : Control
    {
        public const int ModeCount = 4;
        private const int EqBands = 12, EqSegments = 10;
        private readonly float[] eqLevel = new float[EqBands], eqPeak = new float[EqBands];
        private int eqTick;
        private static readonly string[] Names = { "Oszilloskop", "NF-Kurve", "NF-Pegel", "Equalizer" };
        private const int Ring = 32768, LabelH = 14;
        /// <summary>Zeitbasis des Oszilloskops: Abtastwerte je Pixel (Mausrad).</summary>
        private static readonly int[] Steps = { 1, 2, 4, 8, 16, 32, 64 };
        private int timeBase;
        private string spanText = "";
        /// <summary>Abtastrate des Audioeingangs (für die Zeitangabe).</summary>
        public int SampleRate = 48000;

        private readonly float[] ring = new float[Ring];
        private int pos;
        private readonly object sync = new object();
        private float[] spectrum;
        private double level, peak;
        private bool active;
        private readonly Timer refresh = new Timer { Interval = 50 };
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);
        private readonly ToolTip tip = new ToolTip();
        private int mode;

        /// <summary>Ansicht 0 = Oszilloskop, 1 = NF-Kurve, 2 = NF-Pegel (wird gespeichert).</summary>
        public int Mode
        {
            get { return mode; }
            set { mode = ((value % ModeCount) + ModeCount) % ModeCount; Invalidate(); }
        }

        public event Action ModeChanged;

        /// <summary>Stufe der Zeitbasis 0 … 6 (wird gespeichert).</summary>
        public int TimeBase
        {
            get { return timeBase; }
            set { timeBase = Math.Max(0, Math.Min(Steps.Length - 1, value)); Invalidate(); }
        }

        public event Action TimeBaseChanged;        /// <summary>
        /// Mausrad über dem Oszilloskop immer auswerten, auch wenn ein anderes Feld den Fokus hat (Windows schickt
        /// WM_MOUSEWHEEL an das Fokus-Element). Ein Nachrichtenfilter leitet es an das Scope unter dem Mauszeiger.
        /// </summary>
        private sealed class WheelFilter : IMessageFilter
        {
            public static readonly System.Collections.Generic.List<AudioScope> Scopes = new System.Collections.Generic.List<AudioScope>();
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020A) return false; // WM_MOUSEWHEEL
                foreach (var s in Scopes.ToArray())
                {
                    if (s.IsDisposed || !s.Visible || !s.IsHandleCreated) continue;
                    var p = s.PointToClient(Cursor.Position);
                    if (!s.ClientRectangle.Contains(p)) continue;
                    int delta = (short)((long)m.WParam >> 16 & 0xFFFF);
                    s.Wheel(delta);
                    return true;
                }
                return false;
            }
        }
        private static bool filterAdded;

        private void Wheel(int delta)
        {
            if (mode != 0) return;
            int old = timeBase;
            TimeBase = timeBase + (delta < 0 ? 1 : -1); // nach unten: längere Zeitspanne
            if (timeBase != old) { var h = TimeBaseChanged; if (h != null) h(); }
        }

        public AudioScope()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(150, RadioDisplay.HeaderBoxHeight);
            WheelFilter.Scopes.Add(this);

            if (!filterAdded) { Application.AddMessageFilter(new WheelFilter()); filterAdded = true; }
            tip.SetToolTip(this, L.T("Doppelklick: Oszilloskop, NF-Kurve, NF-Pegel oder Equalizer") + "\n" + L.T("Mausrad: Zeitbasis des Oszilloskops"));
            // Equalizer ruhiger: nur jeden zweiten Takt (alle 100 ms) neu, die anderen Ansichten weiter alle 50 ms
            refresh.Tick += (s, e) => { if (mode != 3) Invalidate(); else if (++eqTick % 2 == 0) { StepEqualizer(); Invalidate(); } };
            refresh.Start();
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            Mode = mode + 1;
            var h = ModeChanged; if (h != null) h();
        }

        /// <summary>Neue Samples (−1…1) aus dem Aufnahme-Thread.</summary>
        public void AddSamples(float[] samples, int count)
        {
            double sum = 0, max = 0;
            lock (sync)
            {
                for (int i = 0; i < count; i++)
                {
                    float s = samples[i];
                    ring[pos] = s; pos = (pos + 1) % Ring;
                    sum += s * s; if (Math.Abs(s) > max) max = Math.Abs(s);
                }
                if (count > 0)
                {
                    double rms = Math.Sqrt(sum / count);
                    level = level * 0.7 + rms * 0.3;
                    peak = Math.Max(max, peak * 0.97);
                }
                active = true;
            }
        }

        /// <summary>Neue Spektrumzeile in dB (0–3 kHz) vom Wasserfall.</summary>
        public void AddSpectrum(float[] line)
        {
            lock (sync) spectrum = line;
        }

        /// <summary>Audio aus: Anzeige leeren.</summary>
        public void Clear()
        {
            lock (sync) { Array.Clear(ring, 0, Ring); spectrum = null; level = peak = 0; active = false; }
            Invalidate();
        }

        /// <summary>Für Bildschirmfotos: Beispielsignal.</summary>
        public void Demo()
        {
            var s = new float[Ring];
            for (int i = 0; i < Ring; i++) s[i] = (float)(0.45 * Math.Sin(2 * Math.PI * 700 * i / 12000.0) + 0.15 * Math.Sin(2 * Math.PI * 1900 * i / 12000.0));
            AddSamples(s, Ring);
            var line = new float[200];
            for (int i = 0; i < line.Length; i++) line[i] = (float)(-85 + 50 * Math.Exp(-Math.Pow((i - 47) / 3.0, 2)) + 30 * Math.Exp(-Math.Pow((i - 127) / 4.0, 2)));
            AddSpectrum(line);
            for (int i = 0; i < 30; i++) StepEqualizer();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var face = new GraphicsPath())
            {
                float w = Width - 1, h = Height - 1;
                face.AddArc(0, 0, 12, 12, 180, 90); face.AddArc(w - 12, 0, 12, 12, 270, 90);
                face.AddArc(w - 12, h - 12, 12, 12, 0, 90); face.AddArc(0, h - 12, 12, 12, 90, 90); face.CloseFigure();
                using (var b = new SolidBrush(Color.Black)) g.FillPath(b, face);
                g.SetClip(face);
            }
            var area = new RectangleF(2, 2, Width - 4, Height - LabelH - 4);
            using (var grid = new Pen(Color.FromArgb(70, 76, 86), 1f) { DashStyle = DashStyle.Dot })
            {
                for (int k = 1; k < 4; k++) { float x = area.X + area.Width * k / 4f; g.DrawLine(grid, x, area.Top, x, area.Bottom); }
                g.DrawLine(grid, area.X, area.Top + area.Height / 2, area.Right, area.Top + area.Height / 2);
            }
            float[] wave = null, spec = null; double lv, pk; bool on;
            lock (sync)
            {
                on = active;
                lv = level; pk = peak;
                if (mode == 0) { wave = new float[(int)area.Width * Steps[timeBase]]; Trigger(wave); }
                else if (mode == 1 && spectrum != null) spec = (float[])spectrum.Clone();
            }
            var trace = Color.FromArgb(170, 215, 255);
            if (on && mode == 0 && wave != null)
            {
                var pts = new PointF[wave.Length];
                float mid = area.Top + area.Height / 2;

                // Automatische Verstärkung: Spitzenwert auf etwa 80 % der Höhe (leises USB-Audio wäre sonst eine flache Linie)

                float gain = (float)Math.Min(300, 0.8 / Math.Max(pk, 1e-4));
                int spp = Steps[timeBase];

                Func<float, float> yOf = v => mid - Math.Max(-1f, Math.Min(1f, v * gain)) * area.Height / 2;

                if (spp == 1) for (int i = 0; i < wave.Length; i++) pts[i] = new PointF(area.X + i, yOf(wave[i]));

                else

                {

                    // mehrere Abtastwerte je Pixel: Min-Max-Hülle wie bei einem Digitaloszilloskop (keine Alias-Muster)

                    pts = null;

                    using (var p = new Pen(trace, 1.2f))

                        for (int x = 0; x * spp < wave.Length; x++)

                        {

                            float lo = float.MaxValue, hi = float.MinValue;

                            for (int k = Math.Max(0, x * spp - 1); k < Math.Min(wave.Length, (x + 1) * spp); k++) { lo = Math.Min(lo, wave[k]); hi = Math.Max(hi, wave[k]); }

                            g.DrawLine(p, area.X + x, yOf(hi), area.X + x, yOf(lo) + 0.5f);

                        }

                }

                // Zeitspanne der Anzeige (steht in der Beschriftung)


                double ms = wave.Length * 1000.0 / Math.Max(8000, SampleRate);


                spanText = (ms < 10 ? ms.ToString("0.0") : ms.ToString("0")) + " ms";

                if (gain > 1.5f) using (var gf = new Font("Segoe UI", 7f)) TextRenderer.DrawText(g, "×" + gain.ToString("0"), gf, new Point((int)area.X + 2, (int)area.Y + 1), Color.FromArgb(120, trace));
                if (pts != null && pts.Length > 1) using (var p = new Pen(trace, 1.2f)) g.DrawLines(p, pts);
            }
            else if (on && mode == 1 && spec != null && spec.Length > 1)
            {
                double floor = -90;
                var pts = new PointF[spec.Length];
                for (int i = 0; i < spec.Length; i++)
                {
                    double v = Math.Max(0, Math.Min(1, (spec[i] - floor) / 50.0));
                    pts[i] = new PointF(area.X + area.Width * i / (spec.Length - 1), (float)(area.Bottom - v * area.Height));
                }
                using (var p = new Pen(trace, 1.2f)) g.DrawLines(p, pts);
            }
            else if (on && mode == 3) DrawEqualizer(g, area);
            else if (on && mode == 2)
            {
                // Pegel in dBFS: −60 … 0 dB, Spitzenwert als Strich, ab −6 dB rot
                Func<double, float> dbx = a =>
                {
                    double db = a > 0 ? 20 * Math.Log10(a) : -60;
                    return (float)(area.Width * Math.Max(0, Math.Min(1, (db + 60) / 60)));
                };
                var bar = new RectangleF(area.X + 4, area.Top + area.Height / 2 - 7, area.Width - 8, 14);
                using (var b = new SolidBrush(Color.FromArgb(30, 34, 40))) g.FillRectangle(b, bar);
                float lw = dbx(lv) * bar.Width / area.Width;
                float hot = bar.Width * 54 / 60f;
                using (var b = new SolidBrush(Color.FromArgb(60, 140, 230))) g.FillRectangle(b, bar.X, bar.Y, Math.Min(lw, hot), bar.Height);
                if (lw > hot) using (var b = new SolidBrush(Color.FromArgb(226, 75, 74))) g.FillRectangle(b, bar.X + hot, bar.Y, lw - hot, bar.Height);
                float px = bar.X + dbx(pk) * bar.Width / area.Width;
                using (var p = new Pen(pk >= 0.5 ? Color.FromArgb(226, 75, 74) : Color.FromArgb(220, 225, 232), 2f)) g.DrawLine(p, px, bar.Y - 2, px, bar.Bottom + 2);
                double pdb = pk > 0 ? 20 * Math.Log10(pk) : -60;
                using (var b = new SolidBrush(Color.FromArgb(174, 182, 194)))
                    g.DrawString(L.F("Spitze {0:0} dB", Math.Max(-60, pdb)), f11, b, bar.X, bar.Bottom + 2);
            }
            using (var b = new SolidBrush(Color.FromArgb(120, 128, 140)))
            using (var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(L.T(Names[mode]) + (mode == 0 && spanText.Length > 0 ? " · " + spanText : ""), f11, b, Width / 2f, Height - LabelH / 2f - 1, sfC);
                if (!on) using (var t = new SolidBrush(Color.FromArgb(174, 182, 194))) g.DrawString(L.T("Audio aus"), f11, t, Width / 2f, (Height - LabelH) / 2f, sfC);
            }
            g.ResetClip();
        }

        /// <summary>Equalizer-Ansicht: Spektrum in 12 Bänder (0–3 kHz) zusammenfassen; Balken steigen gedämpft, fallen langsam, Spitzen sinken nach.</summary>
        private void StepEqualizer()
        {
            float[] spec;
            lock (sync) spec = spectrum;
            for (int b = 0; b < EqBands; b++)
            {
                float v = 0;
                if (spec != null && spec.Length >= EqBands)
                {
                    int from = spec.Length * b / EqBands, to = Math.Max(from + 1, spec.Length * (b + 1) / EqBands);
                    float max = -200;
                    for (int i = from; i < to && i < spec.Length; i++) max = Math.Max(max, spec[i]);
                    v = (float)Math.Max(0, Math.Min(1, (max + 90) / 50.0));
                }
                eqLevel[b] = v > eqLevel[b] ? eqLevel[b] + (v - eqLevel[b]) * 0.6f : eqLevel[b] * 0.88f;
                eqPeak[b] = eqLevel[b] > eqPeak[b] ? eqLevel[b] : Math.Max(0, eqPeak[b] - 0.012f);
            }
        }

        private void DrawEqualizer(Graphics g, RectangleF area)
        {
            g.SmoothingMode = SmoothingMode.None;
            const float gap = 2;
            float bw = (area.Width - 2 - gap * (EqBands - 1)) / EqBands, sh = area.Height / EqSegments;
            for (int b = 0; b < EqBands; b++)
            {
                float x = area.X + 1 + b * (bw + gap);
                int on = (int)Math.Round(eqLevel[b] * EqSegments);
                for (int k = 0; k < EqSegments; k++)
                {
                    var c = k >= 8 ? Color.FromArgb(226, 75, 74) : k >= 6 ? Color.FromArgb(239, 159, 39) : Color.FromArgb(99, 200, 80);
                    if (k >= on) c = Color.FromArgb(30, c);
                    float y = area.Bottom - (k + 1) * sh;
                    using (var br = new SolidBrush(c)) g.FillRectangle(br, x, y + 0.5f, bw, Math.Max(1, sh - 1.2f));
                }
                int p = Math.Min(EqSegments - 1, (int)Math.Round(eqPeak[b] * EqSegments) - 1);
                if (p >= 0)
                    using (var br = new SolidBrush(Color.FromArgb(232, 238, 245))) g.FillRectangle(br, x, area.Bottom - (p + 1) * sh + 0.5f, bw, 1);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        /// <summary>Oszilloskop: ab dem letzten Nulldurchgang nach oben anzeigen (stehendes Bild), sonst die neuesten Samples.</summary>
        private void Trigger(float[] wave)
        {
            int n = wave.Length;
            int start = (pos - n - 1 + Ring) % Ring;
            for (int back = 0; back < Ring - 2 * n; back++)
            {
                int i = (pos - n - 1 - back + 2 * Ring) % Ring;
                if (ring[i] <= 0 && ring[(i + 1) % Ring] > 0) { start = i; break; }
            }
            for (int k = 0; k < n; k++) wave[k] = ring[(start + k) % Ring];
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { WheelFilter.Scopes.Remove(this); refresh.Dispose(); f11.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
