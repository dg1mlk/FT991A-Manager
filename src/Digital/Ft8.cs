// FT8-Encoder (GFSK-Audio) und -Decoder (15-s-Takt, Costas-Sync, LDPC).
// Verfahren nach ft8_lib von Kārlis Goba (MIT-Lizenz, siehe THIRD-PARTY-NOTICES.txt).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Eine empfangene FT8-Meldung.</summary>
internal sealed record Ft8Spot(DateTimeOffset Time, int Snr, double Dt, double AudioHz, string Message)
{
    internal string Line => string.Create(CultureInfo.InvariantCulture, $"{Time:HHmmss} {Snr,4} {Dt,5:0.0;-0.0;0.0} {AudioHz,5:0} ~  {Message}\n");
}

/// <summary>
/// Erzeugt das FT8-Sendesignal: 79 Töne im Abstand 6,25 Hz, 0,16 s je Ton, weiche Frequenzübergänge (GFSK, BT = 2)
/// und weiches Ein-/Ausblenden. Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard).
/// </summary>
internal static class Ft8Encoder
{
    internal const double SymbolPeriod = 0.16, ToneSpacing = 6.25, Bt = 2.0;

    /// <summary>Text → 79 Töne; null, wenn sich der Text nicht als FT8-Meldung kodieren lässt.</summary>
    internal static byte[]? Tones(string message, FtxCallHash? table = null) =>
        Ftx.Pack(message, table) is { } payload ? Ftx.Ft8Tones(payload) : null;

    /// <summary>Audio (-1 … 1) der Länge 79 × 0,16 s = 12,64 s; Ton 0 liegt bei baseHz.</summary>
    internal static float[] Audio(byte[] tones, int sampleRate, double baseHz, double amplitude = 1.0)
    {
        var sps = (int)Math.Round(sampleRate * SymbolPeriod);
        var count = tones.Length;
        var wave = count * sps;
        var dphi = new double[wave + 2 * sps];
        var peak = 2 * Math.PI / sps;
        Array.Fill(dphi, 2 * Math.PI * baseHz / sampleRate);
        var pulse = Pulse(sps, Bt);
        for (var i = 0; i < count; i++)
            for (var j = 0; j < 3 * sps; j++) dphi[i * sps + j] += peak * tones[i] * pulse[j];
        // gedachte Töne vor dem ersten und nach dem letzten Symbol
        for (var j = 0; j < 2 * sps; j++)
        {
            dphi[j] += peak * pulse[j + sps] * tones[0];
            dphi[j + count * sps] += peak * pulse[j] * tones[count - 1];
        }
        var signal = new float[wave];
        double phi = 0;
        for (var k = 0; k < wave; k++)
        {
            signal[k] = (float)(amplitude * Math.Sin(phi));
            phi = (phi + dphi[k + sps]) % (2 * Math.PI);
        }
        var ramp = sps / 8;
        for (var i = 0; i < ramp; i++)
        {
            var env = (float)((1 - Math.Cos(Math.PI * i / ramp)) / 2);
            signal[i] *= env;
            signal[wave - 1 - i] *= env;
        }
        return signal;
    }

    private static double[] Pulse(int sps, double bt)
    {
        const double k = 5.336446256636997; // π·√(2/ln 2)
        var pulse = new double[3 * sps];
        for (var i = 0; i < pulse.Length; i++)
        {
            var t = i / (double)sps - 1.5;
            pulse[i] = (Erf(k * bt * (t + 0.5)) - Erf(k * bt * (t - 0.5))) / 2;
        }
        return pulse;
    }

    /// <summary>Fehlerfunktion (Abramowitz/Stegun 7.1.26, Fehler &lt; 1,5·10⁻⁷).</summary>
    private static double Erf(double x)
    {
        var sign = Math.Sign(x);
        x = Math.Abs(x);
        var t = 1 / (1 + 0.3275911 * x);
        var y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return sign * y;
    }
}

/// <summary>
/// FT8-Empfang: Audio wird auf 12,8 kHz umgesetzt und im 15-s-Raster der PC-Uhr (UTC) gesammelt.
/// Nach jedem Takt: Wasserfall (2-fach überabgetastet in Zeit und Frequenz), Costas-Suche, LDPC, CRC.
/// </summary>
internal sealed class Ft8Decoder
{
    internal const int Rate = 12800;
    private const int SymbolSamples = 2048, Nfft = 4096, TimeOsr = 2, FreqOsr = 2;
    private const int SlotSeconds = 15, SlotSamples = Rate * SlotSeconds;
    private const int Blocks = 93; // 15 s / 0,16 s
    private const int MinBin = 32, MaxBin = 481; // 200 … 3000 Hz in Tonschritten (6,25 Hz)
    private const int NumBins = MaxBin - MinBin;
    private const int BlockStride = TimeOsr * FreqOsr * NumBins;
    private const int MaxCandidates = 140, LdpcIterations = 25;
    private const float MinScore = 10;

    private static readonly double[] Window = Enumerable.Range(0, Nfft)
        .Select(i => 2.0 / Nfft * Math.Pow(Math.Sin(Math.PI * i / Nfft), 2)).ToArray();
    private static readonly (double Cos, double Sin)[] Twiddles = Enumerable.Range(0, Nfft / 2)
        .Select(i => (Math.Cos(-2 * Math.PI * i / Nfft), Math.Sin(-2 * Math.PI * i / Nfft))).ToArray();

    private readonly int _inputRate;
    private readonly FtxCallHash _calls = new();
    private readonly Biquad _lp1, _lp2;
    private readonly float[] _slot = new float[SlotSamples];
    private long _slotNumber = long.MinValue;
    private int _minPosition = SlotSamples, _maxPosition;
    private double _prevInput, _nextOut, _inputIndex;
    private double _anchorUnix = double.NaN;
    private long _outCount;
    private int _decodeBusy;

    /// <summary>Für Datei-Wiedergabe und Tests: Takte synchron statt im Hintergrund auswerten.</summary>
    internal bool DecodeSynchronously { get; init; }

    public event Action<string>? TextDecoded;
    public event Action<string>? StatusChanged;
    public event Action<Ft8Spot>? SpotDecoded;

    public Ft8Decoder(int inputRate)
    {
        _inputRate = inputRate;
        // Butterworth 4. Ordnung bei 3,6 kHz vor dem Umsetzen auf 12,8 kHz
        _lp1 = new Biquad(inputRate, 3600, .541196100146197);
        _lp2 = new Biquad(inputRate, 3600, 1.306562964876377);
    }

    /// <summary>Live-Eingang: Zeit aus der PC-Uhr.</summary>
    public void Process(short[] samples) =>
        ProcessAt(samples, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - samples.Length / (double)_inputRate);

    /// <summary>Samples mit Startzeit des ersten Samples (Unix-Sekunden, UTC).</summary>
    public void ProcessAt(short[] samples, double unixStartSeconds)
    {
        var floats = new float[samples.Length];
        for (var i = 0; i < samples.Length; i++) floats[i] = samples[i] / 32768f;
        ProcessAt(floats, unixStartSeconds);
    }

    internal void ProcessAt(float[] samples, double unixStartSeconds)
    {
        if (samples.Length == 0) return;
        // gleichmäßige Zeitachse: nur neu ausrichten, wenn die Uhr mehr als 0,25 s abweicht (Aussetzer, Uhrsprung)
        var expected = _anchorUnix + _outCount / (double)Rate;
        if (double.IsNaN(_anchorUnix) || Math.Abs(expected - unixStartSeconds) > 0.25)
        {
            _anchorUnix = unixStartSeconds;
            _outCount = 0;
            _inputIndex = 0;
            _nextOut = 0;
        }
        var step = _inputRate / (double)Rate;
        foreach (var raw in samples)
        {
            var value = _lp2.Process(_lp1.Process(raw));
            while (_nextOut <= _inputIndex)
            {
                var frac = 1 - (_inputIndex - _nextOut);
                var interpolated = _prevInput + (value - _prevInput) * frac;
                Store((float)interpolated, _anchorUnix + _outCount / (double)Rate);
                _outCount++;
                _nextOut += step;
            }
            _prevInput = value;
            _inputIndex++;
        }
    }

    /// <summary>Wertet einen angefangenen Takt sofort aus (Ende einer Datei-Wiedergabe, Test).</summary>
    internal void Flush()
    {
        if (_slotNumber == long.MinValue || !Complete()) return;
        StartDecode();
        _slotNumber = long.MinValue;
    }

    private bool Complete() => _minPosition < Rate * 1.0 && _maxPosition > Rate * 13.4;

    private void Store(float value, double unixSeconds)
    {
        var slot = (long)Math.Floor(unixSeconds / SlotSeconds);
        if (slot != _slotNumber)
        {
            if (_slotNumber != long.MinValue && Complete()) StartDecode();
            Array.Clear(_slot);
            _minPosition = SlotSamples;
            _maxPosition = 0;
            _slotNumber = slot;
        }
        var position = (int)Math.Round((unixSeconds - slot * (double)SlotSeconds) * Rate);
        if (position < 0 || position >= SlotSamples) return;
        _slot[position] = value;
        _minPosition = Math.Min(_minPosition, position);
        _maxPosition = Math.Max(_maxPosition, position);
    }

    private void StartDecode()
    {
        if (Interlocked.CompareExchange(ref _decodeBusy, 1, 0) != 0) return;
        var copy = (float[])_slot.Clone();
        var time = DateTimeOffset.FromUnixTimeSeconds(_slotNumber * SlotSeconds);
        if (DecodeSynchronously)
        {
            try { DecodeSlot(copy, time); }
            finally { Interlocked.Exchange(ref _decodeBusy, 0); }
        }
        else
            Task.Run(() =>
            {
                try { DecodeSlot(copy, time); }
                finally { Interlocked.Exchange(ref _decodeBusy, 0); }
            });
    }

    // ------------------------------------------------------------------ Auswertung eines Takts

    internal List<Ft8Spot> DecodeSlot(float[] audio, DateTimeOffset time)
    {
        var mag = Waterfall(audio);
        var noise = NoiseLevel(mag);
        var candidates = FindCandidates(mag);
        var found = new List<Ft8Spot>();
        var seen = new HashSet<string>();
        var llr = new float[Ftx.N];
        var plain = new byte[Ftx.N];
        foreach (var c in candidates)
        {
            Likelihood(mag, c, llr);
            Normalize(llr);
            if (Ftx.DecodeLdpc(llr, LdpcIterations, plain) > 0) continue;
            if (Ftx.CheckCrc(plain) is not { } payload) continue;
            var key = Convert.ToHexString(payload);
            if (!seen.Add(key)) continue;
            if (Ftx.Unpack(payload, _calls) is not { } text || text.Length == 0) continue;
            var freq = (MinBin + c.FreqOffset + c.FreqSub / (double)FreqOsr) * Ft8Encoder.ToneSpacing;
            var start = (c.TimeOffset + c.TimeSub / (double)TimeOsr) * Ft8Encoder.SymbolPeriod;
            var dt = start - 0.5 - Ft8Encoder.SymbolPeriod; // Fenstermitte liegt ein Symbol nach Blockbeginn
            var snr = Snr(mag, c, Ftx.Ft8Tones(payload), noise);
            var dtRounded = Math.Round(dt, 1);
            if (dtRounded == 0) dtRounded = 0; // kein "-0.0"
            found.Add(new Ft8Spot(time, snr, dtRounded, Math.Round(freq), text));
        }
        found.Sort((a, b) => a.AudioHz.CompareTo(b.AudioHz));
        foreach (var spot in found)
        {
            TextDecoded?.Invoke(spot.Line);
            SpotDecoded?.Invoke(spot);
        }
        Status(time, found);
        return found;
    }

    private void Status(DateTimeOffset time, List<Ft8Spot> found)
    {
        if (found.Count >= 2 || found.Count == 1 && Math.Abs(found[0].Dt) > 0.9)
        {
            var dts = found.Select(s => s.Dt).OrderBy(d => d).ToList();
            var median = dts[dts.Count / 2];
            if (Math.Abs(median) > 0.9)
            {
                StatusChanged?.Invoke(L.F("FT8 {0:HH:mm:ss} UTC · {1} Meldung(en) · PC-Uhr geht vermutlich {2:0.0} s falsch – Windows-Zeit synchronisieren.", time, found.Count, median));
                return;
            }
        }
        StatusChanged?.Invoke(L.F("FT8 {0:HH:mm:ss} UTC · {1} Meldung(en)", time, found.Count));
    }

    private readonly record struct Candidate(float Score, int TimeOffset, int TimeSub, int FreqOffset, int FreqSub);

    private static int BaseIndex(Candidate c) => ((c.TimeOffset * TimeOsr + c.TimeSub) * FreqOsr + c.FreqSub) * NumBins + c.FreqOffset;

    /// <summary>Betrag in dB je (Block, Zeit-Unterschritt, Frequenz-Unterschritt, Ton-Bin).</summary>
    private static float[] Waterfall(float[] audio)
    {
        var mag = new float[Blocks * BlockStride];
        var re = new double[Nfft];
        var im = new double[Nfft];
        var offset = 0;
        for (var block = 0; block < Blocks; block++)
            for (var sub = 0; sub < TimeOsr; sub++)
            {
                // Fenster (2 Symbole lang) endet am Ende des aktuellen Unterschritts
                var end = block * SymbolSamples + (sub + 1) * (SymbolSamples / TimeOsr);
                var start = end - Nfft;
                for (var i = 0; i < Nfft; i++)
                {
                    var p = start + i;
                    re[i] = p >= 0 && p < audio.Length ? audio[p] * Window[i] : 0;
                    im[i] = 0;
                }
                Fft(re, im);
                for (var fsub = 0; fsub < FreqOsr; fsub++)
                    for (var bin = MinBin; bin < MaxBin; bin++)
                    {
                        var src = bin * FreqOsr + fsub;
                        mag[offset++] = (float)(10 * Math.Log10(1e-12 + re[src] * re[src] + im[src] * im[src]));
                    }
            }
        return mag;
    }

    private static List<Candidate> FindCandidates(float[] mag)
    {
        var list = new List<Candidate>();
        for (var tsub = 0; tsub < TimeOsr; tsub++)
            for (var fsub = 0; fsub < FreqOsr; fsub++)
                for (var toff = -10; toff < 20; toff++)
                    for (var foff = 0; foff + 7 < NumBins; foff++)
                    {
                        var c = new Candidate(0, toff, tsub, foff, fsub);
                        var score = SyncScore(mag, c);
                        if (score >= MinScore) list.Add(c with { Score = score });
                    }
        list.Sort((a, b) => b.Score.CompareTo(a.Score));
        if (list.Count > MaxCandidates) list.RemoveRange(MaxCandidates, list.Count - MaxCandidates);
        return list;
    }

    /// <summary>Costas-Sync: erwarteter Ton gegen Nachbartöne und Nachbarsymbole (Einheit wie ft8_lib: 0,5 dB).</summary>
    private static float SyncScore(float[] mag, Candidate c)
    {
        float score = 0;
        var count = 0;
        var baseIndex = BaseIndex(c);
        for (var m = 0; m < 3; m++)
            for (var k = 0; k < 7; k++)
            {
                var block = 36 * m + k;
                var abs = c.TimeOffset + block;
                if (abs < 0) continue;
                if (abs >= Blocks) break;
                var p = baseIndex + block * BlockStride;
                int sm = Ftx.Costas[k];
                var v = mag[p + sm];
                if (sm > 0) { score += v - mag[p + sm - 1]; count++; }
                if (sm < 7) { score += v - mag[p + sm + 1]; count++; }
                if (k > 0 && abs > 0) { score += v - mag[p + sm - BlockStride]; count++; }
                if (k + 1 < 7 && abs + 1 < Blocks) { score += v - mag[p + sm + BlockStride]; count++; }
            }
        return count > 0 ? 2 * score / count : 0;
    }

    private static void Likelihood(float[] mag, Candidate c, float[] llr)
    {
        var baseIndex = BaseIndex(c);
        Span<float> s = stackalloc float[8];
        for (var k = 0; k < 58; k++)
        {
            var sym = k + (k < 29 ? 7 : 14);
            var bit = 3 * k;
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= Blocks) { llr[bit] = llr[bit + 1] = llr[bit + 2] = 0; continue; }
            var p = baseIndex + sym * BlockStride;
            for (var j = 0; j < 8; j++) s[j] = mag[p + Ftx.Gray[j]];
            llr[bit] = Max4(s[4], s[5], s[6], s[7]) - Max4(s[0], s[1], s[2], s[3]);
            llr[bit + 1] = Max4(s[2], s[3], s[6], s[7]) - Max4(s[0], s[1], s[4], s[5]);
            llr[bit + 2] = Max4(s[1], s[3], s[5], s[7]) - Max4(s[0], s[2], s[4], s[6]);
        }
    }

    private static float Max4(float a, float b, float c, float d) => Math.Max(Math.Max(a, b), Math.Max(c, d));

    private static void Normalize(float[] llr)
    {
        double sum = 0, sum2 = 0;
        foreach (var v in llr) { sum += v; sum2 += v * v; }
        var variance = (sum2 - sum * sum / llr.Length) / llr.Length;
        if (variance <= 0) return;
        var factor = (float)Math.Sqrt(24 / variance);
        for (var i = 0; i < llr.Length; i++) llr[i] *= factor;
    }

    /// <summary>Rauschleistung je Bin (Median über den ganzen Takt, linear).</summary>
    private static double NoiseLevel(float[] mag)
    {
        var sample = new List<float>(mag.Length / 8);
        for (var i = 0; i < mag.Length; i += 7) sample.Add(mag[i]);
        sample.Sort();
        // Median einer Exponentialverteilung liegt um ln 2 unter dem Mittelwert
        return Math.Pow(10, sample[sample.Count / 2] / 10.0) / Math.Log(2);
    }

    /// <summary>Signal-Rausch-Abstand in 2,5 kHz Bandbreite wie in WSJT-X üblich (Näherung).</summary>
    private static int Snr(float[] mag, Candidate c, byte[] tones, double noise)
    {
        var baseIndex = BaseIndex(c);
        double signal = 0;
        var count = 0;
        for (var sym = 0; sym < tones.Length; sym++)
        {
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= Blocks) continue;
            signal += Math.Pow(10, mag[baseIndex + sym * BlockStride + tones[sym]] / 10.0);
            count++;
        }
        if (count == 0 || noise <= 0) return -30;
        var s = Math.Max(signal / count - noise, noise * 1e-3);
        // Hann-Fenster über 4096 Samples bei 12,8 kHz: Rauschbandbreite je Bin 1,5 × 3,125 Hz
        var snr = 10 * Math.Log10(s / noise) + 10 * Math.Log10(1.5 * Rate / Nfft / 2500.0) + 1; // +1 dB: Abgleich mit Testsignalen bekannter Stärke
        return (int)Math.Round(Math.Clamp(snr, -30, 30));
    }

    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var stride = n / len;
            for (var i = 0; i < n; i += len)
                for (var k = 0; k < len / 2; k++)
                {
                    var (wc, ws) = Twiddles[k * stride];
                    var a = i + k;
                    var b = a + len / 2;
                    var tr = re[b] * wc - im[b] * ws;
                    var ti = re[b] * ws + im[b] * wc;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
        }
    }

    private sealed class Biquad
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;

        public Biquad(double rate, double cutoff, double q)
        {
            var w = 2 * Math.PI * cutoff / rate;
            var alpha = Math.Sin(w) / (2 * q);
            var cos = Math.Cos(w);
            var a0 = 1 + alpha;
            _b0 = (1 - cos) / 2 / a0;
            _b1 = (1 - cos) / a0;
            _b2 = _b0;
            _a1 = -2 * cos / a0;
            _a2 = (1 - alpha) / a0;
        }

        public double Process(double x)
        {
            var y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }
}
