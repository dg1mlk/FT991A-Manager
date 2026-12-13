using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Leiste zwischen Kopfbereich und Reitern: Lautstärke (AF), Rauschsperre (SQL), Stumm, ATT, IPO/AMP und DNR – aus jedem Reiter erreichbar.
    /// Werte laufen wie alle Leisten über den LiveController.
    /// </summary>
    public sealed class ReceiverBar : Panel
    {
        private readonly LiveFuncStrip strip = new LiveFuncStrip("AF", "SQL", "ATT", "AMP", "DNR", "DNRL");
        private readonly ModernButton mute = new ModernButton(L.T("Stumm")) { Enabled = false, Margin = new Padding(0, 3, 16, 0), AutoSize = false, Width = 160 };
        private int? audioLevel, previousAudioLevel;

        public ReceiverBar()
        {
            Dock = DockStyle.Top;
            Height = 42;
            Padding = new Padding(20, 0, 20, 2);
            strip.Dock = DockStyle.Left;
            Compact();
            strip.AutoSize = true;
            strip.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            strip.Controls.Add(mute);
            strip.Controls.SetChildIndex(mute, 7); // direkt hinter SQL
            Controls.Add(strip);
            mute.Click += (s, e) => ToggleMute();
            LiveFuncStrip.Published += OnValue;
            LiveFuncStrip.ConnectedChanged += OnConnection;
            Disposed += (s, e) => { LiveFuncStrip.Published -= OnValue; LiveFuncStrip.ConnectedChanged -= OnConnection; };
        }

        /// <summary>Schmaler als die Leisten in den Reitern, damit alles in eine Zeile passt.</summary>
        private void Compact()
        {
            strip.Controls[0].Visible = false; // Beschriftung „Empfänger“
            foreach (Control c in strip.Controls)
            {
                if (c is MiniSlider) c.Width = 80;
                else if (c is ModernButton b && b != mute) b.Width = 90;
            }
        }

        private void OnValue(string key, string value)
        {
            int level;
            if (key != "AF" || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || audioLevel == level) return;
            audioLevel = level;
            if (level > 0) previousAudioLevel = level;
            UpdateMute();
        }

        private void OnConnection(bool connected)
        {
            if (!connected) audioLevel = previousAudioLevel = null;
            UpdateMute();
        }

        /// <summary>Stumm: AF auf 0, nochmal: vorheriger Wert.</summary>
        private void ToggleMute()
        {
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running || audioLevel == null || previousAudioLevel == null) return;
            int level = audioLevel == 0 ? previousAudioLevel.Value : 0;
            c.Set(LiveFuncs.ByKey("AF"), level.ToString(CultureInfo.InvariantCulture));
        }

        private void UpdateMute()
        {
            var c = LiveFuncStrip.Controller();
            mute.Enabled = audioLevel.HasValue && previousAudioLevel.HasValue && c != null && c.Running;
            mute.Text = audioLevel == 0 ? L.T("Ton wieder einschalten") : L.T("Stumm");
            mute.Kind = audioLevel == 0 ? ButtonKind.Primary : ButtonKind.Normal;
            mute.Invalidate();
        }

        public void ApplyTheme(Color back)
        {
            strip.ApplyTheme();
            BackColor = strip.BackColor = back;
            foreach (Control c in strip.Controls) if (!(c is ModernButton)) c.BackColor = back;
        }

        /// <summary>Für Bildschirmfotos: Beispielwerte zeigen.</summary>
        public void Demo()
        {
            strip.Demo();
            mute.Enabled = true;
        }
    }
}
