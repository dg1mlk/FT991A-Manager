#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalPage : Panel
{
    private readonly RigControl rig;
    private readonly DigitalModeBar modeBar;
    private readonly DigitalSpectrum spectrum = new();
    private readonly ModernCombo devices = new() { Width = 235, AccessibleName = L.T("Audioeingang") };
    private readonly ModernButton refresh = new(L.T("Aktualisieren"));
    private readonly ModernButton listen = new(L.T("Empfang starten"), ButtonKind.Primary);
    private readonly ModernButton reset = new(L.T("Erkennung neu starten"));
    private readonly ModernButton saveImage = new(L.T("Bild speichern …"));
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Label mode = new() { Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TextBox text = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    private readonly PictureBox image = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly ModernButton resultText = new(L.T("Text"), ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
    private readonly ModernButton resultImage = new(L.T("Bild"), ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
    private readonly ModernButton resultWspr = new("WSPR", ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
    private readonly ListBox wsprList = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22, BorderStyle = BorderStyle.None, IntegralHeight = false };
    private readonly Panel wsprHead = new() { Dock = DockStyle.Top, Height = 22 };
    private readonly Panel wsprView = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly List<WsprSpot> wsprSpots = [];
    private static readonly int[] WsprColumns = [6, 50, 140, 196, 316, 396, 456, 526];
    // FT8/FT4-Meldungen als Tabelle: UTC, dB, DT, Hz, Nachricht, Entfernung, Richtung
    private readonly ModernButton resultFtx = new(L.T("Meldungen"), ButtonKind.Tab) { Height = 28, Margin = Padding.Empty };
    private readonly ListBox ftxList = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 22, BorderStyle = BorderStyle.None, IntegralHeight = false };
    private readonly Panel ftxHead = new() { Dock = DockStyle.Top, Height = 22 };
    private readonly Panel ftxView = new() { Dock = DockStyle.Fill, Visible = false };
    private static readonly int[] FtxColumns = [6, 76, 116, 156, 206, 476, 556];
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 65 };
    private readonly Panel clockBar = new() { Dock = DockStyle.Top, Height = 36, Visible = false, Padding = new Padding(10, 4, 4, 4) };
    private readonly Label clockText = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ModernButton clockFix = new(L.T("Zeit korrigieren")) { Dock = DockStyle.Right, Width = 150 };
    private readonly System.Windows.Forms.Timer clockHide = new() { Interval = 8000 };
    private bool clockChecking;
    private readonly RxTextFormatter textFormatter = new();
    private readonly StringBuilder pendingText = new();

    private ReceptionSession? capture;
    private DecoderSelection selection = new("AUTO");
    private AutoDetectionResult? detection;
    private (long FrequencyHz, char Mode)? lastTuning;
    private bool fax;
    private int imageRows;

    public DigitalPage(RigControl rig)
    {
        this.rig = rig;
        rig.StatusChanged += OnRadioStatus;
        modeBar = new DigitalModeBar(rig);
        modeBar.ModeChanged += selected => SelectDecoder(new DecoderSelection(selected));
        modeBar.PresetTuned += preset =>
        {
            if (!modeBar.SwitchDecoder) return;
            if (modeBar.Mode != preset.Mode) modeBar.Mode = preset.Mode;
            SelectDecoder(DecoderSelection.FromPreset(preset));
        };
        Dock = DockStyle.Fill;
        Visible = false;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
        devices.Margin = new Padding(3, 5, 6, 3);
        actions.Controls.AddRange([devices, refresh, listen, reset, saveImage]);
        var resultTabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 28, WrapContents = false };
        resultTabs.Controls.AddRange([resultText, resultImage, resultWspr, resultFtx]);
        resultFtx.Width = TextRenderer.MeasureText(resultFtx.Text, resultFtx.Font).Width + 24;
        resultFtx.Click += (_, _) => ShowView(3);
        ftxView.Controls.AddRange([ftxList, ftxHead]);
        ftxHead.Paint += (_, e) => DrawFtxHead(e.Graphics);
        ftxList.DrawItem += DrawFtxSpot;
        ftxList.HandleCreated += (_, _) => Theme.ApplyScrollbars(ftxList, Theme.Current.IsDark);
        resultWspr.Click += (_, _) => ShowView(2);
        wsprView.Controls.AddRange([wsprList, wsprHead]);
        wsprHead.Paint += (_, e) => DrawWsprHead(e.Graphics);
        wsprList.DrawItem += DrawWsprSpot;
        wsprList.HandleCreated += (_, _) => Theme.ApplyScrollbars(wsprList, Theme.Current.IsDark);
        resultText.Click += (_, _) => ShowResult(false);
        resultImage.Click += (_, _) => ShowResult(true);
        var resultPanel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        resultPanel.Controls.AddRange([ftxView, wsprView, image, text, resultTabs, status, mode, clockBar]);
        clockBar.Controls.AddRange([clockText, clockFix]);
        new ToolTip().SetToolTip(clockFix, L.T("Stellt die Programmzeit nach einem Zeitserver (PTB bzw. pool.ntp.org). Die Windows-Uhr bleibt unverändert."));
        clockFix.Click += async (_, _) => await FixClock();
        clockHide.Tick += (_, _) => { clockHide.Stop(); clockBar.Visible = false; };
        UpdateResultTabs();

        var reception = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        reception.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        reception.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        spectrum.Dock = DockStyle.Fill;
        spectrum.Margin = new Padding(10, 0, 0, 0);
        reception.Controls.Add(resultPanel, 0, 0);
        reception.Controls.Add(spectrum, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 112 px for the controls, 24 for the header, 104 for four full rows, and 10 for padding.
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 250));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        modeBar.Dock = DockStyle.Fill;
        modeBar.Margin = Padding.Empty;
        layout.Controls.Add(modeBar, 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(reception, 0, 2);
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        viewport.Controls.Add(layout);
        // Mindesthöhe: 455 mit Frequenzliste; ohne Liste entsprechend weniger, der Ergebnisbereich bekommt den Platz
        int MinimumHeight() => 455 - (modeBar.ListShown ? 0 : DigitalModeBar.HeightWithList - DigitalModeBar.HeightWithoutList);
        void FitLayout()
        {
            layout.RowStyles[0].Height = modeBar.ListShown ? DigitalModeBar.HeightWithList : DigitalModeBar.HeightWithoutList;
            layout.Height = Math.Max(MinimumHeight(), viewport.ClientSize.Height);
        }
        viewport.SizeChanged += (_, _) => FitLayout();
        modeBar.ListToggled += FitLayout;
        FitLayout();
        Controls.Add(viewport);
        UpdateModeLabel();
        spectrum.EnableTuning(selection.CanSelectAudio);
        UpdateResultTabs();
        spectrum.FrequencySelected += SelectAudioFrequency;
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
            : devices.SelectedItem is null ? RigProfiles.Brand(L.T("Audioeingang auswählen. Der FT-991A heißt in Windows meist „USB Audio CODEC“."))
            : L.T("Audioeingang ausgewählt. Empfang starten, um das Signal zu analysieren.");
        UpdateButtons();
    }

    private void StartReception()
    {
        if (devices.SelectedItem is not AudioInputDevice device) return;
        CheckClock();
        modeBar.ListShown = false; // beim Empfang braucht das Ergebnis den Platz; „Frequenzliste zeigen“ holt die Liste zurück
        var running = new ReceptionSession(selection);
        capture = running;
        textFormatter.Reset();
        pendingText.Clear();
        ClearWspr();
        ClearFtx();
        text.Clear();
        spectrum.Reset();
        ShowSelectedAudio();
        detection = null;
        ReplaceImage(null);
        imageRows = 0;
        resultImage.Text = L.T("Bild");
        ShowResult(false);
        UpdateModeLabel();
        status.Text = L.T("Audioeingang wird geöffnet …");

        running.Work = Task.Factory.StartNew(() => Receive(device, running), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        timer.Start();
        UpdateButtons();
    }

    private void Receive(AudioInputDevice device, ReceptionSession running)
    {
        var token = running.Stop.Token;
        DecoderEngine engine = null!;
        DecoderSelection current = null!;
        int rate = 0;
        SharedAudioInput.Read(device, token, sampleRate =>
        {
            rate = sampleRate;
            current = running.Selection;
            engine = CreateDecoder(rate, running, current);
            running.Results.Enqueue(() => status.Text = L.F("Audioempfang aktiv  ·  {0}  ·  {1:0.#} kHz", device.Name, sampleRate / 1000d));
        }, samples =>
        {
            var next = running.Selection;
            if (!ReferenceEquals(next, current))
            {
                current = next;
                engine = CreateDecoder(rate, running, current);
            }
            engine.Process(samples);
        });
    }

    private DecoderEngine CreateDecoder(int rate, ReceptionSession running, DecoderSelection configuration)
    {
        var engine = new DecoderEngine(configuration.Settings(rate));
        engine.SetAutoCwFrequency(configuration.SelectedAudioHz);
        int faxRow = 0;
        void Report(Action action)
        {
            if (!ReferenceEquals(running.Selection, configuration)) return;
            running.Results.Enqueue(() =>
            {
                if (ReferenceEquals(running.Selection, configuration)) action();
            });
        }
        void Status(string value) => Report(() => status.Text = value);

        engine.AutoStatusChanged += Status;
        engine.WsprStatusChanged += Status;
        engine.FtxStatusChanged += Status;
        engine.FtxClockSuspect += _ => Report(() => CheckClock(true));
        engine.WsprSpotDecoded += spot => Report(() => AddWsprSpot(spot));
        engine.FtxSpotDecoded += spot => Report(() => AddFtxSpot(spot));
        engine.FaxStatusChanged += Status;
        engine.SstvStatusChanged += Status;
        engine.TextDecoded += value => Report(() => textFormatter.Append(value, pendingText));
        engine.AutoModeDetected += result => Report(() =>
        {
            detection = result;
            spectrum.MarkTones(result.PrimaryFrequency, result.SecondaryFrequency);
            mode.Text = $"{result.Mode}  ·  {result.Confidence} %  ·  {result.Summary}";
            ShowResult(result.Mode is DecodeMode.FAX or DecodeMode.SSTV);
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

    private void ResetRecognition(bool clearSpectrum = true)
    {
        detection = null;
        UpdateModeLabel();
        if (capture is not { } running || running.Stop.IsCancellationRequested) return;
        running.Reset(selection);
        if (clearSpectrum) spectrum.Reset();
        ShowSelectedAudio();
        if (text.TextLength > 0) text.AppendText(Environment.NewLine);
        textFormatter.Reset();
    }

    private void SelectDecoder(DecoderSelection next, bool clearSpectrum = true)
    {
        if (selection == next) return;
        selection = next;
        spectrum.EnableTuning(selection.CanSelectAudio);
        UpdateResultTabs();
        ResetRecognition(clearSpectrum);
        if (capture is null || capture.Stop.IsCancellationRequested) ShowSelectedAudio();
        UpdateButtons();
        CheckClock();
    }

    // ---------------------------------------------------------------- Uhrzeit (WSPR, FT8, FT4)

    /// <summary>
    /// Bei zeitkritischen Betriebsarten die PC-Uhr per Zeitserver prüfen (höchstens alle 10 Minuten, force: sofort).
    /// Die Leiste erscheint nur, wenn die Abweichung über 0,5 s liegt; ohne Internet bleibt sie aus.
    /// </summary>
    private async void CheckClock(bool force = false)
    {
        if (selection.Mode is not ("WSPR" or "FT8" or "FT4"))
        {
            if (!clockHide.Enabled) clockBar.Visible = false;
            return;
        }
        if (clockChecking) return;
        clockChecking = true;
        try
        {
            if (force || TimeSync.LastOffset is null || DateTime.UtcNow - TimeSync.LastCheckUtc > TimeSpan.FromMinutes(10))
                await TimeSync.MeasureAsync();
        }
        finally { clockChecking = false; }
        if (IsDisposed) return;
        if (TimeSync.RemainingError is not { } error || Math.Abs(error) < TimeSync.Tolerance)
        {
            if (!clockHide.Enabled) clockBar.Visible = false;
            return;
        }
        clockHide.Stop();
        clockText.Text = error > 0 ? L.F("Die PC-Uhr geht {0:0.0} s nach.", error) : L.F("Die PC-Uhr geht {0:0.0} s vor.", -error);
        clockFix.Visible = true;
        clockBar.Visible = true;
    }

    private async Task FixClock()
    {
        clockFix.Enabled = false;
        try
        {
            var offset = await TimeSync.MeasureAsync();
            if (IsDisposed) return;
            if (offset is null)
            {
                clockText.Text = L.T("Zeitserver nicht erreichbar – bitte Internetverbindung prüfen.");
                return;
            }
            TimeSync.SetCorrection(offset.Value);
            clockText.Text = L.F("Programmzeit nach Zeitserver korrigiert ({0:+0.0;-0.0} s). Die Windows-Uhr bleibt unverändert.", offset.Value);
            clockFix.Visible = false;
            clockHide.Start();
        }
        finally { clockFix.Enabled = true; }
    }

    private void SelectAudioFrequency(double frequency)
    {
        if (!selection.CanSelectAudio) return;
        var next = selection;
        if (next.Mode == "AUTO" && detection is { Mode: DecodeMode.RTTY } rtty)
            next = next with { RttyShiftHz = (int)Math.Round(Math.Abs(rtty.PrimaryFrequency - rtty.SecondaryFrequency)) };
        SelectDecoder(next.SelectAudio(frequency), clearSpectrum: false);
    }

    private void ShowSelectedAudio()
    {
        var (first, second) = selection.AudioMarkers();
        spectrum.MarkTones(first, second);
    }

    private void UpdateModeLabel()
    {
        if (selection.Mode == "AUTO")
        {
            mode.Text = L.T("Automatische Betriebsart") + "  ·  " + (capture is null
                ? "CW, RTTY, " + L.T("Wetterfax") + ", SSTV, WSPR"
                : L.T("Suche läuft"));
            return;
        }
        mode.Text = L.T(DigitalPresets.Modes.First(item => item[0] == selection.Mode)[1]);
        if (!DigitalPresets.IsDecodable(selection.Mode)) mode.Text += "  ·  " + L.T("nur Abstimmen");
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
            UpdateModeLabel();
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
        resultImage.Text = caption;
        ShowResult(true);
    }

    /// <summary>Nur die Ergebnis-Reiter zeigen, die zur Betriebsart passen: Text (CW, RTTY, PSK31, FT8, FT4), Bild (Fax, SSTV), WSPR-Liste (WSPR); Automatik zeigt alle.</summary>
    private void UpdateResultTabs()
    {
        string m = selection.Mode;
        bool auto = m == "AUTO";
        bool txt = auto || m is "CW" or "RTTY" or "PSK31";
        bool ftx = auto || m is "FT8" or "FT4";
        bool img = auto || m is "FAX" or "SSTV";
        bool wspr = auto || m == "WSPR";
        resultText.Visible = txt; resultImage.Visible = img; resultWspr.Visible = wspr; resultFtx.Visible = ftx;
        if (ftx && !auto) ShowView(3);
        else if (wspr && !auto) ShowView(2);
        else if (img && !auto) ShowView(1);
        else if (!auto) ShowView(0);
        else if (!resultText.Checked && !resultImage.Checked && !resultWspr.Checked && !resultFtx.Checked) ShowView(0);
    }

    private void ShowResult(bool showImage)
    {
        // WSPR-Liste bleibt sichtbar, solange WSPR läuft und kein Bild ansteht
        if (!showImage && resultWspr.Checked && wsprSpots.Count > 0) return;
        if (!showImage && !resultText.Visible) return; // Betriebsart ohne Textausgabe (z. B. WSPR)
        if (showImage && !resultImage.Visible) return;
        ShowView(showImage ? 1 : 0);
    }

    /// <summary>0 = Text, 1 = Bild, 2 = WSPR-Liste, 3 = FT8/FT4-Meldungen.</summary>
    private void ShowView(int view)
    {
        text.Visible = resultText.Checked = view == 0;
        image.Visible = resultImage.Checked = view == 1;
        wsprView.Visible = resultWspr.Checked = view == 2;
        ftxView.Visible = resultFtx.Checked = view == 3;
        resultFtx.Invalidate();
        resultImage.Invalidate();
        resultText.Invalidate();
        resultWspr.Invalidate();
    }

    // ---------------------------------------------------------------- WSPR-Liste

    /// <summary>Für Bildschirmfotos: einige WSPR-Meldungen in der Liste.</summary>
    public void Demo()
    {
        modeBar.ListShown = false; // wie während des Empfangs
        clockText.Text = L.F("Die PC-Uhr geht {0:0.0} s nach.", 2.3);
        clockBar.Visible = true;
        var t = new DateTimeOffset(2026, 12, 13, 14, 2, 0, TimeSpan.Zero);
        foreach (var m in new[] { "K1ABC FN42 37", "VK2XYZ QF56 33", "G4ABC IO91 23", "OH8XYZ KP34 30", "W6ABC CM87 37", "EA8XYZ IL18 27" })
        {
            var p = m.Split(' ');
            AddWsprSpot(new WsprSpot(t, 1420 + p[0].Length * 23, 0.3, p[0], p[1], int.Parse(p[2], CultureInfo.InvariantCulture), 40 + p[0].Length * 5));
        }
    }

    private void AddWsprSpot(WsprSpot spot)
    {
        wsprSpots.Insert(0, spot);
        if (wsprSpots.Count > 500) wsprSpots.RemoveAt(wsprSpots.Count - 1);
        wsprList.BeginUpdate();
        wsprList.Items.Insert(0, spot);
        while (wsprList.Items.Count > 500) wsprList.Items.RemoveAt(wsprList.Items.Count - 1);
        wsprList.EndUpdate();
        resultWspr.Text = L.F("WSPR ({0})", wsprSpots.Count);
        resultWspr.Width = TextRenderer.MeasureText(resultWspr.Text, resultWspr.Font).Width + 24;
        if (!image.Visible) ShowView(2);
    }

    private void AddFtxSpot(FtxSpot spot)
    {
        ftxList.BeginUpdate();
        ftxList.Items.Insert(0, spot);
        while (ftxList.Items.Count > 1000) ftxList.Items.RemoveAt(ftxList.Items.Count - 1);
        ftxList.EndUpdate();
        resultFtx.Text = L.F("Meldungen ({0})", ftxList.Items.Count);
        resultFtx.Width = TextRenderer.MeasureText(resultFtx.Text, resultFtx.Font).Width + 24;
    }

    private void ClearFtx()
    {
        ftxList.Items.Clear();
        resultFtx.Text = L.T("Meldungen");
        resultFtx.Width = TextRenderer.MeasureText(resultFtx.Text, resultFtx.Font).Width + 24;
    }

    /// <summary>Locator (4-stellig) am Ende einer FT8/FT4-Nachricht, z. B. „CQ DX SP2WMU JO92“; "" wenn keiner (RR73 zählt nicht).</summary>
    internal static string FtxLocator(string message)
    {
        var parts = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return "";
        var last = parts[^1];
        return last.Length == 4 && last != "RR73" && last[0] is >= 'A' and <= 'R' && last[1] is >= 'A' and <= 'R' && char.IsDigit(last[2]) && char.IsDigit(last[3]) ? last : "";
    }

    private static readonly string[] FtxHeads = ["UTC", "dB", "DT", "Hz", "Nachricht", "Entfernung", "Richtung"];

    private void DrawFtxHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(t.Surface2);
        using var font = new Font("Segoe UI", 8.5f);
        for (int i = 0; i < FtxHeads.Length; i++)
            TextRenderer.DrawText(g, L.T(FtxHeads[i]), font, new Point(FtxColumns[i], 4), t.Muted, TextFormatFlags.NoPadding);
    }

    private void DrawFtxSpot(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= ftxList.Items.Count || ftxList.Items[e.Index] is not FtxSpot s) return;
        var t = Theme.Current;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(selected ? t.Selection : ftxList.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
        string distance = "", bearing = "", loc = FtxLocator(s.Message);
        if (loc.Length > 0 && ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator ?? "", out var la, out var lo) && ShortwaveInfo.LocatorToLatLon(loc, out var bl, out var bo))
        {
            ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out var km, out var deg);
            distance = km.ToString("#,0", CultureInfo.CurrentCulture) + " km"; bearing = deg.ToString("0", CultureInfo.InvariantCulture) + "°";
        }
        bool cq = s.Message.StartsWith("CQ", StringComparison.Ordinal);
        string[] cells =
        [
            s.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture),
            s.Dt.ToString("0.0", CultureInfo.CurrentCulture), s.AudioHz.ToString("0", CultureInfo.InvariantCulture), s.Message,
            distance.Length > 0 ? distance : "–", bearing.Length > 0 ? bearing : "–"
        ];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < FtxColumns.Length ? FtxColumns[i + 1] - 4 : e.Bounds.Right;
            var r = new Rectangle(e.Bounds.X + FtxColumns[i], e.Bounds.Y, Math.Max(10, right - FtxColumns[i]), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 4 ? bold : ftxList.Font, r, i == 4 ? (cq ? t.Success : t.Accent) : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    private void ClearWspr()
    {
        wsprSpots.Clear();
        wsprList.Items.Clear();
        resultWspr.Text = "WSPR";
        resultWspr.Width = TextRenderer.MeasureText(resultWspr.Text, resultWspr.Font).Width + 24;
    }

    /// <summary>Entfernung und Richtung vom eigenen Locator (leer, wenn keiner eingetragen ist).</summary>
    internal static string WsprDistance(WsprSpot spot, string myLocator, out string bearing)
    {
        bearing = "";
        if (string.IsNullOrWhiteSpace(myLocator) ||
            !ShortwaveInfo.LocatorToLatLon(myLocator, out var lat1, out var lon1) ||
            !ShortwaveInfo.LocatorToLatLon(spot.Locator, out var lat2, out var lon2)) return "";
        ShortwaveInfo.DistanceBearing(lat1, lon1, lat2, lon2, out var km, out var deg);
        bearing = deg.ToString("0", CultureInfo.InvariantCulture) + "°";
        return km.ToString("#,0", CultureInfo.CurrentCulture) + " km";
    }

    private static readonly string[] WsprHeads = ["UTC", "Rufzeichen", "Locator", "Leistung", "Entfernung", "Richtung", "Ton", "Sync"];

    private void DrawWsprHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(t.Surface2);
        using var font = new Font("Segoe UI", 8.5f);
        for (int i = 0; i < WsprHeads.Length; i++)
            TextRenderer.DrawText(g, L.T(WsprHeads[i]), font, new Point(WsprColumns[i], 4), t.Muted, TextFormatFlags.NoPadding);
    }

    private void DrawWsprSpot(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= wsprList.Items.Count || wsprList.Items[e.Index] is not WsprSpot s) return;
        var t = Theme.Current;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(selected ? t.Selection : wsprList.BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
        string distance = WsprDistance(s, ShortwaveInfo.MyLocator, out var bearing);
        string watts = s.Watts >= 1 ? s.Watts.ToString("0.#", CultureInfo.CurrentCulture) + " W" : (s.Watts >= 0.1 ? Math.Round(s.Watts * 100) * 10 : Math.Round(s.Watts * 1000)).ToString("0", CultureInfo.CurrentCulture) + " mW";
        string[] cells =
        [
            s.Time.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture), s.Call, s.Locator,
            s.Dbm + " dBm  " + watts, distance.Length > 0 ? distance : "–", bearing.Length > 0 ? bearing : "–",
            s.AudioHz.ToString("0", CultureInfo.InvariantCulture) + " Hz", s.SyncPercent + " %"
        ];
        using var bold = new Font("Segoe UI Semibold", 9f);
        for (int i = 0; i < cells.Length; i++)
        {
            int right = i + 1 < WsprColumns.Length ? WsprColumns[i + 1] - 4 : e.Bounds.Right;
            var r = new Rectangle(e.Bounds.X + WsprColumns[i], e.Bounds.Y, Math.Max(10, right - WsprColumns[i]), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, cells[i], i == 1 ? bold : wsprList.Font, r, i == 1 ? t.Accent : t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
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
        reset.Enabled = !idle && listen.Enabled && DigitalPresets.IsDecodable(selection.Mode);
        listen.Text = idle ? L.T("Empfang starten") : L.T("Empfang stoppen");
    }

    public void ApplyTheme()
    {
        var theme = Theme.Current;
        BackColor = theme.Bg;
        ForeColor = mode.ForeColor = theme.Text;
        status.ForeColor = theme.Muted;
        clockBar.BackColor = theme.Warn;
        clockText.ForeColor = Color.White;
        text.BackColor = image.BackColor = theme.Surface;
        wsprList.BackColor = wsprView.BackColor = theme.Surface;
        ftxList.BackColor = ftxView.BackColor = theme.Surface; ftxList.ForeColor = theme.Text; Theme.ApplyScrollbars(ftxList, theme.IsDark); ftxHead.Invalidate(); ftxList.Invalidate(); resultFtx.Invalidate();
        wsprList.ForeColor = theme.Text;
        Theme.ApplyScrollbars(wsprList, theme.IsDark);
        wsprHead.Invalidate(); wsprList.Invalidate(); resultWspr.Invalidate();
        text.ForeColor = theme.Text;
        devices.BackColor = theme.Surface2;
        devices.ForeColor = theme.Text;
        Theme.ApplyScrollbars(devices, theme.IsDark);
        Theme.ApplyScrollbars(text, theme.IsDark);
        modeBar.ApplyTheme();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            rig.StatusChanged -= OnRadioStatus;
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

    private sealed class ReceptionSession(DecoderSelection initialSelection)
    {
        public readonly CancellationTokenSource Stop = new();
        public readonly ConcurrentQueue<Action> Results = new();
        public Task Work = Task.CompletedTask;
        private DecoderSelection selection = initialSelection;

        public DecoderSelection Selection => Volatile.Read(ref selection);
        public void Reset(DecoderSelection value) => Volatile.Write(ref selection, value with { });
    }
}

