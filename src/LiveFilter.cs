using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Bandbreiten des FT-991A (CAT-Befehl SH0nn; laut CAT Operation Reference Manual). Das Gerät kennt nur feste Stufen;
    /// welche gelten, hängt von der Betriebsart und vom Schmalfilter (NAR) ab. 00 = Grundeinstellung der Betriebsart.
    /// AM und FM haben keine einstellbare Bandbreite, dort gibt es nur NAR (schmal/breit).
    /// </summary>
    public static class FilterWidth
    {
        // Index → Hz, 0 = nicht vorhanden; Index 0 = Grundeinstellung
        private static readonly int[] SsbNarrow = { 1500, 200, 400, 600, 850, 1100, 1350, 1500, 1650, 1800 };
        private static readonly int[] SsbWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200 };
        private static readonly int[] CwNarrow = { 500, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] CwWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        private static readonly int[] DataNarrow = { 300, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] DataWide = { 500, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };

        /// <summary>Aktuelle Betriebsart (MD-Code) und Schmalfilter – vom Live-Betrieb gesetzt, für die Anzeige der Hz-Werte.</summary>
        public static char Mode = '0';
        public static bool? Narrow;

        /// <summary>"SSB", "CW", "DATA" oder null (keine einstellbare Bandbreite, z. B. AM/FM).</summary>
        public static string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': return "SSB";
                case '3': case '7': return "CW";
                case '6': case '9': case '8': case 'C': return "DATA";
                default: return null;
            }
        }

        private static int[] Table(char mode, bool narrow)
        {
            switch (Group(mode))
            {
                case "SSB": return narrow ? SsbNarrow : SsbWide;
                case "CW": return narrow ? CwNarrow : CwWide;
                case "DATA": return narrow ? DataNarrow : DataWide;
                default: return null;
            }
        }

        /// <summary>Bandbreite in Hz für Stufe <paramref name="index"/>; -1 = gibt es in dieser Betriebsart nicht.</summary>
        public static int Hz(char mode, bool narrow, int index)
        {
            var t = Table(mode, narrow);
            return t != null && index >= 0 && index < t.Length && t[index] > 0 ? t[index] : -1;
        }

        /// <summary>Einstellbare Stufen (ohne 00), aufsteigend nach Breite.</summary>
        public static int[] Steps(char mode, bool narrow)
        {
            var t = Table(mode, narrow);
            if (t == null) return new int[0];
            return Enumerable.Range(1, t.Length - 1).Where(i => t[i] > 0).OrderBy(i => t[i]).ToArray();
        }

        /// <summary>Anzeige für den gelesenen Wert, z. B. "2400 Hz".</summary>
        public static string Text(int index)
        {
            if (Mode != '0' && Group(Mode) == null) return L.T("fest"); // AM/FM: keine einstellbare Bandbreite
            if (Group(Mode) == null || Narrow == null) return index == 0 ? L.T("Standard") : L.F("Stufe {0}", index);
            int hz = Hz(Mode, Narrow.Value, index);
            return hz > 0 ? hz.ToString(CultureInfo.InvariantCulture) + " Hz" : L.F("Stufe {0}", index);
        }

        /// <summary>Vor dem Senden: auf eine gültige Stufe der aktuellen Betriebsart bringen (unbekannt = unverändert).</summary>
        public static int Clamp(int index)
        {
            if (Group(Mode) == null || Narrow == null || index == 0) return index;
            var steps = Steps(Mode, Narrow.Value);
            if (steps.Contains(index)) return index;
            int lo = steps.Min(), hi = steps.Max();
            return index < lo ? lo : index > hi ? hi : steps.OrderBy(s => Math.Abs(s - index)).First();
        }

        /// <summary>Bereich als Text, z. B. "1800 – 3200 Hz".</summary>
        public static string RangeText(char mode, bool narrow)
        {
            var t = Table(mode, narrow);
            if (t == null) return "";
            var hz = Steps(mode, narrow).Select(i => t[i]).ToList();
            return hz.Min() + " – " + hz.Max() + " Hz";
        }
    }

    /// <summary>
    /// Filter in der Spalte „Filter“ des Live-Reiters (schmal, untereinander): Bandbreite in den Stufen des Geräts
    /// (− / Wert / +, darunter der gültige Bereich und „Standard“) und IF-Shift. NAR, NOTCH, CONT, APF stehen als Knöpfe darunter.
    /// </summary>
    public sealed class FilterPanel : Panel
    {
        private readonly Label lblWidth = new Label { Text = L.T("Bandbreite"), AutoSize = false, Height = 18, Tag = "muted" };
        private readonly ModernButton narrower = new ModernButton("−") { Width = 34, Height = 28 };
        private readonly Label width = new Label { AutoSize = false, Height = 28, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Bahnschrift SemiBold", 12f) };
        private readonly ModernButton wider = new ModernButton("+") { Width = 34, Height = 28 };
        private readonly Label range = new Label { AutoSize = false, Height = 18, Tag = "muted", AutoEllipsis = true, Font = new Font("Segoe UI", 8.5f) };
        private readonly Label standard = new Label { Text = L.T("Standard"), AutoSize = true, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 8.5f) };
        private readonly Label lblShift = new Label { Text = "IF-Shift", AutoSize = false, Height = 18, Tag = "muted" };
        private readonly Label shiftText = new Label { AutoSize = false, Height = 18, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI Semibold", 9f) };
        private readonly MiniSlider shift = new MiniSlider { Min = -1200, Max = 1200, Step = 20 };
        private readonly Label shiftZero = new Label { Text = "0", AutoSize = false, Width = 22, Height = 22, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Font = new Font("Segoe UI Semibold", 9f) };
        private readonly ToolTip tip = new ToolTip();

        private string widthValue, narValue, shiftValue;
        private bool connected;

        public FilterPanel()
        {
            Height = 112;
            Margin = new Padding(0, 0, 0, 6);
            Controls.AddRange(new Control[] { lblWidth, narrower, width, wider, range, standard, lblShift, shiftText, shift, shiftZero });

            tip.SetToolTip(narrower, L.T("Schmaler (nächste Stufe des Geräts)"));
            tip.SetToolTip(wider, L.T("Breiter (nächste Stufe des Geräts)"));
            tip.SetToolTip(standard, L.T("Grundeinstellung der Betriebsart"));
            tip.SetToolTip(shift, L.T("Durchlassbereich verschieben, ±1200 Hz in 20-Hz-Schritten"));
            tip.SetToolTip(shiftZero, L.T("IF-Shift auf 0"));

            narrower.Click += (s, e) => StepWidth(-1);
            wider.Click += (s, e) => StepWidth(+1);
            standard.Click += (s, e) => { if (standard.Enabled) Send("WIDTH", "00"); };
            shift.Changing += v =>
            {
                shiftText.Text = ShiftText(v);
                var c = LiveFuncStrip.Controller(); if (c != null && c.Running) c.SetLive(LiveFuncs.ByKey("SHIFT"), v.ToString(CultureInfo.InvariantCulture));
            };
            shift.Committed += v => Send("SHIFT", v.ToString(CultureInfo.InvariantCulture));
            shiftZero.Click += (s, e) => { if (shiftZero.Enabled) Send("SHIFT", "0"); };

            LiveFuncStrip.Published += (k, v) => { if (!IsDisposed) Show(k, v); };
            LiveFuncStrip.ConnectedChanged += on => { if (!IsDisposed) { connected = on; if (!on) { widthValue = narValue = shiftValue = null; } Refresh2(); } };
            connected = LiveFuncStrip.Controller() != null && LiveFuncStrip.Controller().Running;
            Resize += (s, e) => LayoutParts();
            LayoutParts();
            Refresh2();
        }

        private void LayoutParts()
        {
            int w = Math.Max(150, Width);
            lblWidth.SetBounds(0, 0, w, 18);
            narrower.SetBounds(0, 20, 34, 28);
            wider.SetBounds(w - 34, 20, 34, 28);
            width.SetBounds(38, 20, w - 76, 28);
            standard.Location = new Point(w - standard.Width, 50);
            range.SetBounds(0, 50, Math.Max(40, w - standard.Width - 6), 18);
            lblShift.SetBounds(0, 72, w - 80, 18);
            shiftText.SetBounds(w - 80, 72, 80, 18);
            shiftZero.SetBounds(w - 22, 90, 22, 22);
            shift.SetBounds(0, 90, w - 28, 22);
        }

        private static string ShiftText(int v) { return (v > 0 ? "+" : "") + v + " Hz"; }

        private void Send(string key, string value)
        {
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running) return;
            c.Set(LiveFuncs.ByKey(key), value);
        }

        /// <summary>Eine Stufe schmaler/breiter; an den Enden von schmal auf breit (NAR) umschalten.</summary>
        private void StepWidth(int dir)
        {
            if (FilterWidth.Group(FilterWidth.Mode) == null || FilterWidth.Narrow == null) return;
            bool narrow = FilterWidth.Narrow.Value;
            var steps = FilterWidth.Steps(FilterWidth.Mode, narrow);
            int cur; int.TryParse(widthValue, out cur);
            int hz = FilterWidth.Hz(FilterWidth.Mode, narrow, cur);
            int pos = Array.IndexOf(steps, cur);
            if (pos < 0) pos = Array.FindIndex(steps, i => FilterWidth.Hz(FilterWidth.Mode, narrow, i) >= hz);
            if (pos < 0) pos = steps.Length - 1;
            int next = pos + dir;
            if (next >= 0 && next < steps.Length) { Send("WIDTH", steps[next].ToString("00", CultureInfo.InvariantCulture)); return; }
            if (dir > 0 && narrow) Send("NAR", "0");
            else if (dir < 0 && !narrow) Send("NAR", "1");
        }

        private void Show(string key, string value)
        {
            if (key == "WIDTH") widthValue = value;
            else if (key == "NAR") { narValue = value; FilterWidth.Narrow = value == "1" ? true : value == "0" ? (bool?)false : null; LiveFuncStrip.Redisplay("WIDTH"); }
            else if (key == "SHIFT") shiftValue = value;
            else return;
            Refresh2();
        }

        /// <summary>Betriebsart vom Gerät (null = getrennt).</summary>
        public void ShowStatus(RadioStatus st)
        {
            char m = st != null && st.Valid ? st.Mode : '0';
            if (m == FilterWidth.Mode) return;
            if (FilterWidth.Mode != '0') widthValue = null; // neue Betriebsart: Breite wird neu gelesen
            FilterWidth.Mode = m;
            LiveFuncStrip.Redisplay("WIDTH"); // Stufe jetzt in Hz umrechnen
            Refresh2();
        }

        private void Refresh2()
        {
            var t = Theme.Current;
            bool adjustable = FilterWidth.Group(FilterWidth.Mode) != null;
            bool known = adjustable && FilterWidth.Narrow != null;
            narrower.Enabled = wider.Enabled = connected && known;
            standard.Enabled = connected && known;
            standard.ForeColor = standard.Enabled ? t.Accent : t.Muted;
            int idx;
            if (!connected) width.Text = "–";
            else if (!adjustable) width.Text = FilterWidth.Mode == '0' ? "–" : (narValue == "1" ? L.T("schmal") : L.T("breit"));
            else width.Text = widthValue != null && int.TryParse(widthValue, out idx) ? FilterWidth.Text(idx) : "…";
            if (!connected) range.Text = "";
            else if (!adjustable) range.Text = FilterWidth.Mode == '0' ? "" : L.T("AM/FM: nur NAR");
            else range.Text = FilterWidth.Narrow == null ? "" : (FilterWidth.Narrow.Value ? L.T("schmal") : L.T("breit")) + " " + FilterWidth.RangeText(FilterWidth.Mode, FilterWidth.Narrow.Value);
            tip.SetToolTip(range, range.Text);
            shift.Enabled = shiftZero.Enabled = connected && shiftValue != null;
            shiftZero.ForeColor = shiftZero.Enabled ? t.Accent : t.Muted;
            int sv;
            if (shiftValue != null && int.TryParse(shiftValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out sv))
            {
                if (!shift.Dragging) shift.Value = sv;
                shiftText.Text = ShiftText(sv);
            }
            else shiftText.Text = "–";
            width.ForeColor = connected ? t.Text : t.Muted;
            shiftText.ForeColor = t.Accent;
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            foreach (Control c in Controls)
            {
                c.BackColor = t.Surface;
                if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
                c.Invalidate();
            }
            width.BackColor = t.Surface2;
            Refresh2();
        }

        /// <summary>Für Bildschirmfotos: Anzeige wie mit verbundenem Gerät (USB, breit, 2400 Hz).</summary>
        public void Demo()
        {
            connected = true;
            FilterWidth.Mode = '2';
            Show("NAR", "0"); Show("WIDTH", "14"); Show("SHIFT", "+0000");
        }
    }
}
