using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Schmale Leiste mit ausgewählten Gerätefunktionen (z. B. ATT, IPO/AMP, DNR) für andere Reiter.
    /// Werte kommen wie im Live-Betrieb vom LiveController und werden über ihn gesetzt –
    /// alle Leisten und der Live-Reiter zeigen dadurch immer denselben Stand.
    /// </summary>
    public sealed class LiveFuncStrip : FlowLayoutPanel
    {
        private static readonly List<LiveFuncStrip> Strips = new List<LiveFuncStrip>();

        /// <summary>Vom Hauptfenster gesetzt: aktueller LiveController (null = nicht verbunden).</summary>
        public static Func<LiveController> Controller = () => null;

        /// <summary>Neuer Wert vom Gerät oder aus dem Live-Reiter – an alle Leisten verteilen (UI-Thread).</summary>
        /// <summary>Jeder neue Wert (für Bedienblöcke außerhalb der Leisten, z. B. Filter).</summary>
        public static event Action<string, string> Published;
        public static event Action<bool> ConnectedChanged;

        public static void Publish(string key, string value)
        {
            var p = Published; if (p != null) p(key, value);
            foreach (var s in Strips.ToArray()) s.Show(key, value);
        }

        /// <summary>Verbindung hergestellt bzw. getrennt.</summary>
        public static void SetConnected(bool on)
        {
            var c = ConnectedChanged; if (c != null) c(on);
            foreach (var s in Strips.ToArray()) s.SetEnabled(on);
        }

        private sealed class Item
        {
            public LiveFunc Func;
            public string Value;
            public ModernButton Button;
            public MiniSlider Slider;
            public Label Caption, ValueLabel;
        }

        private readonly List<Item> items = new List<Item>();

        /// <summary>Breite des längsten möglichen Werts einer Wertanzeige (alle Stufen des Reglers), damit die Leiste beim Ändern nicht springt.</summary>
        public int WidestValueWidth(Label valueLabel)
        {
            var it = items.FirstOrDefault(x => x.ValueLabel == valueLabel);
            int w = TextRenderer.MeasureText("–", valueLabel.Font).Width;
            if (it == null || it.Func == null) return w;
            var f = it.Func;
            int step = Math.Max(1, f.Step);
            for (int v = f.Min; v <= f.Max; v += step)
                w = Math.Max(w, TextRenderer.MeasureText(f.Display(v.ToString(CultureInfo.InvariantCulture)) ?? "", valueLabel.Font).Width);
            // Bandbreite: Text hängt von Betriebsart und NAR ab – alle Varianten einrechnen
            if (f.Key == "WIDTH")
                foreach (var s in new[] { L.T("Standard"), L.F("Stufe {0}", 21), "3200 Hz", L.T("fest") })
                    w = Math.Max(w, TextRenderer.MeasureText(s, valueLabel.Font).Width);
            return w;
        }

        public LiveFuncStrip(params string[] keys)
        {
            Dock = DockStyle.Top;
            Height = 40;
            WrapContents = false;
            var caption = new Label { Text = L.T("Empfänger"), AutoSize = true, Margin = new Padding(0, 10, 10, 0), Tag = "muted" };
            Controls.Add(caption);
            foreach (var key in keys)
            {
                var f = LiveFuncs.All.FirstOrDefault(x => x.Key == key);
                if (f == null) continue;
                var it = new Item { Func = f };
                if (f.Kind == LiveKind.Level)
                {
                    it.Caption = new Label { Text = f.Label, AutoSize = true, Margin = new Padding(6, 10, 6, 0), Tag = "muted" };
                    it.Slider = new MiniSlider { Min = f.Min, Max = f.Max, Step = f.Step, Width = 110, Margin = new Padding(0, 9, 4, 0) };
                    it.ValueLabel = new Label { Text = "–", AutoSize = false, Width = 44, Margin = new Padding(0, 10, 10, 0) };
                    it.Slider.Changing += v =>
                    {
                        it.ValueLabel.Text = f.Display(v.ToString(CultureInfo.InvariantCulture));
                        var c = Controller(); if (c != null && c.Running) c.SetLive(f, v.ToString(CultureInfo.InvariantCulture));
                    };
                    it.Slider.Committed += v => Send(it, v.ToString(CultureInfo.InvariantCulture));
                    Controls.Add(it.Caption); Controls.Add(it.Slider); Controls.Add(it.ValueLabel);
                }
                else
                {
                    it.Button = new ModernButton(f.Label) { Margin = new Padding(0, 3, 8, 0), AutoSize = false, Width = f.Kind == LiveKind.Choice && f.Options.Length > 2 ? 150 : 110 };
                    it.Button.Click += (s, e) => Cycle(it);
                    Controls.Add(it.Button);
                }
                items.Add(it);
                Show(it, null);
            }
            Strips.Add(this);
            Disposed += (s, e) => Strips.Remove(this);
            SetEnabled(Controller() != null && Controller().Running);
        }

        /// <summary>Auswahl: Klick schaltet zur nächsten Möglichkeit (ATT AUS/EIN, IPO → AMP1 → AMP2 → IPO).</summary>
        private void Cycle(Item it)
        {
            var opts = it.Func.Options;
            int i = Array.FindIndex(opts, o => o[0] == it.Value);
            Send(it, opts[(i + 1) % opts.Length][0]);
        }

        private void Send(Item it, string value)
        {
            var c = Controller();
            if (c == null || !c.Running) return;
            c.Set(it.Func, value); // meldet den neuen Wert über ValueChanged an alle Anzeigen
        }

        /// <summary>Anzeige eines Werts neu berechnen (z. B. Bandbreite in Hz, sobald Betriebsart und NAR bekannt sind).</summary>
        public static void Redisplay(string key)
        {
            foreach (var s in Strips.ToArray())
                foreach (var it in s.items) if (it.Func.Key == key && it.Value != null) s.Show(it, it.Value);
        }

        private void Show(string key, string value)
        {
            foreach (var it in items) if (it.Func.Key == key) Show(it, value);
        }

        private void Show(Item it, string value)
        {
            it.Value = value;
            var t = Theme.Current;
            if (it.Button != null)
            {
                string shown = value == null ? "–" : it.Func.Display(value);
                bool active = value != null && (it.Func.IsOn(value) || (it.Func.Options.Length > 2 && value != it.Func.Options[0][0]));
                // Ein/Aus: nur der Name, der Zustand steckt in der Farbe (blau = ein)
                // mehrstufige Auswahl (IPO/AMP1/AMP2): nur die aktive Stufe
                it.Button.Text = it.Func.Options.Length > 2 && value != null ? shown : it.Func.Label;
                bool on = active;
                it.Button.Kind = on ? ButtonKind.Primary : ButtonKind.Normal;
                it.Button.Invalidate();
            }
            else
            {
                int v;
                if (value != null && !it.Slider.Dragging && int.TryParse(value.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) it.Slider.Value = v;
                it.ValueLabel.Text = value == null ? "–" : it.Func.Display(value);
            }
        }

        private void SetEnabled(bool on)
        {
            foreach (var it in items)
            {
                if (it.Button != null) it.Button.Enabled = on;
                if (it.Slider != null) it.Slider.Enabled = on;
                if (!on) Show(it, null);
            }
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            foreach (Control c in Controls)
            {
                c.BackColor = t.Bg;
                c.ForeColor = "muted".Equals(c.Tag) ? t.Muted : t.Text;
                c.Invalidate();
            }
        }

        /// <summary>Für Bildschirmfotos: Beispielwerte zeigen.</summary>
        public void Demo()
        {
            foreach (var it in items) { if (it.Button != null) it.Button.Enabled = true; if (it.Slider != null) it.Slider.Enabled = true; Show(it, it.Func.SimDefault); }
        }
    }
}
