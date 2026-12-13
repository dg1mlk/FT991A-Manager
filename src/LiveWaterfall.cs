using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>Kleines NF-Spektrum mit Wasserfall (0–3 kHz) aus dem USB-Audio des FT-991A („USB Audio CODEC“).
    /// Nur Aufnahme, nie Wiedergabe. Klick schaltet ein/aus.</summary>
    public class LiveWaterfall : Control
    {
        private const int FftSize = 4096, Hop = 2048, SpecH = 26, LabelH = 14;
        // ruhige Darstellung: etwa 7 Wasserfallzeilen pro Sekunde, jede gemittelt über mehrere FFTs; Spektrumlinie zusätzlich geglättet
        private const double LinesPerSecond = 7, TraceSmoothing = 0.3;
        /// <summary>Obere Grenze der Anzeige: 3 kHz (SSB, CW, Daten), 5 kHz bei AM und FM (breiterer NF-Bereich).</summary>
        public double MaxHz { get { return maxHz; } set { if (maxHz != value) { maxHz = value; lastLine = null; Invalidate(); } } }
        private volatile int maxHzInt = 3000;
        private double maxHz { get { return maxHzInt; } set { maxHzInt = (int)value; } }

        private Thread worker;
        private CancellationTokenSource cts;
        private volatile bool running;
        private string message;
        private float[] lastLine;
        private Bitmap fall;
        private int[] pixels;
        private double floorDb = -90;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);
        private readonly ToolTip tip = new ToolTip();

        /// <summary>Vom Nutzer per Klick abgeschaltet (wird gespeichert).</summary>
        public bool UserOff;
        public event Action UserOffChanged;
        /// <summary>Audio-Scope neben dem Wasserfall; bekommt dieselben Samples und Spektrumzeilen.</summary>
        public AudioScope Scope;

        public LiveWaterfall()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(220, RadioDisplay.HeaderBoxHeight);
            Cursor = Cursors.Hand;
            message = L.T("Audio aus");
            tip.SetToolTip(this, L.T("Klick: NF-Wasserfall ein/aus"));
        }

        public bool Running { get { return running; } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            UserOff = running;
            if (running) Stop(); else Start();
            var h = UserOffChanged; if (h != null) h();
        }

        /// <summary>Aufnahme starten (falls ein FT-991A-Audioeingang gefunden wird).</summary>
        public void Start()
        {
            if (running) return;
            AudioInputDevice dev;
            try
            {
                var all = DigitalAudioInput.ListDevices();
                dev = all.FirstOrDefault(d => d.Name.IndexOf("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch { dev = null; }
            if (dev == null) { message = L.T("kein USB-Audio"); Invalidate(); return; }
            running = true; message = null;
            cts = new CancellationTokenSource();
            var token = cts.Token;
            worker = new Thread(() => RunCapture(dev, token)) { IsBackground = true, Name = "NF-Wasserfall" };
            worker.Start();
            Invalidate();
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            try { cts.Cancel(); } catch { }
            message = L.T("Audio aus");
            lastLine = null;
            if (Scope != null) Scope.Clear();
            Invalidate();
        }

        private void RunCapture(AudioInputDevice device, CancellationToken token)
        {
            try
            {
                var ring = new float[FftSize];
                var frame = new float[FftSize];
                int pos = 0, filled = 0, sinceLast = 0, bins = 0, perLine = 3, frames = 0, sampleRate = 0;
                float[] acc = null;
                var window = new double[FftSize];
                for (int i = 0; i < FftSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));
                // gemeinsamer Eingang (src\Digital\SharedAudioInput): ein Aufnahmehandle für Decoder und Wasserfall
                SharedAudioInput.Read(device, token, rate =>
                {
                    sampleRate = rate;
                    if (Scope != null) Scope.SampleRate = rate;
                    bins = (int)(MaxHz * FftSize / rate);
                    perLine = Math.Max(1, (int)Math.Round(rate / (double)Hop / LinesPerSecond));
                }, samples =>
                {
                    var scope = Scope;
                    if (scope != null)
                    {
                        var block = new float[samples.Length];
                        for (int i = 0; i < block.Length; i++) block[i] = samples[i] / 32768f;
                        scope.AddSamples(block, block.Length);
                    }
                    foreach (var s in samples)
                    {
                        ring[pos] = s / 32768f;
                        pos = (pos + 1) % FftSize;
                        if (filled < FftSize) filled++;
                        if (filled == FftSize && ++sinceLast >= Hop && bins > 0)
                        {
                            sinceLast = 0;
                            for (int i = 0; i < FftSize; i++) frame[i] = ring[(pos + i) % FftSize];
                            int want = (int)(maxHzInt * (double)FftSize / sampleRate); // Bereich kann sich mit der Betriebsart ändern
                            if (want != bins) { bins = want; acc = null; frames = 0; }
                            var spec = Spectrum(frame, window, bins);
                            if (acc == null || acc.Length != spec.Length) { acc = new float[spec.Length]; frames = 0; }
                            for (int i = 0; i < spec.Length; i++) acc[i] += spec[i];
                            if (++frames < perLine) continue;
                            var line = new float[acc.Length];
                            for (int i = 0; i < acc.Length; i++) { line[i] = acc[i] / frames; acc[i] = 0; }
                            frames = 0;
                            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => AddLine(line)));
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(() => { running = false; message = L.T("Audiofehler"); tip.SetToolTip(this, ex.Message); Invalidate(); }));
            }
        }

        /// <summary>Betragsspektrum in dB für die Bins 0…bins−1.</summary>
        internal static float[] Spectrum(float[] samples, double[] window, int bins)
        {
            int n = samples.Length;
            var re = new double[n]; var im = new double[n];
            for (int i = 0; i < n; i++) re[i] = samples[i] * window[i];
            Fft(re, im);
            var db = new float[bins];
            for (int i = 0; i < bins; i++) db[i] = (float)(10 * Math.Log10(re[i] * re[i] + im[i] * im[i] + 1e-12) - 20 * Math.Log10(n / 2.0));
            return db;
        }

        private static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }

        /// <summary>Neue Spektrumzeile auf Breite des Wasserfalls bringen und oben einschieben.</summary>
        internal void AddLine(float[] db)
        {
            if (!running) return;
            if (Scope != null) Scope.AddSpectrum(db);
            int w = Math.Max(1, Width - 2), h = Math.Max(1, Height - SpecH - LabelH - 2);
            var line = new float[w];
            for (int x = 0; x < w; x++)
            {
                int b0 = x * db.Length / w, b1 = Math.Max(b0 + 1, (x + 1) * db.Length / w);
                float m = float.MinValue;
                for (int b = b0; b < b1 && b < db.Length; b++) m = Math.Max(m, db[b]);
                line[x] = m;
            }
            // Rauschboden langsam nachführen (unteres Viertel der Werte)
            var sorted = (float[])line.Clone(); Array.Sort(sorted);
            floorDb += (sorted[sorted.Length / 4] - floorDb) * 0.02;
            if (lastLine == null || lastLine.Length != line.Length) lastLine = (float[])line.Clone();
            else for (int x = 0; x < w; x++) lastLine[x] += (float)((line[x] - lastLine[x]) * TraceSmoothing);

            if (fall == null || fall.Width != w || fall.Height != h)
            {
                if (fall != null) fall.Dispose();
                fall = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                pixels = new int[w * h];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = ColorOf(0);
            }
            Array.Copy(pixels, 0, pixels, w, w * (h - 1));
            for (int x = 0; x < w; x++) pixels[x] = ColorOf((line[x] - floorDb) / 45.0);
            var data = fall.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                for (int y = 0; y < h; y++) Marshal.Copy(pixels, y * w, data.Scan0 + y * data.Stride, w);
            }
            finally { fall.UnlockBits(data); }
            Invalidate();
        }

        /// <summary>Für Bildschirmfotos/Selbsttest: synthetisches AM-Signal einspielen, ohne Soundkarte.</summary>
        internal void Demo()
        {
            running = true; message = null;
            var rnd = new Random(1);
            int bins = (int)(MaxHz * FftSize / 44100.0);
            for (int n = 0; n < 80; n++)
            {
                var db = new float[bins];
                for (int i = 0; i < bins; i++)
                {
                    double hz = i * 44100.0 / FftSize;
                    double speech = 30 * Math.Exp(-Math.Pow((hz - 600) / 350, 2)) * (0.6 + 0.4 * Math.Sin(n / 4.0 + hz / 200));
                    db[i] = (float)(-95 + rnd.NextDouble() * 6 + speech + 35 * Math.Exp(-Math.Pow((hz - 1800) / 12, 2)));
                }
                AddLine(db);
            }
        }

        // Farbverlauf wie bei üblichen Bandskopen (z. B. IC-7300): Dunkelblau → Blau → Cyan → Gelb → Rot
        private static readonly int[][] Palette = { new[] { 0, 0, 48 }, new[] { 0, 40, 210 }, new[] { 0, 210, 255 }, new[] { 255, 235, 0 }, new[] { 255, 40, 0 } };

        private static int ColorOf(double v)
        {
            v = Math.Max(0, Math.Min(1, v)) * (Palette.Length - 1);
            int i = Math.Min(Palette.Length - 2, (int)v);
            double t = v - i;
            int r = (int)(Palette[i][0] + (Palette[i + 1][0] - Palette[i][0]) * t);
            int g = (int)(Palette[i][1] + (Palette[i + 1][1] - Palette[i][1]) * t);
            int b = (int)(Palette[i][2] + (Palette[i + 1][2] - Palette[i][2]) * t);
            return unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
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
            var muted = Color.FromArgb(120, 128, 140);
            // Raster im Spektrum: senkrecht alle 500 Hz, waagerecht zwei Linien (gepunktet)
            using (var grid = new Pen(Color.FromArgb(70, 76, 86), 1f) { DashStyle = DashStyle.Dot })
            {
                for (int k = 1; k < 6; k++) { float x = 1 + (Width - 2) * k / 6f; g.DrawLine(grid, x, 1, x, SpecH); }
                g.DrawLine(grid, 1, SpecH / 3f, Width - 1, SpecH / 3f);
                g.DrawLine(grid, 1, SpecH * 2 / 3f, Width - 1, SpecH * 2 / 3f);
            }
            if (running && fall != null) g.DrawImageUnscaled(fall, 1, SpecH + 1);
            if (running && lastLine != null && lastLine.Length > 1)
            {
                var pts = new PointF[lastLine.Length + 2];
                for (int x = 0; x < lastLine.Length; x++)
                {
                    double v = Math.Max(0, Math.Min(1, (lastLine[x] - floorDb) / 45.0));
                    pts[x + 1] = new PointF(x + 1, (float)(SpecH - v * (SpecH - 3)));
                }
                pts[0] = new PointF(1, SpecH); pts[pts.Length - 1] = new PointF(lastLine.Length, SpecH);
                using (var b = new SolidBrush(Color.FromArgb(110, 60, 140, 230))) g.FillPolygon(b, pts);
                var top = new PointF[lastLine.Length]; Array.Copy(pts, 1, top, 0, top.Length);
                using (var p = new Pen(Color.FromArgb(170, 215, 255), 1f)) g.DrawLines(p, top);
            }
            using (var b = new SolidBrush(muted))
            using (var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                float y = Height - LabelH / 2f - 1;
                g.DrawString("0", f11, b, 4, y - 7);
                g.DrawString(L.T("NF-Spektrum"), f11, b, Width / 2f, y, sfC);
                using (var sfR = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    g.DrawString((MaxHz / 1000).ToString("0") + " kHz", f11, b, Width - 4, y, sfR);
                if (!running && message != null)
                    using (var t = new SolidBrush(Color.FromArgb(174, 182, 194))) g.DrawString(message, f11, t, Width / 2f, (Height - LabelH) / 2f, sfC);
            }
            g.ResetClip();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                running = false;
                try { if (cts != null) cts.Cancel(); } catch { }
                if (fall != null) fall.Dispose();
                f11.Dispose(); tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
