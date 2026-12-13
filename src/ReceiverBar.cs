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
        private readonly LiveFuncStrip strip = new LiveFuncStrip("AF", "SQL", "ATT", "AMP", "NAR", "WIDTH", "NOTCH", "DNF", "DNR", "DNRL", "NB", "NBL");
        // durchgestrichener Lautsprecher (Windows-Symbolschrift Segoe MDL2 Assets, U+E74F); blau = stumm
        private readonly ModernButton mute = new ModernButton("\uE74F") { Enabled = false, Margin = new Padding(0, 3, 12, 0), AutoSize = false, Font = new Font("Segoe MDL2 Assets", 11f) };
        private readonly ToolTip tip = new ToolTip();
        private int? audioLevel, previousAudioLevel;

        public ReceiverBar()
        {
            Dock = DockStyle.Top;
            Height = 42;
            Padding = new Padding(20, 0, 20, 2);
            strip.Dock = DockStyle.Top;
            strip.AutoSize = false;
            strip.WrapContents = true; // zu schmales Fenster: zweite Zeile statt abgeschnittener Knöpfe
            strip.Controls.Add(mute);
            // Stumm direkt hinter SQL (Beschriftung, Regler, Wert von AF und SQL = Index 1–6)
            strip.Controls.SetChildIndex(mute, 7);
            Compact();
            Controls.Add(strip);
            mute.Click += (s, e) => ToggleMute();
            tip.SetToolTip(mute, L.T("Stumm"));
            mute.AccessibleName = L.T("Stumm");
            LiveFuncStrip.Published += OnValue;
            LiveFuncStrip.ConnectedChanged += OnConnection;
            Disposed += (s, e) => { LiveFuncStrip.Published -= OnValue; LiveFuncStrip.ConnectedChanged -= OnConnection; };
            Resize += (s, e) => FitHeight();
            strip.Layout += (s, e) => FitHeight();
        }

        /// <summary>So schmal wie möglich: kurze Beschriftungen, Knöpfe nur so breit wie ihr Text, kurze Regler.</summary>
        private void Compact()
        {
            strip.Controls[0].Visible = false; // Beschriftung „Empfänger“
            foreach (Control c in strip.Controls)
            {
                if (c is MiniSlider) { c.Width = 56; c.Margin = new Padding(0, 9, 2, 0); }
                else if (c is ModernButton b)
                {
                    // breitester möglicher Text (IPO/AMP: „AMP2“)
                    string widest = b.Text.StartsWith("IPO") ? "AMP2" : b.Text;
                    b.Width = TextRenderer.MeasureText(widest, b.Font).Width + 14;
                    if (b != mute) b.Margin = new Padding(0, 3, 4, 0);
                }
                else if (c is Label l && "muted".Equals(l.Tag))
                {
                    l.Text = Short(l.Text);
                    l.Margin = new Padding(8, 10, 4, 0);
                }
                else if (c is Label v) { v.AutoSize = false; v.Width = strip.WidestValueWidth(v) + 2; v.Margin = new Padding(0, 10, 6, 0); } // feste Breite: Leiste springt nicht, wenn der Wert kürzer wird (z. B. Stumm 32 % → 0 %)
            }
        }

        private static string Short(string caption)
        {
            switch (caption)
            {
                case "AF GAIN": return "AF";
                case "WIDTH": return "BW";
                default: return caption.Replace("-Stufe", "").Replace(" Level", "").Replace(" level", "");
            }
        }

        private void FitHeight()
        {
            int w = ClientSize.Width - Padding.Horizontal;
            if (w <= 0) return;
            int h = strip.GetPreferredSize(new Size(w, 0)).Height;
            if (strip.Height != h) strip.Height = h;
            int total = h + Padding.Vertical;
            if (Height != total) Height = total;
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
            tip.SetToolTip(mute, audioLevel == 0 ? L.T("Ton an") : L.T("Stumm"));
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
