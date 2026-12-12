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
    private readonly ModernCombo devices = new() { Width = 235, AccessibleName = "Audioeingang" };
    private readonly ModernButton refresh = new("Audioeingänge aktualisieren");
    private readonly ModernButton listen = new("Empfang starten", ButtonKind.Primary);
    private readonly ModernButton saveImage = new("Bild speichern …");
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 27, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label mode = new() { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TextBox text = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly PictureBox image = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly TabControl results = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 65 };
    private readonly RxTextFormatter textFormatter = new();
    private readonly StringBuilder pendingText = new();

    private ReceptionSession? capture;
    private bool listed;
    private bool fax;
    private int imageRows;

    public DigitalPage(RigControl? rig = null)
    {
        this.rig = rig;
        if (rig is not null) rig.StatusChanged += spectrum.SetRadio;
        Dock = DockStyle.Fill;
        Visible = false;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 45, WrapContents = false };
        devices.Margin = new Padding(3, 5, 6, 3);
        actions.Controls.AddRange([devices, refresh, listen, saveImage]);
        var textPage = new TabPage("Text");
        textPage.Controls.Add(text);
        var imagePage = new TabPage("Bild");
        imagePage.Controls.Add(image);
        results.TabPages.AddRange([textPage, imagePage]);
        Controls.AddRange([results, spectrum, status, mode, actions]);
        mode.Text = "Automatische Betriebsart  ·  CW, RTTY, Wetterfax, SSTV, WSPR";

        SizeChanged += (_, _) => spectrum.Height = Math.Clamp((ClientSize.Height - 100) / 2, 64, 162);
        refresh.Click += (_, _) => RefreshDevices();
        devices.SelectedIndexChanged += (_, _) => UpdateButtons();
        listen.Click += (_, _) =>
        {
            if (capture is null) StartReception();
            else
            {
                capture.Stop.Cancel();
                status.Text = "Empfang wird gestoppt …";
                UpdateButtons();
            }
        };
        saveImage.Click += (_, _) => SaveImage();
        timer.Tick += (_, _) => ReadResults();
        VisibleChanged += (_, _) =>
        {
            if (Visible && !listed) RefreshDevices();
        };
        UpdateButtons();
    }

    private void RefreshDevices()
    {
        var previous = devices.SelectedItem as AudioInputDevice;
        var entries = DigitalAudioInput.ListDevices();
        listed = true;
        devices.Items.Clear();
        devices.Items.AddRange(entries);
        devices.SelectedItem = entries.FirstOrDefault(d => previous?.Name == d.Name) ??
            entries.FirstOrDefault(d => d.Name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase)) ??
            entries.FirstOrDefault();
        status.Text = entries.Length == 0 ? "Windows meldet keine Audioeingänge." : "Audioeingang auswählen und Empfang starten.";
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
        results.TabPages[1].Text = "Bild";
        results.SelectedIndex = 0;
        mode.Text = "Automatische Betriebsart  ·  Suche läuft";
        status.Text = "Audioeingang wird geöffnet …";

        running.Work = Task.Factory.StartNew(() => Receive(device, running), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        timer.Start();
        UpdateButtons();
    }

    private void Receive(AudioInputDevice device, ReceptionSession running)
    {
        var settings = new DecoderSettings(DecodeMode.Auto, DigitalAudioInput.SampleRate, 600, 20, .08,
            2125, 170, 45.45, false, 1900, 120, 576);
        var engine = new DecoderEngine(settings);
        var events = running.Results;
        int faxRow = 0;
        void Status(string value) => events.Enqueue(() => status.Text = value);

        engine.AutoStatusChanged += Status;
        engine.WsprStatusChanged += Status;
        engine.FaxStatusChanged += Status;
        engine.SstvStatusChanged += Status;
        engine.TextDecoded += value => events.Enqueue(() => textFormatter.Append(value, pendingText));
        engine.AutoModeDetected += result => events.Enqueue(() =>
        {
            spectrum.MarkTones(result.PrimaryFrequency, result.SecondaryFrequency);
            mode.Text = $"{result.Mode}  ·  {result.Confidence} %  ·  {result.Summary}";
            results.SelectedIndex = result.Mode is DecodeMode.FAX or DecodeMode.SSTV ? 1 : 0;
        });
        engine.FaxImageStarted += width =>
        {
            faxRow = 0;
            events.Enqueue(() => StartImage(width, 0, "Wetterfax"));
        };
        engine.FaxLineReady += data =>
        {
            int row = faxRow++;
            events.Enqueue(() => AddImageLine(row, data));
        };
        engine.SstvImageStarted += (format, width, height) =>
            events.Enqueue(() => StartImage(width, height, format));
        engine.SstvLineReady += (row, data) => events.Enqueue(() => AddImageLine(row, data));

        int frames = 0;
        engine.SpectrumReady += (bins, rms) =>
        {
            if (Interlocked.Increment(ref frames) % 4 == 0)
                events.Enqueue(() => spectrum.UpdateData(bins, rms));
        };

        using var audio = new DigitalAudioInput();
        audio.Start(device.Id);
        Status($"Audioempfang aktiv  ·  {device.Name}");
        audio.Read(running.Stop.Token, engine.Process);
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
                status.Text = "Empfang gestoppt.";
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
        using var dialog = new SaveFileDialog { Filter = "PNG-Bild|*.png", FileName = $"{(fax ? "fax" : "sstv")}-{DateTime.Now:yyyyMMdd-HHmmss}.png" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { snapshot.Save(dialog.FileName, ImageFormat.Png); }
        catch (Exception ex) { status.Text = "Bild konnte nicht gespeichert werden. " + ex.Message; }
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
        listen.Text = idle ? "Empfang starten" : "Empfang stoppen";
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
        Theme.ApplyScrollbars(text, theme.IsDark);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (rig is not null) rig.StatusChanged -= spectrum.SetRadio;
            timer.Dispose();
            if (capture is { } running)
            {
                running.Stop.Cancel();
                _ = running.Work.ContinueWith(task =>
                {
                    _ = task.Exception;
                    running.Stop.Dispose();
                }, TaskScheduler.Default);
                capture = null;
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
    }
}

