using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    public sealed class MainForm : Form
    {
        // ================================================================ Steuerelemente
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = 84, Padding = new Padding(20, 10, 20, 0) };
        private readonly Label lblTitle = new Label { Text = RigProfiles.Brand("FT-991A"), AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), Location = new Point(18, 22) };
        private readonly Label lblSubtitle = new Label { Text = "Manager", UseMnemonic = false, AutoSize = true, Padding = Padding.Empty, Margin = Padding.Empty };
        /// <summary>Herkunft unter „Manager“, Klick öffnet die Programmseite auf dg1mlk.de.</summary>
        private readonly Label lblBy = new Label { Text = "by dg1mlk.de", UseMnemonic = false, AutoSize = true, Cursor = Cursors.Hand, Padding = Padding.Empty, Margin = Padding.Empty };
        private readonly ModernButton btnTheme = new ModernButton("☾  Dunkel", ButtonKind.Ghost);
        /// <summary>Gerät ein-/ausschalten (PS-Befehl über den Live-Betrieb), nur sichtbar solange der Live-Betrieb den Port hält.</summary>
        private readonly ModernButton btnPower = new ModernButton("⏻", ButtonKind.Ghost) { Visible = false };
        private readonly ToolTip powerTip = new ToolTip();
        private string liveConnText;
        private readonly RadioDisplay display = new RadioDisplay { Anchor = AnchorStyles.Top | AnchorStyles.Right };
        private readonly SMeterControl meter = new SMeterControl();
        private readonly MeterBarsControl meterBars = new MeterBarsControl();
        private readonly LiveWaterfall waterfall = new LiveWaterfall();
        private readonly AudioScope scope = new AudioScope();
        private string themeName = "radio"; // einziges Design: FT-991A
        private int displayColor = 0;

        // Reiterzeile: links die Reiter, rechts Verbindung/Sprache/Info (die Dateiknöpfe stehen in den Reitern Speicherkanäle und Menü)
        private readonly ReceiverBar receiverBar = new ReceiverBar();
        private readonly Panel actionsRow = new Panel { Dock = DockStyle.Top, Height = 48 };
        // Datei- und Geräteknöpfe: nur in den Reitern Speicherkanäle und Menü-Einstellungen (wandert beim Reiterwechsel mit)
        private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(0, 2, 0, 10), WrapContents = false };
        private readonly FlowLayoutPanel actionsRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(0, 6, 12, 4), WrapContents = false };
        private readonly ModernButton btnConn = new ModernButton(L.T("⚙  Verbindung"), ButtonKind.Ghost);
        private readonly ModernButton btnHelp = new ModernButton(L.T("❔  Hilfe"), ButtonKind.Ghost);
        private int currentPage;
        private TuningPanel tuning;
        private FilterPanel filter;
        private readonly ModernButton btnInfo = new ModernButton(L.T("ⓘ  Info"), ButtonKind.Ghost);
        private readonly ModernButton btnLang = new ModernButton("🌐  " + L.Code.ToUpperInvariant(), ButtonKind.Ghost);
        private readonly ModernButton btnUpdate = new ModernButton(L.T("⬆  Update"), ButtonKind.Primary) { Visible = false };
        private ReleaseInfo pendingUpdate;
        private readonly ModernButton btnOpen = new ModernButton(L.T("Öffnen …"));
        private readonly ModernButton btnSave = new ModernButton(L.T("Speichern"));
        private readonly ModernButton btnSaveAs = new ModernButton(L.T("Speichern unter …"));
        private readonly ModernButton btnRead = new ModernButton(L.T("⬇  Aus Gerät lesen"), ButtonKind.Primary);
        private readonly ModernButton btnWrite = new ModernButton(L.T("⬆  Ins Gerät schreiben"), ButtonKind.Warn);
        private readonly ModernButton btnCsv = new ModernButton(L.T("CSV-Export …"));
        private readonly ModernButton btnCancel = new ModernButton(L.T("✕  Abbrechen")) { Visible = false };

        private readonly FlowLayoutPanel connBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(20, 6, 20, 6), WrapContents = false };
        private readonly ModernCombo cbRig = new ModernCombo { Width = 96 };
        private readonly TextBox txtCiv = new TextBox { Width = 38, Margin = new Padding(0, 9, 12, 0), BorderStyle = BorderStyle.FixedSingle, MaxLength = 3 };
        private readonly Label lblCiv = new Label { Text = "CI-V", AutoSize = true, Margin = new Padding(0, 11, 6, 0) };
        private readonly ModernCombo cbPort = new ModernCombo { Width = 250 };
        private readonly ModernCombo cbBaud = new ModernCombo { Width = 80 };
        private readonly ModernCombo cbStop = new ModernCombo { Width = 50 };
        private readonly ModernButton btnRefresh = new ModernButton("↻", ButtonKind.Ghost) { Width = 34 };
        private readonly CheckBox chkSim = new CheckBox { Text = "Simulation", AutoSize = true, Margin = new Padding(4, 9, 14, 0), FlatStyle = FlatStyle.Flat };
        private readonly ModernButton btnTest = new ModernButton(L.T("Verbindung prüfen"));
        private readonly Label lblConn = new Label { AutoSize = true, Margin = new Padding(10, 9, 0, 0), Text = L.T("○  nicht geprüft") };

        private readonly FlowLayoutPanel tabBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(16, 4, 20, 0), WrapContents = false };
        private readonly ModernButton tabLive = new ModernButton(L.T("Live-Betrieb"), ButtonKind.Tab) { Checked = true };
        private readonly ModernButton tabDx = new ModernButton("DX-Cluster", ButtonKind.Tab);
        private readonly ModernButton tabDigital = new ModernButton("Digital", ButtonKind.Tab);
        private readonly ModernButton tabKw = new ModernButton(L.T("KW-Hörplan"), ButtonKind.Tab);
        private readonly ModernButton tabBeacon = new ModernButton(L.T("Baken"), ButtonKind.Tab);
        private readonly ModernButton tabMem = new ModernButton(L.T("Speicherkanäle"), ButtonKind.Tab);
        private readonly ModernButton tabMenu = new ModernButton(L.T("Menü-Einstellungen"), ButtonKind.Tab);
        private readonly Panel tabLine = new Panel { Dock = DockStyle.Top, Height = 1 };

        private readonly Panel content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 10, 20, 10) };
        private readonly LivePage livePage = new LivePage();
        private LiveController live;
        /// <summary>Gemeinsame Gerätesteuerung für DX-Cluster und Digital (Befehle laufen über den LiveController).</summary>
        private readonly RigControl rig;
        private readonly DxClusterPage dxPage;
        /// <summary>Digital-Reiter (Decoder aus dem Shortwave Decoder, Codex).</summary>
        private readonly Digital.DigitalPage digitalPage;
        private readonly KwSchedulePage kwPage;
        private readonly BeaconPage beaconPage;
        private readonly Panel memPage = new Panel { Dock = DockStyle.Fill, Visible = false };
        private readonly Panel menuPage = new Panel { Dock = DockStyle.Fill, Visible = false };
        private readonly DataGridView gridMem = NewGrid();
        private readonly DataGridView gridMenu = NewGrid();
        private readonly TextBox txtMemSearch = NewSearchBox();
        private readonly CheckBox chkOnlyUsed = new CheckBox { Text = L.T("Nur belegte Kanäle"), AutoSize = true, Margin = new Padding(16, 6, 3, 3), FlatStyle = FlatStyle.Flat };
        private readonly TextBox txtMenuSearch = NewSearchBox();
        private readonly CheckBox chkOnlyChanged = new CheckBox { Text = L.T("Nur geänderte"), AutoSize = true, Margin = new Padding(16, 6, 3, 3), FlatStyle = FlatStyle.Flat };

        private readonly Panel logPanel = new Panel { Dock = DockStyle.Bottom, Height = 130, Padding = new Padding(20, 0, 20, 8) };
        private readonly Label logHeader = new Label { Text = L.T("PROTOKOLL"), Dock = DockStyle.Top, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 8.5f) };
        private readonly TextBox txtLog = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, WordWrap = false,
            BorderStyle = BorderStyle.None, Font = new Font("Cascadia Mono", 9f)
        };
        private readonly Splitter logSplitter = new Splitter { Dock = DockStyle.Bottom, Height = 5 };

        private readonly Panel statusBar = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(20, 0, 20, 0) };
        private readonly Label lblStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Label lblChanges = new Label { Dock = DockStyle.Right, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 7, 0, 0) };
        private readonly ProgressLine progress = new ProgressLine { Dock = DockStyle.Bottom };

        private readonly ContextMenuStrip memMenu = new ContextMenuStrip();
        private readonly List<Label> mutedLabels = new List<Label>();

        // Spalten Speicherkanäle
        private DataGridViewTextBoxColumn cCh, cFreq, cName, cClar;
        private DataGridViewComboBoxColumn cMode, cShift, cTone;
        private DataGridViewCheckBoxColumn cRxClar, cTxClar;
        // Spalten Menü
        private DataGridViewTextBoxColumn mNr, mName, mValue, mMeaning, mOrig, mRange;

        // ================================================================ Zustand
        private class MemRowInfo { public string BaseRaw; public char VfoMem = '1'; public string Reserved = "00"; public char Fixed = '0'; public string Error; }
        private class MenuRowInfo { public string Key; public string BaseValue; public string Error; }

        private string currentFile;
        private string sourceText = "";
        private string createdText;
        private bool dirty, loading, busy;
        private Ft991a current;
        private SimulatedRadio sim;
        /// <summary>Simuliertes Icom-/Kenwood-Gerät, bleibt wie sim über mehrere Live-Sitzungen erhalten.</summary>
        private ICatTransport civSim;

        /// <summary>Übertragungsweg der Simulation für das aktive Gerät (FT-991A: wie bisher SimulatedRadio).</summary>
        private ICatTransport SimTransport()
        {
            if (RigProfiles.Current.Protocol == RigProtocol.YaesuCat) { if (sim == null) sim = new SimulatedRadio(); return sim; }
            if (civSim == null) civSim = RigProfiles.Current.CreateSimulation();
            return civSim;
        }
        private MemoryFields copied;

        private readonly Timer deviceTimer = new Timer { Interval = 900 };

        public MainForm(string fileToOpen)
        {
            Text = RigProfiles.Brand(L.T("FT-991A Backup & Editor"));
            Width = 1180; Height = 820; MinimumSize = new Size(900, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            KeyPreview = true;
            AllowDrop = true;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            themeName = "radio";
            ReadSettingsTheme();
            Theme.Current = Theme.ByName(themeName, displayColor);

            rig = new RigControl(() => live);
            LiveFuncStrip.Controller = () => live;
            tuning = new TuningPanel(rig);
            filter = new FilterPanel();
            livePage.SetFilter(filter); // in der Spalte „Filter“
            livePage.AddTuning(tuning);
            rig.FrequencyPreview += hz => { display.PreviewHz = hz; display.Invalidate(); };
            display.FrequencyEntered += hz => rig.Tune(hz, null, L.T("Eingabe"));
            display.FrequencyStepped += hz => rig.SetFrequencyQuick(hz);
            display.ModeSelected += m => rig.SetMode(m);
            display.Info += s => Log(s);
            rig.Info += s => Log(s);
            TxGuard.Blocked += s => Log(s);
            TxGuard.TxEnabledChanged += (on, call) =>
            {
                if (IsDisposed) return;
                Action a = () => Log(on ? L.F("Senden freigegeben für {0} (Rufzeichen eingegeben).", call)
                                        : L.T("Senden gesperrt – kein gültiges Rufzeichen eingegeben."));
                if (InvokeRequired) BeginInvoke(a); else a();
            };
            dxPage = new DxClusterPage(rig);
            digitalPage = new Digital.DigitalPage(rig);
            kwPage = new KwSchedulePage(rig);
            beaconPage = new BeaconPage(rig);

            BuildHeader();
            BuildBars();
            BuildMemoryGrid();
            BuildMenuGrid();
            BuildLayout();
            WireEvents();

            FillEmptyMemoryRows();
            ApplyTheme();
            ThemeControls.Apply(this); // Auswahlfelder, Bildlaufleisten, Unterreiter überall im Programmdesign
            UpdateUi();
            Log(L.T("Willkommen! Daten mit „Aus Gerät lesen“ holen oder eine Sicherung öffnen."));

            Load += (s, e) => LoadSettings();
            Shown += (s, e) =>
            {
                if (!string.IsNullOrEmpty(fileToOpen) && File.Exists(fileToOpen)) OpenFile(fileToOpen);
                var p = cbPort.SelectedItem as PortItem;
                Updater.LoadState();
                if (!NoAutoConnect && Updater.JustUpdated())
                {
                    var notes = Updater.ChangelogSection(AppInfo.Version);
                    if (notes != null) using (var d = new WhatsNewDialog(notes)) d.ShowDialog(this);
                }
                if (Updater.DueForAutoCheck && !NoAutoConnect) Updater.CheckAsync(this, false, OnUpdateFound);
                if (!NoAutoConnect) _ = Propagation.RefreshAsync(); // Sonnenfluss und K-Index für die Empfangsschätzung (NOAA)
                // Bei laufendem Programm regelmäßig nachsehen (alle 3 Stunden, prüft jede Viertelstunde, ob es Zeit ist)
                if (!NoAutoConnect)
                {
                    updateTimer.Tick += (s2, e2) =>
                    {
                        if (announceWhenIdle != null && !busy && ContainsFocus) { var r = announceWhenIdle; announceWhenIdle = null; ShowUpdate(r); return; }
                        if (Updater.DueWhileRunning) Updater.CheckAsync(this, false, OnUpdateFound);
                        _ = Propagation.RefreshAsync();
                    };
                    updateTimer.Start();
                }
                if (p != null && p.IsEnhanced && !chkSim.Checked && !NoAutoConnect) RunRadio("Verbindungsprüfung", r => { }, StartLive, true);
            };
        }

        // ================================================================ Aufbau

        private static DataGridView NewGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                BorderStyle = BorderStyle.None, AutoGenerateColumns = false,
                EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = 38,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                EnableHeadersVisualStyles = false
            };
            g.RowTemplate.Height = 30;
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            g.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            g.DataError += (s, e) => { e.ThrowException = false; };
            typeof(DataGridView).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(g, true, null);
            return g;
        }

        private static TextBox NewSearchBox()
        {
            return new TextBox { Width = 220, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 3, 3, 3), Font = new Font("Segoe UI", 10f) };
        }

        private Label Muted(string text, Padding margin)
        {
            var l = new Label { Text = text, AutoSize = true, Margin = margin };
            mutedLabels.Add(l);
            return l;
        }

        private void BuildHeader()
        {
            mutedLabels.Add(lblSubtitle);
            lblBy.Click += (s, e) => Shell.Open(AppInfo.WebUrl);
            lblBy.MouseEnter += (s, e) => lblBy.Font = new Font(lblBy.Font, FontStyle.Underline);
            lblBy.MouseLeave += (s, e) => lblBy.Font = new Font(lblBy.Font, FontStyle.Regular);
            new ToolTip().SetToolTip(lblBy, L.T("Programmseite auf dg1mlk.de öffnen"));
            btnTheme.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSubtitle);
            header.Controls.Add(lblBy);
            header.Controls.Add(lblConn);
            header.Controls.Add(btnPower);
            btnPower.Font = new Font("Segoe UI Symbol", 12f);
            btnPower.Size = new Size(38, 34);
            btnPower.Click += (s, e) => TogglePower();
            header.Controls.Add(display);
            header.Controls.Add(meter);
            header.Controls.Add(meterBars);
            header.Controls.Add(waterfall);
            header.Controls.Add(scope);
            waterfall.Scope = scope;
            scope.ModeChanged += SaveSettings;
            scope.TimeBaseChanged += SaveSettings;
            meter.MeterStyleChanged += () => { PlaceHeader(); SaveSettings(); };
            waterfall.UserOffChanged += SaveSettings;
            lblConn.AutoSize = true;
            lblConn.Font = new Font("Segoe UI Semibold", 9.5f);
            header.Resize += (s, e) => PlaceHeader();
        }

        private void BuildBars()
        {
            actions.Controls.AddRange(new Control[] { btnOpen, btnSave, btnSaveAs, Spacer(), btnRead, btnWrite, Spacer(), btnCsv });
            actionsRight.Controls.Add(btnCancel); // Abbrechen muss in jedem Reiter sichtbar sein (auch bei der Verbindungsprüfung)
            actionsRight.Controls.Add(btnUpdate);

            actionsRight.Controls.Add(btnConn);
            actionsRight.Controls.Add(btnLang);
            actionsRight.Controls.Add(btnInfo);
            actionsRight.Controls.Add(btnHelp);
            btnTheme.Kind = ButtonKind.Ghost;
            tabBar.Dock = DockStyle.Fill;
            actionsRow.Controls.Add(tabBar);       // füllt den Rest
            actionsRow.Controls.Add(actionsRight); // zuletzt hinzugefügt = zuerst angedockt -> rechts

            cbBaud.Items.AddRange(RigProfiles.Current.Bauds); // FT-991A: 4800, 9600, 19200, 38400 wie bisher
            cbStop.Items.AddRange(new object[] { "1", "2" });
            foreach (var rp in RigProfiles.All) cbRig.Items.Add(rp);
            cbRig.SelectedItem = RigProfiles.Selected;
            var icomNow = RigProfiles.Current as IcomProfile;
            txtCiv.Text = icomNow != null ? icomNow.Address.ToString("X2") : "";
            lblCiv.Visible = txtCiv.Visible = icomNow != null;
            connBar.Controls.AddRange(new Control[]
            {
                Muted(L.T("Gerät"), new Padding(0, 9, 8, 0)), cbRig, lblCiv, txtCiv, Spacer(10),
                Muted("Port", new Padding(0, 9, 8, 0)), cbPort, btnRefresh, Spacer(10),
                Muted("Baud", new Padding(0, 9, 8, 0)), cbBaud,
                Muted(L.T("Stoppbits"), new Padding(0, 9, 8, 0)), cbStop, chkSim, btnTest
            });
            btnRefresh.Margin = new Padding(0, 2, 0, 0);
            btnRefresh.Height = 30;
            btnTest.Margin = new Padding(0, 1, 0, 0);
            btnTest.Height = 32;

            tabBar.Controls.Add(tabLive);
            tabBar.Controls.Add(tabDx);
            tabBar.Controls.Add(tabDigital);
            tabBar.Controls.Add(tabKw);
            tabBar.Controls.Add(tabBeacon);
            tabBar.Controls.Add(tabMem);
            tabBar.Controls.Add(tabMenu);
            tabLive.Margin = tabDx.Margin = tabDigital.Margin = tabKw.Margin = tabBeacon.Margin = tabMem.Margin = tabMenu.Margin = new Padding(0, 0, 4, 0);
        }

        private static Control Spacer(int w = 16)
        {
            return new Panel { Width = w, Height = 10, Margin = new Padding(0) };
        }

        private void BuildMemoryGrid()
        {
            cCh = new DataGridViewTextBoxColumn { HeaderText = L.T("KANAL"), ReadOnly = true, Width = 70 };
            cCh.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            cFreq = new DataGridViewTextBoxColumn { HeaderText = L.T("FREQUENZ (MHz)"), Width = 140, ToolTipText = L.T("z. B. 145,500 oder 7.074") };
            cFreq.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            cFreq.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            cMode = new DataGridViewComboBoxColumn { HeaderText = "MODE", Width = 110, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cMode.Items.AddRange(MemoryFields.ModeTexts);
            cName = new DataGridViewTextBoxColumn { HeaderText = L.T("NAME (MAX. 12)"), Width = 160, MaxInputLength = 12 };
            cName.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            cShift = new DataGridViewComboBoxColumn { HeaderText = L.T("RELAIS-ABLAGE"), Width = 130, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cShift.Items.AddRange(MemoryFields.ShiftTexts);
            cTone = new DataGridViewComboBoxColumn { HeaderText = L.T("TON-MODUS"), Width = 170, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            cTone.Items.AddRange(MemoryFields.ToneTexts);
            cClar = new DataGridViewTextBoxColumn { HeaderText = "CLARIFIER (Hz)", Width = 115, ToolTipText = "−9999 … +9999" };
            cClar.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            cRxClar = new DataGridViewCheckBoxColumn { HeaderText = "RX-CLAR", Width = 75, FlatStyle = FlatStyle.Flat };
            cTxClar = new DataGridViewCheckBoxColumn { HeaderText = "TX-CLAR", Width = 75, FlatStyle = FlatStyle.Flat };
            gridMem.Columns.AddRange(new DataGridViewColumn[] { cCh, cFreq, cMode, cName, cShift, cTone, cClar, cRxClar, cTxClar });
            cName.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            cName.MinimumWidth = 140;

            memMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            memMenu.Items.Add(L.T("Kanal kopieren"), null, (s, e) => CopyChannel());
            memMenu.Items.Add(L.T("In markierte Kanäle einfügen"), null, (s, e) => PasteChannel());
            memMenu.Items.Add(new ToolStripSeparator());
            memMenu.Items.Add(L.T("Markierte Kanäle leeren"), null, (s, e) => ClearChannels());
            memMenu.Items.Add(L.T("Änderungen verwerfen"), null, (s, e) => RevertMemRows());
            gridMem.ContextMenuStrip = memMenu;
        }

        private void BuildMenuGrid()
        {
            mNr = new DataGridViewTextBoxColumn { HeaderText = L.T("NR."), ReadOnly = true, Width = 65 };
            mNr.DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
            mName = new DataGridViewTextBoxColumn { HeaderText = L.T("MENÜPUNKT"), ReadOnly = true, Width = 280 };
            mValue = new DataGridViewTextBoxColumn { HeaderText = L.T("WERT"), Width = 120 };
            mValue.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            mMeaning = new DataGridViewTextBoxColumn { HeaderText = L.T("BEDEUTUNG"), ReadOnly = true, Width = 150 };
            mOrig = new DataGridViewTextBoxColumn { HeaderText = L.T("URSPRÜNGLICH"), ReadOnly = true, Width = 120 };
            mOrig.DefaultCellStyle.Font = new Font("Cascadia Mono", 10f);
            mRange = new DataGridViewTextBoxColumn { HeaderText = L.T("WERTEBEREICH LAUT HANDBUCH"), ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
            gridMenu.Columns.AddRange(new DataGridViewColumn[] { mNr, mName, mValue, mMeaning, mOrig, mRange });
        }

        private Panel Card(Control inner)
        {
            var card = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1) };
            card.Tag = "card";
            card.Controls.Add(inner);
            return card;
        }

        private void BuildLayout()
        {
            // Seite Speicherkanäle
            var memTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false, Padding = new Padding(0, 2, 0, 6) };
            memTop.Controls.Add(Muted(L.T("Suchen"), new Padding(0, 7, 8, 0)));
            memTop.Controls.Add(txtMemSearch);
            memTop.Controls.Add(chkOnlyUsed);
            memTop.Controls.Add(Muted(L.T("Gelb = geändert   ·   Rot = ungültig   ·   Rechtsklick für Kopieren/Einfügen/Leeren   ·   CTCSS-Ton/DCS-Code nur am Gerät"),
                new Padding(20, 7, 0, 0)));
            memPage.Controls.Add(Card(gridMem));
            memPage.Controls.Add(memTop);

            // Seite Menü
            var menuTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false, Padding = new Padding(0, 2, 0, 6) };
            menuTop.Controls.Add(Muted(L.T("Suchen"), new Padding(0, 7, 8, 0)));
            menuTop.Controls.Add(txtMenuSearch);
            menuTop.Controls.Add(chkOnlyChanged);
            menuTop.Controls.Add(Muted(L.T("Werte im CAT-Format (Befehl EX)   ·   Länge bleibt gleich   ·   031–033 werden nie geschrieben"),
                new Padding(20, 7, 0, 0)));
            menuPage.Controls.Add(Card(gridMenu));
            menuPage.Controls.Add(menuTop);

            content.Controls.Add(livePage);
            content.Controls.Add(dxPage);
            content.Controls.Add(digitalPage);
            content.Controls.Add(kwPage);
            content.Controls.Add(beaconPage);
            content.Controls.Add(memPage);
            content.Controls.Add(menuPage);

            logPanel.Controls.Add(Card(txtLog));
            logPanel.Controls.Add(logHeader);

            statusBar.Controls.Add(lblStatus);
            statusBar.Controls.Add(lblChanges);

            // Reihenfolge: zuletzt hinzugefügt = zuerst angedockt
            Controls.Add(content);
            Controls.Add(logSplitter);
            Controls.Add(logPanel);
            Controls.Add(progress);
            Controls.Add(statusBar);
            Controls.Add(tabLine);
            Controls.Add(actionsRow);
            Controls.Add(receiverBar);
            Controls.Add(header);
        }

        private void WireEvents()
        {
            btnOpen.Click += (s, e) => OpenFileDialogAndLoad();
            btnSave.Click += (s, e) => Save(false);
            btnSaveAs.Click += (s, e) => Save(true);
            btnCsv.Click += (s, e) => ExportCsv();
            btnRead.Click += (s, e) => ReadFromRadio();
            btnWrite.Click += (s, e) => WriteToRadio();
            btnCancel.Click += (s, e) => { var c = current; if (c != null) { c.CancelRequested = true; Log(L.T("Abbruch angefordert …")); } };
            btnRefresh.Click += (s, e) => RefreshPorts(true);
            btnTest.Click += (s, e) => RunRadio("Verbindungsprüfung", r => { }, null, true);
            btnTheme.Click += (s, e) =>
            {
                themeName = themeName == "dark" ? "light" : themeName == "light" ? "radio" : "dark";
                Theme.Current = Theme.ByName(themeName, displayColor);
                ApplyTheme(); SaveSettings();
                if (themeName == "radio") Log(L.T("Design „FT-991A“ – Display-Farbe ") + Theme.DisplayColorNames[displayColor] + L.T(" (wie Menü 006 DISPLAY COLOR am Gerät)."));
            };
            cbRig.SelectionChangeCommitted += (s, e) => OnRigSelected();
            txtCiv.Leave += (s, e) => OnCivAddressEntered();
            txtCiv.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OnCivAddressEntered(); } };
            chkSim.CheckedChanged += (s, e) => { cbPort.Enabled = cbBaud.Enabled = cbStop.Enabled = !chkSim.Checked; SetConn(null, null); };
            tabLive.Click += (s, e) => ShowPage(0);
            tabDx.Click += (s, e) => ShowPage(1);
            tabDigital.Click += (s, e) => ShowPage(2);
            tabMem.Click += (s, e) => ShowPage(3);
            tabMenu.Click += (s, e) => ShowPage(4);
            tabKw.Click += (s, e) => ShowPage(5);
            tabBeacon.Click += (s, e) => ShowPage(6);
            btnConn.Click += (s, e) => ShowConnectionDialog();
            btnLang.Click += (s, e) => ShowLanguageMenu();
            btnHelp.Click += (s, e) => HelpDialog.ShowAt(this, HelpDialog.ChapterForTab[currentPage]);
            btnInfo.Click += (s, e) =>
            {
                bool check;
                using (var d = new AboutDialog()) { d.ShowDialog(this); check = d.CheckNow; }
                if (check) Updater.CheckAsync(this, true, ShowUpdate);
            };
            btnUpdate.Click += (s, e) => { if (pendingUpdate != null) ShowUpdate(pendingUpdate); };
            livePage.BtnLive.Click += (s, e) => { if (live != null && live.Running) StopLive(); else StartLive(); };
            livePage.Info += s => Log(s);
            livePage.FavoritesChanged += () => SaveSettings();

            gridMem.CellValueChanged += MemCellChanged;
            gridMenu.CellValueChanged += MenuCellChanged;
            foreach (var g in new[] { gridMem, gridMenu })
            {
                var grid = g;
                grid.CurrentCellDirtyStateChanged += (s, e) =>
                {
                    if (grid.IsCurrentCellDirty && !(grid.CurrentCell is DataGridViewTextBoxCell))
                        grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                };
                grid.EditingControlShowing += (s, e) =>
                {
                    e.Control.BackColor = Theme.Current.Surface2;
                    e.Control.ForeColor = Theme.Current.Text;
                };
            }
            gridMem.CellClick += (s, e) =>
            {
                if (e.RowIndex < 0 || busy) return;
                if (gridMem.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn)
                {
                    gridMem.BeginEdit(true);
                    var cb = gridMem.EditingControl as ComboBox;
                    if (cb != null) cb.DroppedDown = true;
                }
            };
            gridMem.CellMouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !gridMem.Rows[e.RowIndex].Selected)
                {
                    gridMem.ClearSelection();
                    gridMem.Rows[e.RowIndex].Selected = true;
                }
            };
            gridMem.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var info = gridMem.Rows[e.RowIndex].Tag as MemRowInfo;
                if (info != null && info.Error != null) e.ToolTipText = info.Error;
            };
            gridMenu.CellToolTipTextNeeded += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var info = gridMenu.Rows[e.RowIndex].Tag as MenuRowInfo;
                if (info == null) return;
                if (info.Error != null) { e.ToolTipText = info.Error; return; }
                // Erklärung zum Menüpunkt (eigene Kurzfassung nach dem Handbuch)
                string help = MenuHelp.Get(info.Key);
                if (help.Length > 0) e.ToolTipText = info.Key + "  " + MenuNames.Get(info.Key) + "\n" + help;
            };

            txtMemSearch.TextChanged += (s, e) => ApplyMemFilter();
            chkOnlyUsed.CheckedChanged += (s, e) => ApplyMemFilter();
            txtMenuSearch.TextChanged += (s, e) => ApplyMenuFilter();
            chkOnlyChanged.CheckedChanged += (s, e) => ApplyMenuFilter();

            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S) { Save(false); e.Handled = true; }
                else if (e.Control && e.KeyCode == Keys.O) { OpenFileDialogAndLoad(); e.Handled = true; }
                else if (e.KeyCode == Keys.F1) { HelpDialog.ShowAt(this, HelpDialog.ChapterForTab[currentPage]); e.Handled = true; }
            };
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && ConfirmDiscard()) OpenFile(files[0]);
            };
            FormClosing += (s, e) =>
            {
                if (busy) { MessageBox.Show(this, L.T("Bitte warten, bis der laufende Vorgang beendet ist (oder Abbrechen).")); e.Cancel = true; return; }
                if (!ConfirmDiscard()) e.Cancel = true;
                else { SaveSettings(); dxPage.Shutdown(); if (live != null) live.Stop(); }
            };
            deviceTimer.Tick += (s, e) =>
            {
                deviceTimer.Stop();
                if (!busy) RefreshPorts(true);
            };
        }

        /// <summary>USB-Geräte an-/abgesteckt: Portliste neu einlesen.</summary>
        protected override void WndProc(ref Message m)
        {
            const int WM_DEVICECHANGE = 0x0219;
            if (m.Msg == WM_DEVICECHANGE) { deviceTimer.Stop(); deviceTimer.Start(); }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(this, Theme.Current.IsDark);
        }

        /// <summary>Sprachauswahl: speichert die Sprache und startet das Programm auf Wunsch neu.</summary>
        private void ShowLanguageMenu()
        {
            var t = Theme.Current;
            var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = t.Surface2, ForeColor = t.Text, Font = Font };
            for (int i = 0; i < L.Codes.Length; i++)
            {
                string code = L.Codes[i];
                var item = new ToolStripMenuItem(L.Names[i]) { Checked = code == L.Code, ForeColor = t.Text };
                if (code == L.Code) item.Font = new Font(Font, FontStyle.Bold);
                item.Click += (s, e) => ChangeLanguage(code);
                menu.Items.Add(item);
            }
            menu.Show(btnLang, new Point(0, btnLang.Height));
        }

        private void ChangeLanguage(string code)
        {
            if (code == L.Code) return;
            L.Save(code);
            L.Set(code); // Rückfrage schon in der neuen Sprache
            var answer = MessageBox.Show(this, L.T("Die Sprache wird nach einem Neustart des Programms übernommen. Jetzt neu starten?"),
                L.T("Sprache"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            if (busy || !ConfirmDiscard()) return;
            dirty = false;
            SaveSettings();
            dxPage.Shutdown();
            if (live != null) live.Stop();
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = false }); } catch { }
            Close();
        }

        /// <summary>Reiter: 0 Live-Betrieb, 1 DX-Cluster, 2 Digital, 3 Speicherkanäle, 4 Menü-Einstellungen, 5 KW-Hörplan, 6 Baken (stehen in der Leiste hinter Digital).</summary>
        private void ShowPage(int i)
        {
            gridMem.EndEdit(); gridMenu.EndEdit();
            currentPage = i;
            Control[] pages = { livePage, dxPage, digitalPage, memPage, menuPage, kwPage, beaconPage };
            ModernButton[] tabs = { tabLive, tabDx, tabDigital, tabMem, tabMenu, tabKw, tabBeacon };
            // Knopfleiste (Öffnen … CSV-Export) gehört zu Speicherkanälen und Menü – oben in die gerade sichtbare der beiden Seiten
            var host = i == 3 ? memPage : i == 4 ? menuPage : null;
            if (host != null && actions.Parent != host)
            {
                host.SuspendLayout();
                host.Controls.Add(actions); // zuletzt hinzugefügt = zuerst angedockt -> ganz oben
                host.ResumeLayout();
            }
            for (int k = 0; k < pages.Length; k++)
            {
                pages[k].Visible = k == i;
                tabs[k].Checked = k == i;
                tabs[k].Invalidate();
            }
        }

        // ================================================================ Theme

        private void ApplyTheme()
        {
            var t = Theme.Current;
            SuspendLayout();
            BackColor = t.Bg;
            ForeColor = t.Text;
            header.BackColor = t.RadioStyle ? t.Bg : t.Surface;
            receiverBar.ApplyTheme(header.BackColor);
            actionsRight.BackColor = actionsRow.BackColor = t.Bg;
            actions.BackColor = t.Bg;
            connBar.BackColor = t.Surface;
            tabBar.BackColor = t.Bg;
            tabLine.BackColor = t.Border;
            content.BackColor = t.Bg;
            memPage.BackColor = menuPage.BackColor = t.Bg;
            logPanel.BackColor = t.Bg;
            logSplitter.BackColor = t.Bg;
            statusBar.BackColor = t.Surface;
            progress.BackColor = t.Bg;
            lblTitle.ForeColor = t.Text;
            logHeader.ForeColor = t.Muted;
            lblStatus.ForeColor = t.Muted;
            lblChanges.ForeColor = t.Warn;
            foreach (var l in mutedLabels) l.ForeColor = t.Muted;
            lblBy.ForeColor = t.Accent;
            txtLog.BackColor = t.LogBg;
            txtLog.ForeColor = t.IsDark ? Color.FromArgb(200, 205, 212) : Color.FromArgb(55, 60, 68);
            foreach (var tb in new[] { txtMemSearch, txtMenuSearch }) { tb.BackColor = t.Surface2; tb.ForeColor = t.Text; }
            foreach (var cb in new[] { chkSim, chkOnlyUsed, chkOnlyChanged })
            {
                cb.ForeColor = t.Text;
                cb.FlatAppearance.BorderColor = t.Border;
                cb.FlatAppearance.CheckedBackColor = t.Accent;
            }
            foreach (var c in new[] { cbRig, cbPort, cbBaud, cbStop }) { c.BackColor = t.Surface2; c.ForeColor = t.Text; c.Invalidate(); }
            txtCiv.BackColor = t.Surface2; txtCiv.ForeColor = t.Text; lblCiv.ForeColor = t.Muted;
            foreach (Control c in Descendants(this))
                if (c is Panel && Equals(c.Tag, "card")) c.BackColor = t.Border;
            foreach (var b in Descendants(this).OfType<ModernButton>()) b.Invalidate();
            btnTheme.Text = t.Name == "dark" ? "☀  Design: Dunkel" : t.Name == "light" ? "◐  Design: Hell" : "▣  Design: FT-991A";
            lblTitle.Font = new Font(t.RadioStyle ? "Bahnschrift SemiBold" : "Segoe UI Semibold", 17f);
            PlaceHeader();
            display.Invalidate();

            foreach (var g in new[] { gridMem, gridMenu }) StyleGrid(g, t);
            livePage.ApplyTheme();
            tuning.ApplyTheme();
            filter.ApplyTheme();
            dxPage.ApplyTheme();
            digitalPage.ApplyTheme();
            kwPage.ApplyTheme();
            beaconPage.ApplyTheme();
            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
            mOrig.DefaultCellStyle.ForeColor = t.Muted;
            mRange.DefaultCellStyle.ForeColor = t.Muted;
            mMeaning.DefaultCellStyle.ForeColor = t.Accent;
            foreach (ToolStripItem i in memMenu.Items) i.ForeColor = t.Text;
            memMenu.BackColor = t.Surface;
            SetConn(lastConnOk, lastConnText);

            Theme.ApplyTitleBar(this, t.IsDark);
            Theme.ApplyScrollbars(gridMem, t.IsDark);
            Theme.ApplyScrollbars(gridMenu, t.IsDark);
            Theme.ApplyScrollbars(txtLog, t.IsDark);
            ResumeLayout(true);
            Invalidate(true);
        }

        private static void StyleGrid(DataGridView g, Theme t)
        {
            g.BackgroundColor = t.Surface;
            g.GridColor = t.GridLine;
            g.DefaultCellStyle.BackColor = t.Surface;
            g.DefaultCellStyle.ForeColor = t.Text;
            g.DefaultCellStyle.SelectionBackColor = t.Selection;
            g.DefaultCellStyle.SelectionForeColor = t.Text;
            g.ColumnHeadersDefaultCellStyle.BackColor = t.Header;
            g.ColumnHeadersDefaultCellStyle.ForeColor = t.Muted;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Header;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = t.Muted;
        }

        private static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control c in root.Controls)
            {
                yield return c;
                foreach (var d in Descendants(c)) yield return d;
            }
        }

        /// <summary>
        /// Titel zweizeilig: „FT-991A“ groß, darunter „Manager by dg1mlk.de“ klein und genau so breit
        /// (Schriftgröße der zweiten Zeile wird passend gewählt, „by dg1mlk.de“ endet bündig mit dem Titel).
        /// </summary>
        private void PlaceTitle()
        {
            // zweite Zeile in fester, gut lesbarer Größe; „FT-991A“ wird so groß gewählt, dass es genau so breit ist
            if (lblSubtitle.Font.Size != 9f) { lblSubtitle.Font = new Font("Segoe UI", 9f); lblBy.Font = new Font("Segoe UI", 9f, lblBy.Font.Style); }
            int gap = TextRenderer.MeasureText(" ", lblSubtitle.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int lineW = Ink(lblSubtitle) + gap + Ink(lblBy);
            string family = lblTitle.Font.FontFamily.Name;
            float size = 14f;
            for (float s = 14f; s <= 30f; s += 0.5f)
            {
                using (var f = new Font(family, s))
                    if (TextRenderer.MeasureText(lblTitle.Text, f, Size.Empty, TextFormatFlags.NoPadding).Width > lineW) break;
                size = s;
            }
            if (lblTitle.Font.Size != size) lblTitle.Font = new Font(family, size);
            int titleH = TextRenderer.MeasureText(lblTitle.Text, lblTitle.Font, Size.Empty, TextFormatFlags.NoPadding).Height;
            int subH = lblSubtitle.PreferredSize.Height;
            int top = Math.Max(0, (header.Height - titleH - subH) / 2);
            int left = 20;
            // Labels zeichnen mit etwas Innenabstand: Position so verschieben, dass die Schrift selbst bündig sitzt
            int padT = (lblTitle.PreferredSize.Width - Ink(lblTitle)) / 2, padS = (lblSubtitle.PreferredSize.Width - Ink(lblSubtitle)) / 2;
            int padB = (lblBy.PreferredSize.Width - Ink(lblBy)) / 2;
            lblTitle.Location = new Point(left - padT, top - (lblTitle.PreferredSize.Height - titleH) / 2);
            lblSubtitle.Location = new Point(left - padS, top + titleH);
            lblBy.Location = new Point(left + lineW - Ink(lblBy) - padB, top + titleH);
        }

        private static int Ink(Label l)
        {
            return TextRenderer.MeasureText(l.Text, l.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        }

        private void PlaceHeader()
        {
            PlaceTitle();
            lblConn.Location = new Point(header.Width - lblConn.Width - 22, (header.Height - lblConn.Height) / 2);
            btnPower.Location = new Point(lblConn.Left - btnPower.Width - 8, (header.Height - btnPower.Height) / 2);
            int displayRight = btnPower.Visible ? btnPower.Left : lblConn.Left;
            display.Location = new Point(displayRight - display.Width - 20, (header.Height - display.Height) / 2);
            // S-Meter zwischen Titel und Display, nur wenn genug Platz ist
            meter.Location = new Point(Math.Max(lblSubtitle.Right, lblBy.Right) + 20, (header.Height - meter.Height) / 2);
            int room = display.Left - 16;
            bool showMeter = meter.Right <= room;
            meter.Visible = showMeter;
            int x = meter.Right + 12;
            meterBars.Location = new Point(x, meter.Top);
            bool showBars = showMeter && meter.MeterStyle != SMeterControl.BarStyle && meterBars.Right <= room;
            meterBars.Visible = showBars;
            if (showBars) x = meterBars.Right + 12;
            waterfall.Location = new Point(x, meter.Top);
            // Wasserfall und Audio-Scope teilen den Platz 3 : 1 (zusammen höchstens 640 px); zu eng: nur der Wasserfall
            int avail = Math.Min(640, room - x);
            int scw = (avail - 12) / 4;
            bool showScope = showMeter && scw >= 70 && avail - 12 - scw >= 150;
            if (showScope) scope.Width = scw;
            scope.Visible = showScope;
            int scopeRoom = showScope ? scope.Width + 12 : 0;
            int wfw = showScope ? avail - scopeRoom : Math.Min(480, avail);
            if (wfw >= 150) waterfall.Width = wfw;
            waterfall.Visible = showMeter && wfw >= 150;
            if (showScope) scope.Location = new Point(waterfall.Right + 12, meter.Top);
        }

        /// <summary>Zustand des Geräts in der Display-Anzeige zeigen; im FT-991A-Design die Display-Farbe übernehmen.</summary>
        private void ShowRadioStatus(RadioStatus s)
        {
            string modeText = s != null && s.Valid ? MemoryFields.ModeText(s.Mode) : "";
            display.SetStatus(s, modeText);
            // AM und FM haben mehr NF-Bandbreite: Spektrum, Kurve und Equalizer bis 5 kHz
            waterfall.MaxHz = modeText.StartsWith("AM") || modeText.StartsWith("FM") || modeText.Contains("C4FM") ? 5000 : 3000;
            if (s != null && s.DisplayColor >= 0 && s.DisplayColor != displayColor)
            {
                displayColor = s.DisplayColor;
                if (themeName == "radio") { Theme.Current = Theme.Radio(displayColor); ApplyTheme(); }
                SaveSettings();
            }
        }

        private bool? lastConnOk;
        private string lastConnText;

        /// <summary>Verbindungsanzeige: ok=null → nicht geprüft.</summary>
        private void SetConn(bool? ok, string text)
        {
            lastConnOk = ok; lastConnText = text;
            var t = Theme.Current;
            if (ok == null) { lblConn.Text = L.T("○  nicht geprüft"); lblConn.ForeColor = t.Muted; PlaceHeader(); }
            else
            {
                // dreizeilig und schmal: „FT-991A live“, Port, Baudrate untereinander
                var parts = (text ?? "").Split(new[] { "·" }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0);
                lblConn.Text = "●  " + string.Join("\n     ", parts);
                lblConn.ForeColor = ok.Value ? t.Success : t.Danger;
            }
            PlaceHeader();
        }

        // ================================================================ Daten <-> Tabellen

        private void FillEmptyMemoryRows()
        {
            loading = true;
            gridMem.Rows.Clear();
            for (int ch = Ft991a.MemFirst; ch <= Ft991a.MemLast; ch++)
            {
                int i = gridMem.Rows.Add();
                var row = gridMem.Rows[i];
                row.Cells[cCh.Index].Value = Ft991a.ChannelLabel(ch);
                row.Tag = new MemRowInfo();
                SetMemRow(row, null);
            }
            loading = false;
        }

        private void LoadDocument(BackupData data, string source, string file)
        {
            loading = true;
            var byChannel = new Dictionary<int, MemoryFields>();
            foreach (var m in data.Memories)
            {
                var f = MemoryFields.Parse(m.Raw);
                if (f != null) byChannel[f.Channel] = f;
            }
            for (int ch = Ft991a.MemFirst; ch <= Ft991a.MemLast; ch++)
            {
                var row = gridMem.Rows[ch - Ft991a.MemFirst];
                MemoryFields f;
                byChannel.TryGetValue(ch, out f);
                var info = new MemRowInfo();
                if (f != null) { info.BaseRaw = f.ToRaw(); info.VfoMem = f.VfoMem; info.Reserved = f.Reserved; info.Fixed = f.Fixed; }
                row.Tag = info;
                SetMemRow(row, f);
            }

            gridMenu.Rows.Clear();
            foreach (var key in data.Menus.Keys.OrderBy(k => k))
            {
                int i = gridMenu.Rows.Add(key, MenuNames.Get(key), data.Menus[key], MenuNames.Meaning(key, data.Menus[key]),
                                          data.Menus[key], MenuNames.Range(key));
                gridMenu.Rows[i].Tag = new MenuRowInfo { Key = key, BaseValue = data.Menus[key] };
                if (Ft991a.DefaultSkipMenus.Contains(key))
                {
                    gridMenu.Rows[i].Cells[mValue.Index].ReadOnly = true;
                    gridMenu.Rows[i].Cells[mName.Index].Value = MenuNames.Get(key) + L.T("  (nur lesen)");
                }
            }
            loading = false;

            livePage.SetMemories(byChannel.Values.Where(f => f.FrequencyHz > 0).Select(f => new MemItem
            {
                Channel = f.Channel, Label = Ft991a.ChannelLabel(f.Channel), Name = (f.Name ?? "").Trim(),
                Mode = MemoryFields.ModeText(f.Mode), FrequencyHz = f.FrequencyHz
            }));

            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
            currentFile = file;
            sourceText = source;
            createdText = data.Created;
            dirty = false;
            ApplyMemFilter();
            ApplyMenuFilter();
            UpdateUi();
        }

        private void SetMemRow(DataGridViewRow row, MemoryFields f)
        {
            var c = row.Cells;
            if (f == null)
            {
                c[cFreq.Index].Value = null; c[cMode.Index].Value = null; c[cName.Index].Value = null;
                c[cShift.Index].Value = null; c[cTone.Index].Value = null; c[cClar.Index].Value = null;
                c[cRxClar.Index].Value = false; c[cTxClar.Index].Value = false;
                return;
            }
            c[cFreq.Index].Value = FormatMHz(f.FrequencyHz);
            string mode = MemoryFields.ModeText(f.Mode);
            if (!cMode.Items.Contains(mode)) cMode.Items.Add(mode);
            c[cMode.Index].Value = mode;
            c[cName.Index].Value = f.Name;
            c[cShift.Index].Value = MemoryFields.ShiftTexts[Math.Max(0, Math.Min(2, f.Shift - '0'))];
            c[cTone.Index].Value = MemoryFields.ToneTexts[Math.Max(0, Math.Min(4, f.ToneMode - '0'))];
            c[cClar.Index].Value = f.ClarifierHz.ToString("+0;-0;0");
            c[cRxClar.Index].Value = f.RxClarifier;
            c[cTxClar.Index].Value = f.TxClarifier;
        }

        /// <summary>Liest eine Zeile der Kanaltabelle. Liefert null für leere Kanäle; Fehler in 'error'.</summary>
        private MemoryFields ReadMemRow(DataGridViewRow row, out string error)
        {
            error = null;
            var c = row.Cells;
            var info = (MemRowInfo)row.Tag;
            string freqText = Convert.ToString(c[cFreq.Index].Value).Trim();
            if (freqText.Length == 0) return null;

            var f = new MemoryFields { Channel = row.Index + Ft991a.MemFirst, VfoMem = info.VfoMem, Reserved = info.Reserved, Fixed = info.Fixed };
            long hz;
            if (!TryParseMHz(freqText, out hz)) { error = L.T("Frequenz nicht lesbar (Beispiel: 145,500)"); return f; }
            f.FrequencyHz = hz;
            f.Mode = MemoryFields.ModeCode(Convert.ToString(c[cMode.Index].Value));
            f.Name = Convert.ToString(c[cName.Index].Value);
            f.Shift = (char)('0' + Math.Max(0, Array.IndexOf(MemoryFields.ShiftTexts, Convert.ToString(c[cShift.Index].Value))));
            f.ToneMode = (char)('0' + Math.Max(0, Array.IndexOf(MemoryFields.ToneTexts, Convert.ToString(c[cTone.Index].Value))));
            int clar;
            string clarText = Convert.ToString(c[cClar.Index].Value).Trim();
            if (clarText.Length == 0) clarText = "0";
            if (!int.TryParse(clarText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out clar)) { error = L.T("Clarifier: ganze Zahl in Hz"); return f; }
            f.ClarifierHz = clar;
            f.RxClarifier = Equals(c[cRxClar.Index].Value, true);
            f.TxClarifier = Equals(c[cTxClar.Index].Value, true);
            error = f.Validate();
            return f;
        }

        private void MemCellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0) return;
            var row = gridMem.Rows[e.RowIndex];
            if (e.ColumnIndex == cFreq.Index)
            {
                string text = Convert.ToString(row.Cells[cFreq.Index].Value).Trim();
                long hz;
                if (text.Length > 0 && TryParseMHz(text, out hz))
                {
                    loading = true;
                    row.Cells[cFreq.Index].Value = FormatMHz(hz);
                    if (row.Cells[cMode.Index].Value == null) row.Cells[cMode.Index].Value = MemoryFields.ModeText(MemoryFields.DefaultMode(hz));
                    if (row.Cells[cShift.Index].Value == null) row.Cells[cShift.Index].Value = MemoryFields.ShiftTexts[0];
                    if (row.Cells[cTone.Index].Value == null) row.Cells[cTone.Index].Value = MemoryFields.ToneTexts[0];
                    if (row.Cells[cClar.Index].Value == null) row.Cells[cClar.Index].Value = "0";
                    loading = false;
                }
                else if (text.Length == 0) { loading = true; SetMemRow(row, null); loading = false; }
            }
            dirty = true;
            UpdateMemRowState(row);
            UpdateUi();
        }

        private void UpdateMemRowState(DataGridViewRow row)
        {
            var t = Theme.Current;
            var info = (MemRowInfo)row.Tag;
            string err;
            var f = ReadMemRow(row, out err);
            info.Error = err;
            string raw = f == null || err != null ? null : f.ToRaw();
            bool changed = err != null || raw != info.BaseRaw;
            row.DefaultCellStyle.BackColor = err != null ? t.Error : changed ? t.Changed : Color.Empty;
            row.Cells[cCh.Index].Style.ForeColor = f == null ? t.Muted : Color.Empty;
        }

        private void MenuCellChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (loading || e.RowIndex < 0) return;
            dirty = true;
            UpdateMenuRowState(gridMenu.Rows[e.RowIndex]);
            UpdateUi();
        }

        private void UpdateMenuRowState(DataGridViewRow row)
        {
            var t = Theme.Current;
            var info = (MenuRowInfo)row.Tag;
            string val = Convert.ToString(row.Cells[mValue.Index].Value);
            info.Error = null;
            if (val.Length != info.BaseValue.Length)
                info.Error = L.F("Der Wert muss {0} Zeichen lang sein (wie ursprünglich).", info.BaseValue.Length);
            else if (info.BaseValue.All(char.IsDigit) && !val.All(char.IsDigit))
                info.Error = L.T("Nur Ziffern erlaubt.");
            else if (val.IndexOf(';') >= 0)
                info.Error = L.T("Das Zeichen ; ist nicht erlaubt.");
            row.DefaultCellStyle.BackColor = info.Error != null ? t.Error : val != info.BaseValue ? t.Changed : Color.Empty;
            string meaning = MenuNames.Meaning(info.Key, val);
            if (!Equals(row.Cells[mMeaning.Index].Value, meaning))
            {
                bool l = loading; loading = true;
                row.Cells[mMeaning.Index].Value = meaning;
                loading = l;
            }
        }

        private BackupData BuildDocument(List<string> errors)
        {
            var data = new BackupData
            {
                Created = createdText ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                RadioId = Ft991a.Ft991aId
            };
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                var info = (MenuRowInfo)row.Tag;
                if (info.Error != null) errors.Add(L.T("Menü ") + info.Key + ": " + info.Error);
                else data.Menus[info.Key] = Convert.ToString(row.Cells[mValue.Index].Value);
            }
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string err;
                var f = ReadMemRow(row, out err);
                if (f == null) continue;
                if (err != null) { errors.Add(L.T("Kanal ") + Ft991a.ChannelLabel(f.Channel) + ": " + err); continue; }
                data.Memories.Add(Ft991a.Decode(f.ToRaw()));
            }
            return data;
        }

        private void AcceptAsBaseline()
        {
            loading = true;
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string err;
                var f = ReadMemRow(row, out err);
                if (err == null) ((MemRowInfo)row.Tag).BaseRaw = f == null ? null : f.ToRaw();
            }
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                var info = (MenuRowInfo)row.Tag;
                if (info.Error == null)
                {
                    info.BaseValue = Convert.ToString(row.Cells[mValue.Index].Value);
                    row.Cells[mOrig.Index].Value = info.BaseValue;
                }
            }
            loading = false;
            foreach (DataGridViewRow r in gridMem.Rows) UpdateMemRowState(r);
            foreach (DataGridViewRow r in gridMenu.Rows) UpdateMenuRowState(r);
        }

        // ================================================================ Kontextmenü Kanäle

        private List<DataGridViewRow> SelectedMemRows()
        {
            var rows = gridMem.SelectedRows.Cast<DataGridViewRow>().ToList();
            if (rows.Count == 0 && gridMem.CurrentRow != null) rows.Add(gridMem.CurrentRow);
            return rows.OrderBy(r => r.Index).ToList();
        }

        private void CopyChannel()
        {
            var rows = SelectedMemRows();
            if (rows.Count == 0) return;
            string err;
            copied = ReadMemRow(rows[0], out err);
            Log(copied == null ? L.T("Kanal ist leer – nichts kopiert.") : L.F("Kanal {0} kopiert.", rows[0].Cells[cCh.Index].Value));
        }

        private void PasteChannel()
        {
            if (copied == null) { Log(L.T("Zuerst einen belegten Kanal kopieren.")); return; }
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, copied);
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            dirty = true;
            UpdateUi();
        }

        private void ClearChannels()
        {
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, null);
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            dirty = true;
            UpdateUi();
        }

        private void RevertMemRows()
        {
            gridMem.EndEdit();
            loading = true;
            foreach (var row in SelectedMemRows()) SetMemRow(row, MemoryFields.Parse(((MemRowInfo)row.Tag).BaseRaw));
            loading = false;
            foreach (var row in SelectedMemRows()) UpdateMemRowState(row);
            UpdateUi();
        }

        // ================================================================ Filter

        private void ApplyMemFilter()
        {
            string q = txtMemSearch.Text.Trim().ToLowerInvariant();
            gridMem.CurrentCell = null;
            foreach (DataGridViewRow row in gridMem.Rows)
            {
                string freq = Convert.ToString(row.Cells[cFreq.Index].Value);
                bool used = freq.Length > 0 || row.DefaultCellStyle.BackColor != Color.Empty;
                string text = (Convert.ToString(row.Cells[cCh.Index].Value) + " " + freq + " " + Convert.ToString(row.Cells[cName.Index].Value) + " " +
                               Convert.ToString(row.Cells[cMode.Index].Value)).ToLowerInvariant();
                row.Visible = (!chkOnlyUsed.Checked || used) && (q.Length == 0 || text.Contains(q));
            }
        }

        private void ApplyMenuFilter()
        {
            string q = txtMenuSearch.Text.Trim().ToLowerInvariant();
            gridMenu.CurrentCell = null;
            foreach (DataGridViewRow row in gridMenu.Rows)
            {
                string text = (Convert.ToString(row.Cells[mNr.Index].Value) + " " + Convert.ToString(row.Cells[mName.Index].Value)).ToLowerInvariant();
                bool changed = row.DefaultCellStyle.BackColor != Color.Empty;
                row.Visible = (!chkOnlyChanged.Checked || changed) && (q.Length == 0 || text.Contains(q));
            }
        }

        // ================================================================ Dateien

        private bool ConfirmDiscard()
        {
            if (!dirty) return true;
            var r = MessageBox.Show(this, L.T("Es gibt ungespeicherte Änderungen. Jetzt speichern?"), L.T("Ungespeicherte Änderungen"),
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(false);
            return true;
        }

        private void OpenFileDialogAndLoad()
        {
            if (busy || !ConfirmDiscard()) return;
            using (var dlg = new OpenFileDialog { Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = DefaultFolder })
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
        }

        private void OpenFile(string file)
        {
            try
            {
                var data = BackupData.Load(file);
                if (data.RadioId != null && data.RadioId.StartsWith("IC-"))
                    throw new InvalidDataException(L.F("Das ist eine Sicherung von „{0}“. Sie wird mit „Ins Gerät schreiben“ zurückgespielt (Gerät {0} wählen); die Tabellen zeigen nur FT-991A-Daten.", data.RadioId));
                LoadDocument(data, "Datei", file);
                Log(L.F("Geöffnet: {0} ({1} Menüpunkte, {2} Kanäle)", file, data.Menus.Count, data.Memories.Count));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.T("Datei kann nicht geöffnet werden"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private bool Save(bool askName)
        {
            if (busy) return false;
            gridMem.EndEdit(); gridMenu.EndEdit();
            var errors = new List<string>();
            var data = BuildDocument(errors);
            if (errors.Count > 0) { ShowErrors(errors, L.T("Speichern nicht möglich")); return false; }

            string file = currentFile;
            if (askName || file == null)
            {
                using (var dlg = new SaveFileDialog
                {
                    Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = DefaultFolder,
                    FileName = currentFile != null ? Path.GetFileName(currentFile) : RigProfiles.Current.Name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".json"
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                    file = dlg.FileName;
                }
            }
            try
            {
                data.Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
                data.Save(file);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, L.T("Fehler beim Speichern"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            currentFile = file;
            createdText = data.Created;
            sourceText = "Datei";
            dirty = false;
            AcceptAsBaseline();
            UpdateUi();
            Log(L.T("Gespeichert: ") + file);
            return true;
        }

        private void ExportCsv()
        {
            var errors = new List<string>();
            var data = BuildDocument(errors);
            using (var dlg = new SaveFileDialog
            {
                Filter = L.T("CSV für Excel (*.csv)|*.csv"), InitialDirectory = DefaultFolder,
                FileName = currentFile != null ? Path.GetFileNameWithoutExtension(currentFile) + ".csv" : "FT-991A_Kanalliste.csv"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                data.SaveMemoriesCsv(dlg.FileName);
                Log(L.T("Kanalliste exportiert: ") + dlg.FileName);
            }
        }

        private void ShowErrors(List<string> errors, string title)
        {
            MessageBox.Show(this, L.T("Bitte zuerst die rot markierten Einträge korrigieren:\n\n") +
                string.Join("\n", errors.Take(15)) + (errors.Count > 15 ? "\n…" : ""), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static string DefaultFolder
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FT991A-Backup");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        // ================================================================ Funkgerät

        /// <summary>Icom/Kenwood: Sicherung über den Übertragungsweg der laufenden Sitzung.</summary>
        private IRigBackup RigBackupFor(Ft991a radio)
        {
            var b = RigProfiles.Current.CreateBackup(radio.Transport, Log, () => radio.CancelRequested);
            if (b == null) throw new InvalidOperationException(L.F("Keine Sicherung möglich – {0} ist nicht verbunden.", RigProfiles.Current.Name));
            return b;
        }

        /// <summary>
        /// Icom: aus dem Gerät lesen und direkt als Datei speichern. Die Tabellen „Speicher“/„Menüs“ zeigen das Format
        /// des FT-991A; Icom-Kanäle dort zu bearbeiten ist noch nicht umgesetzt.
        /// </summary>
        private void ReadFromIcom()
        {
            bool menus, mems;
            if (!AskAreas(L.T("Aus Gerät lesen"), RigProfiles.Brand(L.T("Was soll aus dem FT-991A gelesen werden?\nDauer: etwa 1–2 Minuten.")),
                          "Lesen", out menus, out mems)) return;
            BackupData result = null;
            RunRadio("Lesen", radio => { result = RigBackupFor(radio).Backup(menus, mems, SetProgress); }, () =>
            {
                if (result == null) return;
                using (var dlg = new SaveFileDialog
                {
                    Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = DefaultFolder,
                    FileName = RigProfiles.Current.Name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".json"
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) { Log(L.T("Sicherung nicht gespeichert.")); return; }
                    result.Save(dlg.FileName);
                    Log(L.F("Sicherung gespeichert: {0} ({1} Menüpunkte, {2} Kanäle)", dlg.FileName, result.Menus.Count, result.Memories.Count));
                }
            });
        }

        /// <summary>Icom: Sicherungsdatei auswählen und ins Gerät zurückspielen (vorher automatische Sicherung).</summary>
        private void WriteToIcom()
        {
            BackupData data;
            using (var dlg = new OpenFileDialog { Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = DefaultFolder })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { data = BackupData.Load(dlg.FileName); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("Datei kann nicht geöffnet werden"), MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            }
            if (data.RadioId != RigProfiles.Current.Id)
            {
                MessageBox.Show(this, L.F("Die Datei ist eine Sicherung von „{0}“, gewählt ist {1}.", data.RadioId, RigProfiles.Current.Name), L.T("Anderes Gerät"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            bool menus, mems;
            if (!AskAreas(L.T("Ins Gerät schreiben"),
                    RigProfiles.Brand(L.T("Was soll in den FT-991A geschrieben werden?\n\nVorher wird der aktuelle Gerätezustand automatisch gesichert (Dokumente\\FT991A-Backup\\Automatisch). Geschrieben werden nur Werte, die sich im Gerät unterscheiden.")),
                    "Schreiben", out menus, out mems, data.Menus.Count, data.Memories.Count)) return;
            RunRadio("Schreiben", radio =>
            {
                var ib = RigBackupFor(radio);
                Log(L.T("Sichere aktuellen Gerätezustand vorab …"));
                var before = ib.Backup(menus, mems, SetProgress);
                string dir = Path.Combine(DefaultFolder, "Automatisch");
                Directory.CreateDirectory(dir);
                string safety = Path.Combine(dir, "vor-Schreiben_" + RigProfiles.Current.Name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".json");
                before.Save(safety);
                Log(L.T("Vorab-Sicherung gespeichert: ") + safety);
                if (menus)
                {
                    var rm = ib.RestoreMenus(data, null, SetProgress);
                    Log(L.F("Menüs: {0} geschrieben, {1} unverändert, {2} übersprungen, {3} Fehler", rm.Written, rm.Unchanged, rm.Skipped, rm.Failed));
                }
                if (mems)
                {
                    var rs = ib.RestoreMemories(data, SetProgress);
                    Log(L.F("Kanäle: {0} geschrieben, {1} unverändert, {2} Fehler", rs.Written, rs.Unchanged, rs.Failed));
                }
            });
        }

        private void ReadFromRadio()
        {
            if (busy) return;
            if (RigProfiles.Current.Protocol != RigProtocol.YaesuCat) { ReadFromIcom(); return; }
            if (!ConfirmDiscard()) return;
            bool menus, mems;
            if (!AskAreas(L.T("Aus Gerät lesen"), L.T("Was soll aus dem FT-991A gelesen werden?\nDauer: etwa 1–2 Minuten."),
                          "Lesen", out menus, out mems)) return;
            BackupData result = null;
            RunRadio("Lesen", radio => { result = radio.Backup(menus, mems, SetProgress); }, () =>
            {
                if (result == null) return;
                if (!menus || !mems)
                {
                    var keep = BuildDocument(new List<string>());
                    if (!menus) result.Menus = keep.Menus;
                    if (!mems) result.Memories = keep.Memories;
                }
                LoadDocument(result, "Gerät", null);
                dirty = true;
                UpdateUi();
                Log(L.T("Daten aus dem Gerät übernommen. Mit „Speichern“ als Datei sichern."));
            });
        }

        private void WriteToRadio()
        {
            if (busy) return;
            if (RigProfiles.Current.Protocol != RigProtocol.YaesuCat) { WriteToIcom(); return; }
            gridMem.EndEdit(); gridMenu.EndEdit();
            var errors = new List<string>();
            var data = BuildDocument(errors);
            if (errors.Count > 0) { ShowErrors(errors, L.T("Schreiben nicht möglich")); return; }
            if (data.Menus.Count == 0 && data.Memories.Count == 0) { MessageBox.Show(this, L.T("Es sind keine Daten geladen.")); return; }

            bool menus, mems;
            if (!AskAreas(L.T("Ins Gerät schreiben"),
                    L.T("Was soll in den FT-991A geschrieben werden?\n\nVorher wird der aktuelle Gerätezustand automatisch gesichert (Dokumente\\FT991A-Backup\\Automatisch). Geschrieben werden nur Werte, die sich im Gerät unterscheiden."),
                    "Schreiben", out menus, out mems, data.Menus.Count, data.Memories.Count)) return;

            int cleared = gridMem.Rows.Cast<DataGridViewRow>().Count(r =>
            {
                string er; return ReadMemRow(r, out er) == null && ((MemRowInfo)r.Tag).BaseRaw != null;
            });
            if (mems && cleared > 0)
                Log(L.F("Hinweis: {0} geleerte Kanäle können über CAT nicht gelöscht werden – bitte am Gerät löschen.", cleared));

            RunRadio("Schreiben", radio =>
            {
                if (radio.RadioId != Ft991a.Ft991aId)
                {
                    bool go = (bool)Invoke(new Func<bool>(() => MessageBox.Show(this,
                        L.F("Das verbundene Gerät meldet ID {0} (FT-991A = 0670). Trotzdem schreiben?", radio.RadioId),
                        L.T("Anderes Gerät"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes));
                    if (!go) throw new OperationCanceledException(L.T("Abgebrochen."));
                }
                Log(L.T("Sichere aktuellen Gerätezustand vorab …"));
                var before = radio.Backup(menus, mems, SetProgress);
                string dir = Path.Combine(DefaultFolder, "Automatisch");
                Directory.CreateDirectory(dir);
                string safety = Path.Combine(dir, "vor-Schreiben_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".json");
                before.Save(safety);
                Log(L.T("Vorab-Sicherung gespeichert: ") + safety);

                if (menus)
                {
                    var r = radio.RestoreMenus(data, Ft991a.DefaultSkipMenus, SetProgress);
                    Log(string.Format(L.T("Menüs: {0} geschrieben, {1} unverändert, {2} übersprungen, {3} Fehler"), r.Written, r.Unchanged, r.Skipped, r.Failed));
                }
                if (mems)
                {
                    var r = radio.RestoreMemories(data, SetProgress);
                    Log(string.Format(L.T("Kanäle: {0} geschrieben, {1} unverändert, {2} Fehler"), r.Written, r.Unchanged, r.Failed));
                }
                Log(L.T("Tipp: Funkgerät einmal aus- und einschalten, damit alles sicher übernommen ist."));
            }, null);
        }

        private bool AskAreas(string title, string text, string okText, out bool menus, out bool mems, int menuCount = -1, int memCount = -1)
        {
            menus = mems = false;
            var t = Theme.Current;
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(480, 240), Font = Font, ShowInTaskbar = false,
                BackColor = t.Surface, ForeColor = t.Text
            })
            {
                var lbl = new Label { Text = text, Location = new Point(20, 18), Size = new Size(440, 84) };
                var c1 = new CheckBox { Text = L.T("Menü-Einstellungen") + (menuCount >= 0 ? " (" + menuCount + ")" : ""), Checked = menuCount != 0, Enabled = menuCount != 0, Location = new Point(24, 108), AutoSize = true, FlatStyle = FlatStyle.Flat };
                var c2 = new CheckBox { Text = L.T("Speicherkanäle") + (memCount >= 0 ? " (" + memCount + ")" : ""), Checked = memCount != 0, Enabled = memCount != 0, Location = new Point(24, 138), AutoSize = true, FlatStyle = FlatStyle.Flat };
                foreach (var c in new[] { c1, c2 }) { c.FlatAppearance.BorderColor = t.Border; c.FlatAppearance.CheckedBackColor = t.Accent; }
                var ok = new ModernButton(L.T(okText), okText == "Schreiben" ? ButtonKind.Warn : ButtonKind.Primary) { DialogResult = DialogResult.OK };
                var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
                cancel.Location = new Point(f.ClientSize.Width - cancel.Width - 20, 188);
                ok.Location = new Point(cancel.Left - ok.Width - 10, 188);
                f.Controls.AddRange(new Control[] { lbl, c1, c2, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                f.HandleCreated += (s, e) => Theme.ApplyTitleBar(f, t.IsDark);
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                menus = c1.Checked; mems = c2.Checked;
                return menus || mems;
            }
        }

        /// <summary>Baudraten des aktiven Geräts (FT-991A: 4800, 9600, 19200, 38400).</summary>
        private static int[] Bauds { get { return RigProfiles.Current.Bauds.Select(int.Parse).ToArray(); } }

        /// <summary>Öffnet den Port; antwortet das Gerät nicht, werden die anderen Baudraten probiert.</summary>
        /// <summary>Gerät antwortet auf keiner Baudrate – meist ausgeschaltet.</summary>
        private sealed class RadioSilentException : IOException { public RadioSilentException(string m) : base(m) { } }

        /// <param name="keepOpenIfSilent">Live-Betrieb: Antwortet das Gerät nicht (ausgeschaltet), den Port trotzdem mit der
        /// gewählten Baudrate öffnen, damit es sich über ⏻ einschalten lässt.</param>
        private ICatTransport OpenWithAutoBaud(string port, int baud, StopBits stop, out int used, bool keepOpenIfSilent = false)
        {
            var order = new List<int> { baud };
            order.AddRange(Bauds.Where(b => b != baud));
            foreach (int b in order)
            {
                ICatTransport t = RigProfiles.Current.OpenSerial(port, b, stop); // FT-991A: SerialCatTransport wie bisher
                t.DiscardInput();
                t.Send("ID;");
                string a = t.ReadAnswer(700);
                if (a != null && a.StartsWith("ID")) { used = b; return t; }
                t.Dispose();
                if (b == baud) Log(L.T("Keine Antwort mit ") + b + L.T(" Baud – probiere andere Baudraten …"));
            }
            if (keepOpenIfSilent) { used = baud; return new SerialCatTransport(port, baud, stop); }
            throw new RadioSilentException(L.F("Das Funkgerät antwortet auf {0} mit keiner Baudrate. Ist es eingeschaltet und per USB verbunden?", port));
        }

        // ================================================================ Update

        private readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer { Interval = 15 * 60 * 1000 };
        private ReleaseInfo announceWhenIdle;
        private string announcedTag = "";

        /// <summary>Neue Version gefunden (beim Start oder bei laufendem Programm): Knopf zeigen und einmal je Version das Update-Fenster öffnen.
        /// Läuft gerade ein Gerätevorgang oder ist das Fenster nicht im Vordergrund, erscheint das Fenster später.</summary>
        private void OnUpdateFound(ReleaseInfo r)
        {
            pendingUpdate = r;
            btnUpdate.Text = L.T("⬆  Update ") + r.Display; btnUpdate.Visible = true;
            if (r.Tag == announcedTag) return;
            announcedTag = r.Tag;
            Log(L.F("Neue Version {0} verfügbar – Knopf „Update“ oben rechts.", r.Display));
            if (busy || !ContainsFocus || OwnedForms.Length > 0) { announceWhenIdle = r; updateTimer.Interval = 60 * 1000; return; }
            ShowUpdate(r);
        }

        private void ShowUpdate(ReleaseInfo r)
        {
            updateTimer.Interval = 15 * 60 * 1000;
            pendingUpdate = r;
            btnUpdate.Text = L.T("⬆  Update ") + r.Display; btnUpdate.Visible = true;
            DialogResult res;
            using (var d = new UpdateDialog(r)) res = d.ShowDialog(this);
            if (res == DialogResult.Ignore) { Updater.Skip(r); btnUpdate.Visible = false; return; }
            if (res != DialogResult.Yes) return;
            if (!ConfirmDiscard()) return;
            Log(L.F("Lade Update {0} herunter …", r.Display));
            SetBusy(true);
            Task.Factory.StartNew(() =>
            {
                try
                {
                    bool quit = Updater.DownloadAndRun(this, r, pct => SetProgress(pct, 100));
                    BeginInvoke(new Action(() =>
                    {
                        SetBusy(false);
                        if (quit) { Log(L.T("Setup gestartet – das Programm wird beendet und danach neu gestartet.")); dirty = false; if (live != null) live.Stop(); Close(); }
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke(new Action(() => { SetBusy(false); Log(L.T("Update fehlgeschlagen: ") + ex.Message); MessageBox.Show(this, ex.Message, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning); }));
                }
            });
        }

        // ================================================================ Live-Betrieb

        private void StartLive()
        {
            if (busy || (live != null && live.Running)) return;
            var pi = cbPort.SelectedItem as PortItem;
            bool simulate = chkSim.Checked;
            if (!simulate && pi == null)
            {
                Log(RigProfiles.Current.Protocol == RigProtocol.YaesuCat ? L.T("Live-Betrieb: kein COM-Port gefunden – ist der FT-991A per USB angeschlossen und eingeschaltet?")
                    : L.F("Live-Betrieb: kein COM-Port gefunden – ist das {0} per USB angeschlossen und eingeschaltet?", RigProfiles.Current.Name));
                return;
            }
            string port = pi == null ? null : pi.Name;
            int baud = int.Parse((string)cbBaud.SelectedItem ?? "4800");
            var stop = (string)cbStop.SelectedItem == "2" ? StopBits.Two : StopBits.One;
            live = new LiveController(() =>
            {
                if (simulate) return SimTransport();
                int used;
                var t = OpenWithAutoBaud(port, baud, stop, out used, true);
                if (used != baud) BeginInvoke(new Action(() => { cbBaud.SelectedIndex = cbBaud.Items.IndexOf(used.ToString()); SaveSettings(); }));
                liveConnText = RigProfiles.Current.LiveText + port + "  ·  " + used + L.T(" Bd");
                BeginInvoke(new Action(() => SetConn(true, liveConnText)));
                return t;
            }, Log);
            live.StatusChanged += st => { if (!IsDisposed) BeginInvoke(new Action(() => { ShowRadioStatus(st); livePage.ShowStatus(st); rig.OnStatus(st); tuning.ShowStatus(st); filter.ShowStatus(st); meter.SetValues(true, st.SMeter, st.PoRaw, st.SwrRaw, st.AlcRaw, st.FrequencyHz); meterBars.SetValues(true, st.PoRaw, st.SwrRaw, st.AlcRaw); })); };
            live.ValueChanged += (k, v) => { if (!IsDisposed) BeginInvoke(new Action(() => { livePage.ShowValue(k, v); LiveFuncStrip.Publish(k, v); meter.SetGain(k, v); })); };
            live.StateChanged += (ok, text) => { if (!IsDisposed) BeginInvoke(new Action(() =>
            {
                livePage.SetLive(ok, ok ? null : (text == "pausiert" ? null : L.T("Live-Betrieb: ") + L.T(text)));
                LiveFuncStrip.SetConnected(ok);
                if (!ok && text != "pausiert") SetConn(false, L.T(text));
                if (ok && lastConnOk == false) SetConn(true, simulate ? L.T("Simulation live") : liveConnText ?? RigProfiles.Brand("FT-991A live"));
                UpdatePowerButton();
                if (!ok) { meter.SetValues(false, -1, -1, -1); meterBars.SetValues(false, -1, -1, -1); }
                if (simulate && ok) SetConn(true, L.T("Simulation live"));
            })); };
            live.PowerChanged += on => { if (!IsDisposed) BeginInvoke(new Action(UpdatePowerButton)); };
            livePage.Controller = live;
            live.Start();
            UpdatePowerButton();
            if (!waterfall.UserOff) waterfall.Start();
        }

        private void StopLive()
        {
            if (live == null) return;
            live.Stop();
            livePage.SetLive(false, null);
            LiveFuncStrip.SetConnected(false);
            display.SetStatus(null, "");
            tuning.ShowStatus(null);
            filter.ShowStatus(null);
            meter.SetValues(false, -1, -1, -1);
            meterBars.SetValues(false, -1, -1, -1);
            waterfall.Stop();
            UpdatePowerButton();
            Log(L.T("Live-Betrieb pausiert – der COM-Port ist frei (z. B. für WSJT-X)."));
        }

        private void ShowConnectionDialog()
        {
            var t = Theme.Current;
            using (var f = new Form
            {
                Text = RigProfiles.Brand(L.T("Verbindung zum FT-991A")), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(820, 150), BackColor = t.Surface, ForeColor = t.Text, Font = Font,
                ShowInTaskbar = false
            })
            {
                f.HandleCreated += (s, e) => Theme.ApplyTitleBar(f, t.IsDark);
                var hint = new Label
                {
                    Dock = DockStyle.Top, Height = 50, Padding = new Padding(20, 14, 20, 0), ForeColor = t.Muted,
                    Text = L.T("Der „Enhanced COM Port“ und die Baudrate werden automatisch erkannt. Hier nur eingreifen, wenn das nicht klappt.")
                };
                var close = new ModernButton(L.T("Schließen"), ButtonKind.Primary);
                var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 8, 16, 8), BackColor = t.Surface };
                bottom.Controls.Add(close);
                close.Click += (s, e) => f.Close();
                connBar.Dock = DockStyle.Top;
                f.Controls.Add(connBar);
                f.Controls.Add(hint);
                f.Controls.Add(bottom);
                // so breit, dass „Verbindung prüfen“ ganz sichtbar ist (abhängig von Sprache und Bildschirmskalierung)
                f.ClientSize = new Size(Math.Max(f.ClientSize.Width, connBar.GetPreferredSize(Size.Empty).Width + 24), f.ClientSize.Height);
                f.FormClosing += (s, e) => f.Controls.Remove(connBar); // Steuerelemente nicht mit dem Dialog entsorgen
                f.ShowDialog(this);
            }
        }

        /// <summary>⏻-Knopf: sichtbar, solange der Live-Betrieb läuft; Beschriftung je nach Gerätezustand.</summary>
        private void UpdatePowerButton()
        {
            bool running = live != null && live.Running;
            bool on = running && live.RadioOn != false;
            btnPower.Visible = running;
            btnPower.Tag = on ? Theme.Current.Success : Theme.Current.Muted;
            btnPower.Invalidate();
            powerTip.SetToolTip(btnPower, on ? RigProfiles.Brand(L.T("FT-991A ausschalten")) : RigProfiles.Brand(L.T("FT-991A einschalten")));
            PlaceHeader();
        }

        private void TogglePower()
        {
            if (live == null || !live.Running) return;
            if (live.RadioOn == false)
            {
                Log(RigProfiles.Brand(L.T("FT-991A wird eingeschaltet – das dauert einige Sekunden …")));
                live.RequestPowerOn();
                return;
            }
            if (MessageBox.Show(this, RigProfiles.Brand(L.T("FT-991A jetzt ausschalten?")), L.T("Ausschalten"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                live.RequestPowerOff();
        }

        private void RunRadio(string title, Action<Ft991a> work, Action onSuccessUi = null, bool quiet = false)
        {
            if (busy) return;
            if (live != null && live.Running)
            {
                // Port für den Vorgang freigeben, danach Live-Betrieb fortsetzen
                live.Stop();
                var after = onSuccessUi;
                onSuccessUi = () => { if (after != null) after(); StartLive(); };
            }
            SaveSettings();
            var pi = cbPort.SelectedItem as PortItem;
            string port = pi == null ? null : pi.Name;
            bool simulate = chkSim.Checked;
            if (!simulate && string.IsNullOrEmpty(port))
            {
                MessageBox.Show(this, RigProfiles.Brand(L.T("Kein COM-Port gefunden. Ist der FT-991A per USB angeschlossen und eingeschaltet? (Oder „Simulation“ einschalten.)")));
                return;
            }
            if (!simulate && pi.IsStandard &&
                MessageBox.Show(this, L.F("{0} ist der „Standard COM Port“ (PTT/Tastung) – CAT läuft über den „Enhanced COM Port“.\nTrotzdem verwenden?", port),
                    L.T("Falscher Port?"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            int baud = int.Parse((string)cbBaud.SelectedItem);
            var stop = (string)cbStop.SelectedItem == "2" ? StopBits.Two : StopBits.One;

            SetBusy(true);
            if (!quiet) Log("── " + L.T(title) + (simulate ? L.T(" (Simulation)") : L.T(" über ") + port + ", " + baud + L.T(" Baud")) + " ──");
            Task.Factory.StartNew(() =>
            {
                bool ok = false, silent = false;
                try
                {
                    ICatTransport t;
                    int used = baud;
                    if (simulate) t = SimTransport();
                    else t = OpenWithAutoBaud(port, baud, stop, out used);
                    if (used != baud)
                    {
                        Log(L.F("Baudrate automatisch erkannt: {0} (entspricht Menü 031 CAT RATE).", used));
                        BeginInvoke(new Action(() => { cbBaud.SelectedIndex = cbBaud.Items.IndexOf(used.ToString()); SaveSettings(); }));
                    }
                    using (var radio = new Ft991a(t, Log))
                    {
                        current = radio;
                        radio.Connect();
                        string id = radio.RadioId;
                        var rp = RigProfiles.Current;
                        BeginInvoke(new Action(() => SetConn(rp.IsExpectedId(id), rp.ConnectedText(id) +
                            (simulate ? L.T(" (Simulation)") : "  ·  " + port + "  ·  " + used + " Bd"))));
                        work(radio);
                        try { var st = radio.ReadStatus(); BeginInvoke(new Action(() => ShowRadioStatus(st))); } catch { }
                    }
                    ok = true;
                    if (!quiet) Log(L.F("{0} abgeschlossen.", L.T(title)));
                }
                catch (OperationCanceledException ex) { Log(ex.Message); }
                catch (RadioSilentException ex)
                {
                    Log(L.T("FEHLER: ") + ex.Message);
                    BeginInvoke(new Action(() => SetConn(false, L.T("Gerät aus"))));
                    // Verbindungsprüfung: Live-Betrieb trotzdem starten, damit sich das Gerät mit ⏻ einschalten lässt
                    silent = title == "Verbindungsprüfung" && !simulate;
                }
                catch (UnauthorizedAccessException)
                {
                    Log(L.F("FEHLER: {0} ist belegt – läuft noch ein anderes CAT-Programm (WSJT-X, Log, ADMS)?", port));
                    BeginInvoke(new Action(() => SetConn(false, port + L.T(" belegt"))));
                }
                catch (Exception ex)
                {
                    Log(L.T("FEHLER: ") + ex.Message);
                    BeginInvoke(new Action(() => SetConn(false, L.T("keine Verbindung"))));
                }
                finally
                {
                    current = null;
                    BeginInvoke(new Action(() =>
                    {
                        SetBusy(false);
                        if ((ok || silent) && onSuccessUi != null) onSuccessUi();
                    }));
                }
            });
        }

        // ================================================================ UI-Hilfen

        public static bool NoAutoConnect;
        public void SelectTab(int i) { ShowPage(i); }
        public void ForceClose() { dirty = false; Close(); }

        /// <summary>Nur für Entwickler-Schnappschüsse: ein paar Änderungen vornehmen.</summary>
        public void DemoEdit()
        {
            gridMem.Rows[5].Cells[cFreq.Index].Value = "433,500";
            gridMem.Rows[5].Cells[cName.Index].Value = "Neu";
            gridMem.Rows[1].Cells[cName.Index].Value = "DB0XYZ Rel";
            gridMem.Rows[2].Cells[cFreq.Index].Value = "abc";
            var r = gridMenu.Rows[11];
            r.Cells[mValue.Index].Value = new string('1', Convert.ToString(r.Cells[mValue.Index].Value).Length);
        }

        public void SetThemeForSnapshot(string name) { themeName = name; Theme.Current = Theme.ByName(name, displayColor); ApplyTheme(); }
        public void DemoLive()
        {
            foreach (var f in LiveFuncs.All) if (f.SimDefault != null) livePage.ShowValue(f.Key, f.SimDefault);
            livePage.ShowValue("PWR", "050");
            livePage.SetLive(true, null);
            livePage.ShowStatus(new RadioStatus { Valid = true, Channel = "010", State = '1' });
            SetConn(true, "FT-991A live  ·  COM4  ·  4800 Bd");
            ShowRadioStatus(new RadioStatus { Valid = true, Channel = "010", FrequencyHz = 145600000, Mode = '4', State = '1', SMeter = 120, PowerW = 50 });
            meter.SetValues(true, 150, 0, -1, -1, 145600000);
            meterBars.SetValues(true, 0, -1, -1);
            waterfall.Demo();
            scope.Demo();
            dxPage.DemoSpots();
            kwPage.Demo();
            beaconPage.Demo();
            digitalPage.Demo();
            receiverBar.Demo();
            tuning.Demo(145600000, "FM");
            filter.Demo();
            var st = new RadioStatus { Valid = true, Channel = "000", FrequencyHz = 7012500, Mode = '3', State = '0', SMeter = 90 };
            rig.OnStatus(st);
        }

        public void DemoStatus() { ShowRadioStatus(new RadioStatus { Valid = true, Channel = "010", FrequencyHz = 145600000, Mode = '4', State = '1' }); }

        private void SetBusy(bool b)
        {
            busy = b;
            foreach (var btn in new Control[] { btnOpen, btnSave, btnSaveAs, btnRead, btnWrite, btnCsv, btnRefresh, btnTest, chkSim }) btn.Enabled = !b;
            cbPort.Enabled = cbBaud.Enabled = cbStop.Enabled = !b && !chkSim.Checked;
            cbRig.Enabled = txtCiv.Enabled = !b;
            btnCancel.Visible = b;
            gridMem.ReadOnly = gridMenu.ReadOnly = b;
            if (!b)
            {
                cCh.ReadOnly = mNr.ReadOnly = mName.ReadOnly = mOrig.ReadOnly = true;
                mMeaning.ReadOnly = mRange.ReadOnly = true;
                foreach (DataGridViewRow r in gridMenu.Rows)
                    if (Ft991a.DefaultSkipMenus.Contains(((MenuRowInfo)r.Tag).Key)) r.Cells[mValue.Index].ReadOnly = true;
            }
            progress.Value = 0;
            if (!b) UpdateUi();
        }

        private void SetProgress(int done, int total)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() => { progress.Maximum = total; progress.Value = done; }));
        }

        private void Log(string text)
        {
            if (IsDisposed) return;
            string line = DateTime.Now.ToString("HH:mm:ss") + "   " + text;
            Action a = () =>
            {
                txtLog.AppendText(line + Environment.NewLine);
                if (busy) lblStatus.Text = text.Trim();
            };
            if (InvokeRequired) BeginInvoke(a); else a();
        }

        private void UpdateUi()
        {
            int memChanged = gridMem.Rows.Cast<DataGridViewRow>().Count(r => r.DefaultCellStyle.BackColor != Color.Empty);
            int menuChanged = gridMenu.Rows.Cast<DataGridViewRow>().Count(r => r.DefaultCellStyle.BackColor != Color.Empty);
            int used = gridMem.Rows.Cast<DataGridViewRow>().Count(r => Convert.ToString(r.Cells[cFreq.Index].Value).Length > 0);

            string where = currentFile != null ? Path.GetFileName(currentFile) : sourceText == "Gerät" ? L.T("aus dem Gerät gelesen (noch nicht gespeichert)") : L.T("neu");
            if (!busy)
                lblStatus.Text = gridMenu.Rows.Count == 0 && used == 0 ? L.T("Keine Daten geladen – „Aus Gerät lesen“ oder „Öffnen“")
                    : where + "   ·   " + L.F("{0} belegte Kanäle", used) + "   ·   " + L.F("{0} Menüpunkte", gridMenu.Rows.Count);
            lblChanges.Text = memChanged + menuChanged > 0 ? L.F("● Geändert: {0} Kanäle, {1} Menüpunkte", memChanged, menuChanged) : "";
            tabMem.Text = L.T("Speicherkanäle  ") + used + (memChanged > 0 ? "  •" : "");
            tabMenu.Text = L.T("Menü-Einstellungen  ") + gridMenu.Rows.Count + (menuChanged > 0 ? "  •" : "");
            Text = AppInfo.Name + " " + AppInfo.Version + " – " + where + (dirty ? " *" : "");
        }

        private static string FormatMHz(long hz)
        {
            // immer 4 Nachkommastellen (100 Hz), damit die Kommas untereinander stehen; feinere Werte (z. B. 145,60625) vollständig,
            // weil der Zelltext beim Speichern wieder gelesen wird und nichts gerundet werden darf
            return (hz / 1e6).ToString(hz % 100 == 0 ? "0.0000" : "0.0000##", CultureInfo.GetCultureInfo("de-DE"));
        }

        private static bool TryParseMHz(string text, out long hz)
        {
            hz = 0;
            decimal mhz;
            string t = text.Replace(" ", "").Replace("MHz", "").Replace("mhz", "").Replace(',', '.');
            if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out mhz)) return false;
            hz = (long)Math.Round(mhz * 1000000m);
            return true;
        }

        /// <summary>Portliste neu einlesen; den „Enhanced COM Port“ des FT-991A automatisch wählen.</summary>
        private void RefreshPorts(bool preferEnhanced, string preferred = null)
        {
            var old = cbPort.SelectedItem as PortItem;
            string keep = preferred ?? (old != null ? old.Name : null);
            var ports = PortFinder.Find();
            cbPort.Items.Clear();
            foreach (var p in ports) cbPort.Items.Add(p);
            if (cbPort.Items.Count == 0) { SetConn(false, L.T("kein COM-Port gefunden")); return; }

            var enhanced = ports.FirstOrDefault(p => p.IsEnhanced);
            PortItem pick = null;
            if (preferEnhanced && enhanced != null && RigProfiles.Current.PrefersEnhancedPort) pick = enhanced;
            if (pick == null && keep != null) pick = ports.FirstOrDefault(p => p.Name == keep);
            if (pick == null) pick = ports[0];
            cbPort.SelectedItem = pick;
            if (enhanced != null && (old == null || old.Name != enhanced.Name) && pick == enhanced)
                Log(L.T("FT-991A CAT-Port automatisch erkannt: ") + enhanced.Name + " (" + enhanced.Description + ")");
        }

        // ================================================================ Einstellungen merken

        internal static string SettingsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup", "settings.txt"); }
        }

        private void ReadSettingsTheme()
        {
            try
            {
                if (!File.Exists(SettingsFile)) return;
                var lines = File.ReadAllLines(SettingsFile);
                themeName = "radio";
                if (lines.Length >= 5) int.TryParse(lines[4], out displayColor);
                int ms; if (lines.Length >= 7 && int.TryParse(lines[6], out ms)) meter.MeterStyle = ms;
                waterfall.UserOff = lines.Length >= 8 && lines[7] == "1";
                int sm; if (lines.Length >= 9 && int.TryParse(lines[8], out sm)) scope.Mode = sm;
                int tb; if (lines.Length >= 10 && int.TryParse(lines[9], out tb)) scope.TimeBase = tb;
                if (lines.Length >= 6 && lines[5].Length > 0)
                {
                    livePage.Favorites = lines[5].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(k => LiveFuncs.ByKey(k) != null).ToList();
                    livePage.BuildFavorites();
                }
            }
            catch { }
        }

        private void LoadSettings()
        {
            string port = null, baud = "4800", stop = "1";
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var lines = File.ReadAllLines(SettingsFile);
                    if (lines.Length >= 3) { port = lines[0]; baud = lines[1]; stop = lines[2]; }
                }
            }
            catch { }
            RefreshPorts(true, port);
            cbBaud.SelectedIndex = Math.Max(0, cbBaud.Items.IndexOf(baud));
            cbStop.SelectedIndex = Math.Max(0, cbStop.Items.IndexOf(stop));
            Theme.ApplyScrollbars(gridMem, Theme.Current.IsDark);
            Theme.ApplyScrollbars(gridMenu, Theme.Current.IsDark);
            Theme.ApplyScrollbars(txtLog, Theme.Current.IsDark);
        }

        private void SaveSettings()
        {
            try
            {
                var p = cbPort.SelectedItem as PortItem;
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                File.WriteAllLines(SettingsFile, new[]
                {
                    p != null ? p.Name : "", (string)cbBaud.SelectedItem ?? "4800", (string)cbStop.SelectedItem ?? "1",
                    themeName, displayColor.ToString(), string.Join(",", livePage.Favorites), meter.MeterStyle.ToString(), waterfall.UserOff ? "1" : "0", scope.Mode.ToString(), scope.TimeBase.ToString()
                }.Concat(RigProfiles.SettingsLines())); // angehängt: Gerät, CI-V-Adresse (ältere Versionen lesen nur die ersten Zeilen)
            }
            catch { }
        }

        /// <summary>Gerät gewählt: wird gespeichert und gilt nach einem Neustart (Live-Reiter und Funktionen hängen vom Gerät ab).</summary>
        private void OnRigSelected()
        {
            var p = cbRig.SelectedItem as RigProfile;
            if (p == null || p == RigProfiles.Selected) return;
            RigProfiles.Selected = p;
            SaveSettings();
            if (p == RigProfiles.Current) { Log(L.F("Gerät: {0}.", p.Name)); return; }
            Log(L.F("Gerät {0} gewählt – gilt nach einem Neustart des Programms.", p.Name));
            MessageBox.Show(this, L.F("Gerät {0} gewählt – gilt nach einem Neustart des Programms.", p.Name), p.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>CI-V-Adresse übernehmen (hex, z. B. 94 oder A4); leer = Standard des Geräts.</summary>
        private void OnCivAddressEntered()
        {
            var icom = RigProfiles.Current as IcomProfile;
            if (icom == null) return;
            int adr = txtCiv.Text.Trim().Length == 0 ? icom.DefaultAddress : RigProfiles.ParseAddress(txtCiv.Text);
            if (adr < 0)
            {
                Log(L.F("Ungültige CI-V-Adresse „{0}“ – erlaubt sind 01 bis DF (hex), z. B. {1}.", txtCiv.Text, icom.DefaultAddress.ToString("X2")));
                txtCiv.Text = icom.Address.ToString("X2");
                return;
            }
            txtCiv.Text = ((byte)adr).ToString("X2");
            if (adr == icom.Address) return;
            icom.Address = (byte)adr;
            civSim = null;
            SaveSettings();
            Log(L.F("CI-V-Adresse {0}h – gilt ab der nächsten Verbindung.", txtCiv.Text));
        }
    }
}
