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

    /// <summary>Block „Filter“ im Live-Reiter: Bandbreite in den Stufen des Geräts, Schmalfilter, IF-Shift.</summary>
    public sealed class FilterPanel : Panel
    {
        private readonly Panel inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 8) };
        private readonly Label head = new Label { Text = L.T("Filter"), Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 10.5f) };
        private readonly FlowLayoutPanel rowWidth = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, WrapContents = false };
        private readonly FlowLayoutPanel rowShift = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        private readonly Label lblWidth = new Label { Text = L.T("Bandbreite"), AutoSize = false, Width = 86, Margin = new Padding(0, 9, 4, 0), Tag = "muted" };
        private readonly ModernButton nar = new ModernButton("NAR") { Width = 64, Height = 28, Margin = new Padding(0, 3, 10, 0) };
        private readonly ModernButton narrower = new ModernButton("−") { Width = 36, Height = 28, Margin = new Padding(0, 3, 4, 0) };
        private readonly Label width = new Label { AutoSize = false, Width = 86, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 3, 4, 0), Height = 28, Font = new Font("Bahnschrift SemiBold", 12f) };
        private readonly ModernButton wider = new ModernButton("+") { Width = 36, Height = 28, Margin = new Padding(0, 3, 10, 0) };
        private readonly ModernButton standard = new ModernButton(L.T("Standard")) { Height = 28, Margin = new Padding(0, 3, 10, 0) };
        private readonly Label range = new Label { AutoSize = true, Margin = new Padding(0, 9, 0, 0), Tag = "muted" };
        private readonly Label lblShift = new Label { Text = "IF-Shift", AutoSize = false, Width = 86, Margin = new Padding(0, 7, 4, 0), Tag = "muted" };
        private readonly MiniSlider shift = new MiniSlider { Min = -1200, Max = 1200, Step = 20, Width = 214, Margin = new Padding(0, 5, 8, 0) };
        private readonly Label shiftText = new Label { AutoSize = false, Width = 70, Margin = new Padding(0, 7, 4, 0) };
        private readonly ModernButton shiftZero = new ModernButton("0") { Width = 36, Height = 26, Margin = new Padding(0, 1, 0, 0) };
        private readonly ToolTip tip = new ToolTip();

        private string widthValue, narValue, shiftValue;
        private bool connected;

        public FilterPanel()
        {
            Dock = DockStyle.Top;
            Padding = new Padding(1);
            Height = 26 + 38 + 34 + 16;
            rowWidth.Controls.AddRange(new Control[] { lblWidth, nar, narrower, width, wider, standard, range });
            rowShift.Controls.AddRange(new Control[] { lblShift, shift, shiftText, shiftZero });
            inner.Controls.Add(rowShift);
            inner.Controls.Add(rowWidth);
            inner.Controls.Add(head);
            Controls.Add(inner);

            tip.SetToolTip(nar, L.T("Schmalfilter ein/aus – wechselt zwischen schmalen und breiten Stufen"));
            tip.SetToolTip(narrower, L.T("Schmaler (nächste Stufe des Geräts)"));
            tip.SetToolTip(wider, L.T("Breiter (nächste Stufe des Geräts)"));
            tip.SetToolTip(standard, L.T("Grundeinstellung der Betriebsart"));
            tip.SetToolTip(shift, L.T("Durchlassbereich verschieben, ±1200 Hz in 20-Hz-Schritten"));

            nar.Click += (s, e) => Send("NAR", narValue == "1" ? "0" : "1");
            narrower.Click += (s, e) => StepWidth(-1);
            wider.Click += (s, e) => StepWidth(+1);
            standard.Click += (s, e) => Send("WIDTH", "00");
            shift.Changing += v =>
            {
                shiftText.Text = ShiftText(v);
                var c = LiveFuncStrip.Controller(); if (c != null && c.Running) c.SetLive(LiveFuncs.ByKey("SHIFT"), v.ToString(CultureInfo.InvariantCulture));
            };
            shift.Committed += v => Send("SHIFT", v.ToString(CultureInfo.InvariantCulture));
            shiftZero.Click += (s, e) => Send("SHIFT", "0");

            LiveFuncStrip.Published += (k, v) => { if (!IsDisposed) Show(k, v); };
            LiveFuncStrip.ConnectedChanged += on => { if (!IsDisposed) { connected = on; if (!on) { widthValue = narValue = shiftValue = null; } Refresh2(); } };
            connected = LiveFuncStrip.Controller() != null && LiveFuncStrip.Controller().Running;
            Refresh2();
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
            // aktuelle Stufe in der Liste; bei 00 (Grundeinstellung) die Stufe mit derselben Breite
            int pos = Array.IndexOf(steps, cur);
            if (pos < 0) pos = Array.FindIndex(steps, i => FilterWidth.Hz(FilterWidth.Mode, narrow, i) >= hz);
            if (pos < 0) pos = steps.Length - 1;
            int next = pos + dir;
            if (next >= 0 && next < steps.Length) { Send("WIDTH", steps[next].ToString("00", CultureInfo.InvariantCulture)); return; }
            // am Ende: ins andere Filter wechseln (schmal → breit bzw. breit → schmal)
            if (dir > 0 && narrow) Send("NAR", "0");
            else if (dir < 0 && !narrow) Send("NAR", "1");
        }

        private void Show(string key, string value)
        {
            if (key == "WIDTH") widthValue = value;
            else if (key == "NAR") { narValue = value; FilterWidth.Narrow = value == "1" ? true : value == "0" ? (bool?)false : null; }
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
            Refresh2();
        }

        private void Refresh2()
        {
            var t = Theme.Current;
            bool known = FilterWidth.Group(FilterWidth.Mode) != null && FilterWidth.Narrow != null;
            bool adjustable = FilterWidth.Group(FilterWidth.Mode) != null;
            nar.Enabled = connected && narValue != null;
            nar.Kind = narValue == "1" ? ButtonKind.Primary : ButtonKind.Normal; nar.Invalidate();
            narrower.Enabled = wider.Enabled = standard.Enabled = connected && known;
            int idx;
            if (!connected) width.Text = "–";
            else if (!adjustable) width.Text = FilterWidth.Mode == '0' ? "–" : (narValue == "1" ? L.T("schmal") : L.T("breit"));
            else width.Text = widthValue != null && int.TryParse(widthValue, out idx) ? FilterWidth.Text(idx) : "…";
            if (!connected) range.Text = "";
            else if (!adjustable) range.Text = FilterWidth.Mode == '0' ? "" : L.T("AM/FM: nur schmal (NAR) oder breit");
            else range.Text = FilterWidth.Narrow == null ? "" : (FilterWidth.Narrow.Value ? L.T("schmal") : L.T("breit")) + ": " + FilterWidth.RangeText(FilterWidth.Mode, FilterWidth.Narrow.Value);
            shift.Enabled = shiftZero.Enabled = connected && shiftValue != null;
            int sv;
            if (shiftValue != null && int.TryParse(shiftValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out sv))
            {
                if (!shift.Dragging) shift.Value = sv;
                shiftText.Text = ShiftText(sv);
            }
            else shiftText.Text = "–";
            width.ForeColor = connected ? t.Text : t.Muted;
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Border;
            inner.BackColor = rowWidth.BackColor = rowShift.BackColor = t.Surface;
            head.ForeColor = t.Text; head.BackColor = t.Surface;
            foreach (Control c in rowWidth.Controls.Cast<Control>().Concat(rowShift.Controls.Cast<Control>()))
            {
                if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
                else if (c is Label) c.ForeColor = t.Text;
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
