// Auswertung der NCDXF/IARU-Baken: Jede Bake sendet 10 s lang ihr Rufzeichen in CW (22 WpM),
// danach vier Striche von je 1 s mit 100 W, 10 W, 1 W und 0,1 W. Aus dem Audio eines Zeitschlitzes
// wird der CW-Ton gesucht, das Rufzeichen dekodiert und gezählt, wie viele Leistungsstufen hörbar waren.
// Nur Empfang – der COM-Port wird nicht berührt, gelesen wird über SharedAudioInput.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ft991aBackup.Digital;

/// <summary>Ergebnis eines Bakenschlitzes.</summary>
internal sealed class BeaconHearing
{
    public string Decoded = "";      // dekodierter Text (kann unvollständig sein)
    public int Dashes;               // hörbare Striche: 1 = nur 100 W … 4 = bis 0,1 W, 0 = nichts
    public double SnrDb;             // Ton über Rauschen, dB
    public double ToneHz;
    public DateTime SlotUtc;
    public bool Heard => Dashes > 0 || Decoded.Length > 0;
}

internal static class BeaconAnalyzer
{
    private const int Rate = 8000;   // intern auf 8 kHz heruntergerechnet
    private const int Hop = 80;      // 10 ms

    /// <summary>Audio eines 10-s-Schlitzes auswerten (beliebige Abtastrate).</summary>
    public static BeaconHearing Analyze(IReadOnlyList<short> samples, int sampleRate, double wpm = 22)
    {
        var x = Decimate(samples, sampleRate);
        var result = new BeaconHearing();
        if (x.Length < Rate * 2) return result;

        // 1) Ton suchen: 300–1200 Hz in 10-Hz-Schritten, Leistung über 20-ms-Blöcke summiert
        double best = 0, bestHz = 700;
        for (double f = 300; f <= 1200; f += 10)
        {
            double sum = 0;
            for (int i = 0; i + 160 <= x.Length; i += 160) sum += Goertzel(x, i, 160, f);
            if (sum > best) { best = sum; bestHz = f; }
        }
        result.ToneHz = bestHz;

        // 2) Hüllkurve in 10-ms-Schritten (20-ms-Fenster)
        int n = (x.Length - 160) / Hop;
        var p = new double[n];
        for (int k = 0; k < n; k++) p[k] = Goertzel(x, k * Hop, 160, bestHz);
        var sorted = (double[])p.Clone(); Array.Sort(sorted);
        // Rauschleistung: 20-%-Wert / 0,223 = Mittelwert bei Rauschen (Exponentialverteilung); der Ton belegt oft mehr als die Hälfte des Schlitzes
        double noise = Math.Max(1e-12, sorted[n / 5] / 0.223), peak = sorted[Math.Min(n - 1, n * 98 / 100)];
        result.SnrDb = 10 * Math.Log10(peak / noise);
        if (peak < noise * 10) return result; // kein Ton (Spitze unter 10 dB über Rauschen)

        // 3) Rufzeichen: Schwelle in der Mitte (geometrisch) zwischen Rauschen und Spitze, kurz entprellt
        double thr = Math.Sqrt(noise * peak);
        var on = new bool[n];
        for (int k = 0; k < n; k++) on[k] = p[k] > thr;
        for (int k = 1; k + 1 < n; k++) if (on[k - 1] == on[k + 1] && on[k] != on[k - 1]) on[k] = on[k - 1];
        var runs = new List<(bool On, int Start, int Len)>();
        for (int k = 0; k < n;)
        {
            int s = k; while (k < n && on[k] == on[s]) k++;
            runs.Add((on[s], s, k - s));
        }
        double unit = 120.0 / wpm; // Punktlänge in 10-ms-Schritten
        int longDash = -1;
        var text = new StringBuilder();
        string code = "";
        bool started = false;
        foreach (var r in runs)
        {
            if (r.On)
            {
                if (r.Len > 60) { longDash = r.Start; break; } // ≥ 0,6 s: erster Leistungsstrich (100 W)
                code += r.Len < 2 * unit ? "." : "-";
                started = true;
            }
            else if (started && r.Len >= 2 * unit)
            {
                Flush(text, ref code);
                if (r.Len >= 5 * unit && text.Length > 0 && text[^1] != ' ') text.Append(' ');
            }
        }
        Flush(text, ref code);
        result.Decoded = text.ToString().Trim();

        // 4) Leistungsstufen: ab dem 100-W-Strich jede Sekunde mitteln; hörbar, wenn mindestens 3 dB über Rauschen
        if (longDash >= 0)
        {
            int dashes = 0, pos = longDash;
            for (int d = 0; d < 4; d++)
            {
                // Strich suchen: Fenster von 1 s, Beginn innerhalb 0–0,5 s nach dem erwarteten Ende des vorigen
                double bestMean = 0; int bestStart = pos;
                for (int s = pos; s <= pos + 50 && s + 90 < n; s += 5)
                {
                    double m = 0; for (int k = s; k < s + 90; k++) m += p[k];
                    m /= 90;
                    if (m > bestMean) { bestMean = m; bestStart = s; }
                }
                if (bestMean < noise * 2) break;
                dashes++;
                pos = bestStart + 100;
            }
            result.Dashes = dashes;
        }
        return result;
    }

    private static void Flush(StringBuilder text, ref string code)
    {
        if (code.Length == 0) return;
        text.Append(CwEncoder.CharOf(code) ?? '·');
        code = "";
    }

    private static float[] Decimate(IReadOnlyList<short> s, int rate)
    {
        int step = Math.Max(1, (int)Math.Round(rate / (double)Rate));
        var y = new float[s.Count / step];
        for (int i = 0; i < y.Length; i++)
        {
            double sum = 0; int b = i * step;
            for (int j = 0; j < step; j++) sum += s[b + j];
            y[i] = (float)(sum / step / 32768.0);
        }
        return y;
    }

    private static double Goertzel(float[] x, int start, int len, double f)
    {
        double w = 2 * Math.PI * f / Rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = start; i < start + len; i++) { double s0 = x[i] + c * s1 - s2; s2 = s1; s1 = s0; }
        return (s1 * s1 + s2 * s2 - c * s1 * s2) / (len * (double)len);
    }

    /// <summary>Testsignal wie eine Bake: Rufzeichen, dann vier 1-s-Striche mit je 10 dB weniger, dazu Rauschen.</summary>
    public static short[] Synthesize(string call, double noise, int rate = 48000, double tone = 700, int seed = 1)
    {
        var audio = new List<float>(CwEncoder.Audio(call, rate, tone, 22));
        audio.AddRange(new float[rate / 5]);
        foreach (var a in new[] { 1.0, 0.316, 0.1, 0.0316 })
        {
            for (int i = 0; i < rate; i++) audio.Add((float)(a * Math.Sin(2 * Math.PI * tone * i / rate)));
            audio.AddRange(new float[rate / 20]);
        }
        while (audio.Count < rate * 10) audio.Add(0);
        var rnd = new Random(seed);
        var r = new short[audio.Count];
        for (int i = 0; i < r.Length; i++)
        {
            double g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
            r[i] = (short)Math.Clamp((audio[i] * 0.5 + g * noise) * 32767, -32767, 32767);
        }
        return r;
    }
}

/// <summary>
/// Hört bei eingestellter Bakenfrequenz mit: sammelt das USB-Audio je 10-s-Schlitz und meldet das Ergebnis
/// (Schlitzbeginn UTC, Ergebnis). Läuft nur, solange Start() aktiv ist.
/// </summary>
internal sealed class BeaconListener
{
    private CancellationTokenSource? cts;
    public event Action<DateTime, BeaconHearing>? Heard;
    public bool Running => cts != null;
    public string? Problem { get; private set; }

    public void Start()
    {
        if (cts != null) return;
        AudioInputDevice? dev;
        try { dev = DigitalAudioInput.ListDevices().FirstOrDefault(d => d.Name.IndexOf("USB Audio CODEC", StringComparison.OrdinalIgnoreCase) >= 0); }
        catch { dev = null; }
        if (dev == null) { Problem = L.T("kein USB-Audio"); return; }
        Problem = null;
        var c = cts = new CancellationTokenSource();
        var token = c.Token;
        new Thread(() => Run(dev, token)) { IsBackground = true, Name = "Baken-Auswertung" }.Start();
    }

    public void Stop()
    {
        var c = cts; cts = null;
        try { c?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private void Run(AudioInputDevice dev, CancellationToken token)
    {
        int rate = 48000;
        var buf = new List<short>(48000 * 11);
        long slot = -1;
        SharedAudioInput.Read(dev, token, r => rate = r, samples =>
        {
            var now = TimeSync.UtcNow;
            long s = (long)(now - DateTime.UnixEpoch).TotalSeconds / 10;
            if (slot < 0) { slot = s; return; } // erst ab dem nächsten vollen Schlitz sammeln
            if (s != slot)
            {
                if (buf.Count > rate * 8)
                {
                    var res = BeaconAnalyzer.Analyze(buf, rate);
                    var start = DateTime.UnixEpoch.AddSeconds(slot * 10);
                    res.SlotUtc = start;
                    Heard?.Invoke(start, res);
                }
                buf.Clear();
                slot = s;
            }
            buf.AddRange(samples);
        });
    }
}
