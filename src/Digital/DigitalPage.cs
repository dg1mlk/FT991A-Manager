#nullable enable
using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalPage : Panel
{
    private readonly RigControl? rig;
    private readonly DigitalSpectrum spectrum = new();
    private readonly ModernCombo devices = new() { Width = 235, AccessibleName = L.T("Audioeingang") };
    private readonly ModernButton refresh = new(L.T("Aktualisieren"));
    private readonly ModernButton listen = new(L.T("Empfang starten"), ButtonKind.Primary);
    private readonly ModernButton reset = new(L.T("Erkennung neu starten"));
    private readonly ModernButton saveImage = new(L.T("Bild speichern …"));
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 27, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label mode = new() { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TextBox text = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly PictureBox image = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly TabControl results = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 65 };
    private readonly RxTextFormatter textFormatter = new();
    private readonly StringBuilder pendingText = new();

    private ReceptionSession? capture;
    private (long FrequencyHz, char Mode)? lastTuning;
    private bool fax;
    private int imageRows;

    public DigitalPage(RigControl? rig = null)
    {
        this.rig = rig;
        if (rig is not null) rig.StatusChanged += OnRadioStatus;
        Dock = DockStyle.Fill;
        Visible = false;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 45, WrapContents = false };
        devices.Margin = new Padding(3, 5, 6, 3);
        actions.Controls.AddRange([devices, refresh, listen, reset, saveImage]);
        var textPage = new TabPage(L.T("Text"));
        textPage.Controls.Add(text);
        var imagePage = new TabPage(L.T("Bild"));
        imagePage.Controls.Add(image);
        results.TabPages.AddRange([textPage, imagePage]);
        Controls.AddRange([results, spectrum, status, mode, actions]);
        mode.Text = L.T("Automatische Betriebsart") + "  ·  CW, RTTY, " + L.T("Wetterfax") + ", SSTV, WSPR";

        SizeChanged += (_, _) => spectrum.Height = Math.Clamp((ClientSize.Height - 100) / 2, 64, 162);
        refresh.Click += (_, _) => RefreshDevices();
        devices.HandleCreated += (_, _) => Theme.ApplyScrollbars(devices, Theme.Current.IsDark);
        devices.SelectedIndexChanged += (_, _) => UpdateButtons();
        listen.Click += (_, _) =>
        {
            if (capture is null) StartReception();
            else
            {
                capture.Stop.Cancel();
                status.Text = L.T("Empfang wird gestoppt …");
                UpdateButtons();
            }
        };
        reset.Click += (_, _) => ResetRecognition();
        saveImage.Click += (_, _) => SaveImage();
        timer.Tick += (_, _) => ReadResults();
        VisibleChanged += (_, _) =>
        {
            if (Visible && capture is null) RefreshDevices();
        };
        UpdateButtons();
    }

    private void RefreshDevices()
    {
        var previous = devices.SelectedItem as AudioInputDevice;
        var entries = DigitalAudioInput.ListDevices();
        devices.Items.Clear();
        devices.Items.AddRange(entries);
        var usbInputs = entries.Where(d => d.Name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase)).ToArray();
        devices.SelectedItem =
            entries.FirstOrDefault(d => previous?.Id == d.Id && previous.Name == d.Name) ??
            entries.FirstOrDefault(d => previous?.Name == d.Name) ??
            (usbInputs.Length == 1 ? usbInputs[0] : null);
        status.Text = entries.Length == 0 ? L.T("Windows meldet keine Audioeingänge.")
            : devices.SelectedItem is null ? L.T("Audioeingang auswählen. Der FT-991A heißt in Windows meist „USB Audio CODEC“.")
            : L.T("Audioeingang ausgewählt. Empfang starten, um das Signal zu analysieren.");
        UpdateButtons();
    }

    private void StartReception()
    {
        if (devices.SelectedItem is not AudioInputDevice device) return;
        var running = new ReceptionSession();
        capture = running;
        textFormatter.Reset();
        pendingText.Clear();
        text.Clear();
        spectrum.Reset();
        ReplaceImage(null);
        imageRows = 0;
        results.TabPages[1].Text = L.T("Bild");
        results.SelectedIndex = 0;
        mode.Text = L.T("Automatische Betriebsart") + "  ·  " + L.T("Suche läuft");
        status.Text = L.T("Audioeingang wird geöffnet …");

        running.Work = Task.Factory.StartNew(() => Receive(device, running), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        timer.Start();
        UpdateButtons();
    }

    private void Receive(AudioInputDevice device, ReceptionSession running)
    {
        var token = running.Stop.Token;
        DecoderSettings settings = null!;
        DecoderEngine engine = null!;
        int generation = 0;
        SharedAudioInput.Read(device, token, sampleRate =>
        {
            settings = new DecoderSettings(DecodeMode.Auto, sampleRate, 600, 20, .08,
                2125, 170, 45.45, false, 1900, 120, 576);
            generation = running.Generation;
            engine = CreateDecoder(settings, running, generation);
            running.Results.Enqueue(() => status.Text = L.F("Audioempfang aktiv  ·  {0}  ·  {1:0.#} kHz", device.Name, sampleRate / 1000d));
        }, samples =>
        {
            int current = running.Generation;
            if (current != generation)
            {
                generation = current;
                engine = CreateDecoder(settings, running, generation);
            }
            engine.Process(samples);
        });
    }

    private DecoderEngine CreateDecoder(DecoderSettings settings, ReceptionSession running, int generation)
    {
        var engine = new DecoderEngine(settings);
        int faxRow = 0;
        void Report(Action action)
        {
            if (running.Generation != generation) return;
            running.Results.Enqueue(() =>
            {
                if (running.Generation == generation) action();
            });
        }
        void Status(string value) => Report(() => status.Text = value);

        engine.AutoStatusChanged += Status;
        engine.WsprStatusChanged += Status;
        engine.FaxStatusChanged += Status;
        engine.SstvStatusChanged += Status;
        engine.TextDecoded += value => Report(() => textFormatter.Append(value, pendingText));
        engine.AutoModeDetected += result => Report(() =>
        {
            spectrum.MarkTones(result.PrimaryFrequency, result.SecondaryFrequency);
            mode.Text = $"{result.Mode}  ·  {result.Confidence} %  ·  {result.Summary}";
            results.SelectedIndex = result.Mode is DecodeMode.FAX or DecodeMode.SSTV ? 1 : 0;
        });
        engine.FaxImageStarted += width =>
        {
            faxRow = 0;
            Report(() => StartImage(width, 0, L.T("Wetterfax")));
        };
        engine.FaxLineReady += data =>
        {
            int row = faxRow++;
            Report(() => AddImageLine(row, data));
        };
        engine.SstvImageStarted += (format, width, height) =>
            Report(() => StartImage(width, height, format));
        engine.SstvLineReady += (row, data) => Report(() => AddImageLine(row, data));

        int frames = 0;
        engine.SpectrumReady += (bins, rms) =>
        {
            if (++frames % 4 == 0) Report(() => spectrum.UpdateData(bins, rms));
        };
        return engine;
    }

    private void OnRadioStatus(RadioStatus state)
    {
        spectrum.SetRadio(state);
        if (!state.Valid) return;
        var current = (state.FrequencyHz, state.Mode);
        bool changed = lastTuning is { } previous && previous != current;
        lastTuning = current;
        if (changed) ResetRecognition();
    }

    private void ResetRecognition()
    {
        if (capture is not { } running || running.Stop.IsCancellationRequested) return;
        running.Reset();
        spectrum.Reset();
        if (text.TextLength > 0) text.AppendText(Environment.NewLine);
        textFormatter.Reset();
        mode.Text = L.T("Automatische Betriebsart") + "  ·  " + L.T("Suche läuft");
    }

    private void ReadResults()
    {
        if (capture is not { } running) return;
        bool stopping = running.Stop.IsCancellationRequested;
        for (int i = 0; i < 128 && running.Results.TryDequeue(out var result); i++)
        {
            if (!stopping) result();
        }
        if (pendingText.Length > 0)
        {
            if (text.TextLength > 80000) text.Text = text.Text[^60000..];
            text.AppendText(pendingText.ToString().Replace("\n", Environment.NewLine));
            pendingText.Clear();
        }

        if (running.Work.IsCompleted && (stopping || running.Results.IsEmpty))
        {
            timer.Stop();
            try
            {
                running.Work.GetAwaiter().GetResult();
                status.Text = L.T("Empfang gestoppt.");
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }
            running.Stop.Dispose();
            capture = null;
            UpdateButtons();
        }
    }

    private void StartImage(int width, int height, string caption)
    {
        fax = height == 0;
        imageRows = 0;
        var bitmap = new Bitmap(width, fax ? 400 : height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(fax ? Color.White : Color.Black);
        ReplaceImage(bitmap);
        results.TabPages[1].Text = caption;
        results.SelectedIndex = 1;
    }

    private void AddImageLine(int row, byte[] pixels)
    {
        if (image.Image is not Bitmap bitmap || row < 0 || row >= 8000 || pixels.Length != bitmap.Width * (fax ? 1 : 3))
            return;

        if (fax && row >= bitmap.Height)
        {
            var larger = new Bitmap(bitmap.Width, Math.Min(8000, Math.Max(row + 1, bitmap.Height * 2)), PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(larger))
            {
                graphics.Clear(Color.White);
                graphics.DrawImageUnscaled(bitmap, 0, 0);
            }
            ReplaceImage(larger);
            bitmap = larger;
        }
        if (row >= bitmap.Height) return;

        var bgr = new byte[bitmap.Width * 3];
        for (int x = 0; x < bitmap.Width; x++)
        {
            int offset = x * 3;
            bgr[offset] = pixels[fax ? x : offset + 2];
            bgr[offset + 1] = pixels[fax ? x : offset + 1];
            bgr[offset + 2] = pixels[fax ? x : offset];
        }
        var data = bitmap.LockBits(new Rectangle(0, row, bitmap.Width, 1), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try { Marshal.Copy(bgr, 0, data.Scan0, bgr.Length); }
        finally { bitmap.UnlockBits(data); }
        imageRows = Math.Max(imageRows, row + 1);
        saveImage.Enabled = true;
        image.Invalidate();
    }

    private void SaveImage()
    {
        if (image.Image is not Bitmap bitmap || imageRows == 0) return;
        using var snapshot = bitmap.Clone(new Rectangle(0, 0, bitmap.Width, fax ? imageRows : bitmap.Height), bitmap.PixelFormat);
        using var dialog = new SaveFileDialog { Filter = L.T("PNG-Bild|*.png"), FileName = $"{(fax ? "fax" : "sstv")}-{DateTime.Now:yyyyMMdd-HHmmss}.png" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { snapshot.Save(dialog.FileName, ImageFormat.Png); }
        catch (Exception ex) { status.Text = L.T("Bild konnte nicht gespeichert werden.") + " " + ex.Message; }
    }

    private void ReplaceImage(Bitmap? replacement)
    {
        var previous = image.Image;
        image.Image = replacement;
        saveImage.Enabled = false;
        previous?.Dispose();
    }

    private void UpdateButtons()
    {
        bool idle = capture is null;
        devices.Enabled = refresh.Enabled = idle;
        listen.Enabled = idle ? devices.SelectedItem is not null : !capture!.Stop.IsCancellationRequested;
        reset.Enabled = !idle && listen.Enabled;
        listen.Text = idle ? L.T("Empfang starten") : L.T("Empfang stoppen");
    }

    public void ApplyTheme()
    {
        var theme = Theme.Current;
        BackColor = theme.Bg;
        ForeColor = mode.ForeColor = theme.Text;
        status.ForeColor = theme.Muted;
        text.BackColor = image.BackColor = theme.Surface;
        text.ForeColor = theme.Text;
        devices.BackColor = theme.Surface2;
        devices.ForeColor = theme.Text;
        Theme.ApplyScrollbars(devices, theme.IsDark);
        Theme.ApplyScrollbars(text, theme.IsDark);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (rig is not null) rig.StatusChanged -= OnRadioStatus;
            timer.Dispose();
            if (capture is { } running)
            {
                capture = null;
                running.Stop.Cancel();
                try { running.Work.Wait(500); }
                catch (AggregateException) { }

                if (running.Work.IsCompleted) running.Stop.Dispose();
                else
                {
                    _ = running.Work.ContinueWith(task =>
                    {
                        _ = task.Exception;
                        running.Stop.Dispose();
                    }, TaskScheduler.Default);
                }
            }
            ReplaceImage(null);
        }
        base.Dispose(disposing);
    }

    private sealed class ReceptionSession
    {
        public readonly CancellationTokenSource Stop = new();
        public readonly ConcurrentQueue<Action> Results = new();
        public Task Work = Task.CompletedTask;
        private int generation;

        public int Generation => Volatile.Read(ref generation);
        public void Reset() => Interlocked.Increment(ref generation);
    }
}

