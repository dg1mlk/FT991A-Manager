// FT8/FT4: Encoder (GFSK-Audio) und Decoder (Takt nach PC-Uhr, Costas-Sync, LDPC).
// Verfahren nach ft8_lib von Kārlis Goba (MIT-Lizenz, siehe THIRD-PARTY-NOTICES.txt).
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Kennwerte von FT8 bzw. FT4. Rate: interne Abtastrate, bei der ein Symbol genau SymbolSamples lang ist.</summary>
internal sealed record FtxProtocol(string Name, char Marker, double SymbolPeriod, double SlotSeconds, int Tones, double Bt,
    double Rate, int SymbolSamples, int TotalSymbols)
{
    internal static readonly FtxProtocol Ft8 = new("FT8", '~', 0.16, 15, 8, 2.0, 12800, 2048, 79);
    internal static readonly FtxProtocol Ft4 = new("FT4", '+', 0.048, 7.5, 4, 1.0, 32000.0 / 3, 512, 105);

    internal double ToneSpacing => 1 / SymbolPeriod;
    internal bool IsFt4 => Tones == 4;
    internal byte[] TonesFor(byte[] payload) => IsFt4 ? Ftx.Ft4Tones(payload) : Ftx.Ft8Tones(payload);
}

/// <summary>Eine empfangene FT8- oder FT4-Meldung.</summary>
internal sealed record FtxSpot(string Mode, DateTimeOffset Time, int Snr, double Dt, double AudioHz, string Message)
{
    internal string Line => string.Create(CultureInfo.InvariantCulture,
        $"{Time:HHmmss} {Snr,4} {Dt,5:0.0;-0.0;0.0} {AudioHz,5:0} {(Mode == "FT4" ? '+' : '~')}  {Message}\n");
}

/// <summary>
/// Erzeugt das Sendesignal: FT8 79 Töne (6,25 Hz, 0,16 s, GFSK BT 2), FT4 105 Töne (20,83 Hz, 48 ms, GFSK BT 1),
/// mit weichem Ein-/Ausblenden. Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard).
/// </summary>
internal static class FtxEncoder
{
    /// <summary>Text → Töne; null, wenn sich der Text nicht kodieren lässt.</summary>
    internal static byte[]? Tones(FtxProtocol protocol, string message, FtxCallHash? table = null) =>
        Ftx.Pack(message, table) is { } payload ? protocol.TonesFor(payload) : null;

    /// <summary>Audio (-1 … 1); Ton 0 liegt bei baseHz.</summary>
    internal static float[] Audio(FtxProtocol protocol, byte[] tones, int sampleRate, double baseHz, double amplitude = 1.0)
    {
        var sps = (int)Math.Round(sampleRate * protocol.SymbolPeriod);
        var count = tones.Length;
        var wave = count * sps;
        var dphi = new double[wave + 2 * sps];
        var peak = 2 * Math.PI / sps;
        Array.Fill(dphi, 2 * Math.PI * baseHz / sampleRate);
        var pulse = Pulse(sps, protocol.Bt);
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
        // FT8: 1/8 Symbol, FT4: ganzes Rampensymbol
        var ramp = protocol.IsFt4 ? sps : sps / 8;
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
/// FT8/FT4-Empfang: Audio wird auf die interne Rate umgesetzt und im Takt der PC-Uhr (UTC) gesammelt.
/// Nach jedem Takt: Wasserfall (2-fach überabgetastet in Zeit und Frequenz), Costas-Suche, LDPC, CRC.
/// </summary>
internal sealed class FtxDecoder
{
    private const int TimeOsr = 2, FreqOsr = 2;
    private const int MaxCandidates = 140, LdpcIterations = 25;
    private const float MinScore = 10;

    private readonly FtxProtocol _p;
    private readonly int _nfft, _slotSamples, _blocks, _minBin, _numBins, _blockStride;
    private readonly double[] _window;
    private readonly (double Cos, double Sin)[] _twiddles;
    private readonly int _inputRate;
    private readonly FtxCallHash _calls = new();
    private readonly Biquad _lp1, _lp2;
    private readonly float[] _slot;
    private long _slotNumber = long.MinValue;
    private int _minPosition, _maxPosition;
    private double _prevInput, _nextOut, _inputIndex;
    private double _anchorUnix = double.NaN;
    private long _outCount;
    private int _decodeBusy;

    /// <summary>Für Datei-Wiedergabe und Tests: Takte synchron statt im Hintergrund auswerten.</summary>
    internal bool DecodeSynchronously { get; init; }

    public event Action<string>? TextDecoded;
    public event Action<string>? StatusChanged;
    public event Action<FtxSpot>? SpotDecoded;
    /// <summary>Meldungen zeigen übereinstimmend einen großen Zeitversatz (Median DT in Sekunden).</summary>
    public event Action<double>? ClockSuspect;

    public FtxDecoder(int inputRate, FtxProtocol protocol)
    {
        _p = protocol;
        _inputRate = inputRate;
        _nfft = 2 * protocol.SymbolSamples;
        _slotSamples = (int)Math.Round(protocol.Rate * protocol.SlotSeconds);
        _blocks = (int)(protocol.SlotSeconds / protocol.SymbolPeriod);
        _minBin = (int)(200 * protocol.SymbolPeriod);
        var maxBin = (int)(3000 * protocol.SymbolPeriod) + 1;
        _numBins = maxBin - _minBin;
        _blockStride = TimeOsr * FreqOsr * _numBins;
        _slot = new float[_slotSamples];
        _minPosition = _slotSamples;
        _window = Enumerable.Range(0, _nfft).Select(i => 2.0 / _nfft * Math.Pow(Math.Sin(Math.PI * i / _nfft), 2)).ToArray();
        _twiddles = Enumerable.Range(0, _nfft / 2)
            .Select(i => (Math.Cos(-2 * Math.PI * i / _nfft), Math.Sin(-2 * Math.PI * i / _nfft))).ToArray();
        // Butterworth 4. Ordnung bei 3,4 kHz vor dem Umsetzen auf die interne Rate
        _lp1 = new Biquad(inputRate, 3400, .541196100146197);
        _lp2 = new Biquad(inputRate, 3400, 1.306562964876377);
    }

    /// <summary>Live-Eingang: Zeit aus der PC-Uhr.</summary>
    public void Process(short[] samples) =>
        ProcessAt(samples, TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - samples.Length / (double)_inputRate);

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
        var expected = _anchorUnix + _outCount / _p.Rate;
        if (double.IsNaN(_anchorUnix) || Math.Abs(expected - unixStartSeconds) > 0.25)
        {
            _anchorUnix = unixStartSeconds;
            _outCount = 0;
            _inputIndex = 0;
            _nextOut = 0;
        }
        var step = _inputRate / _p.Rate;
        foreach (var raw in samples)
        {
            var value = _lp2.Process(_lp1.Process(raw));
            while (_nextOut <= _inputIndex)
            {
                var frac = 1 - (_inputIndex - _nextOut);
                var interpolated = _prevInput + (value - _prevInput) * frac;
                Store((float)interpolated, _anchorUnix + _outCount / _p.Rate);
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

    /// <summary>Takt brauchbar: Anfang bis 1 s und Ende bis kurz vor Sendeschluss (0,5 s + Signaldauer) vorhanden.</summary>
    private bool Complete() =>
        _minPosition < _p.Rate * 1.0 && _maxPosition > _p.Rate * (0.5 + _p.TotalSymbols * _p.SymbolPeriod - 0.3);

    private void Store(float value, double unixSeconds)
    {
        var slot = (long)Math.Floor(unixSeconds / _p.SlotSeconds);
        if (slot != _slotNumber)
        {
            if (_slotNumber != long.MinValue && Complete()) StartDecode();
            Array.Clear(_slot);
            _minPosition = _slotSamples;
            _maxPosition = 0;
            _slotNumber = slot;
        }
        var position = (int)Math.Round((unixSeconds - slot * _p.SlotSeconds) * _p.Rate);
        if (position < 0 || position >= _slotSamples) return;
        _slot[position] = value;
        _minPosition = Math.Min(_minPosition, position);
        _maxPosition = Math.Max(_maxPosition, position);
    }

    private void StartDecode()
    {
        if (Interlocked.CompareExchange(ref _decodeBusy, 1, 0) != 0) return;
        var copy = (float[])_slot.Clone();
        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(_slotNumber * _p.SlotSeconds * 1000));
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

    internal List<FtxSpot> DecodeSlot(float[] audio, DateTimeOffset time)
    {
        var mag = Waterfall(audio);
        var noise = NoiseLevel(mag);
        var candidates = FindCandidates(mag);
        var found = new List<FtxSpot>();
        var seen = new HashSet<string>();
        var llr = new float[Ftx.N];
        var plain = new byte[Ftx.N];
        foreach (var c in candidates)
        {
            Likelihood(mag, c, llr);
            Normalize(llr);
            if (Ftx.DecodeLdpc(llr, LdpcIterations, plain) > 0) continue;
            if (Ftx.CheckCrc(plain) is not { } payload) continue;
            if (_p.IsFt4) Ftx.Ft4Scramble(payload);
            var key = Convert.ToHexString(payload);
            if (!seen.Add(key)) continue;
            if (Ftx.Unpack(payload, _calls) is not { } text || text.Length == 0) continue;
            var freq = (_minBin + c.FreqOffset + c.FreqSub / (double)FreqOsr) * _p.ToneSpacing;
            var start = (c.TimeOffset + c.TimeSub / (double)TimeOsr) * _p.SymbolPeriod;
            var dt = Math.Round(start - 0.5 - _p.SymbolPeriod, 1); // Fenstermitte liegt ein Symbol nach Blockbeginn
            if (dt == 0) dt = 0; // kein "-0.0"
            var snr = Snr(mag, c, _p.TonesFor(payload), noise);
            found.Add(new FtxSpot(_p.Name, time, snr, dt, Math.Round(freq), text));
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

    private void Status(DateTimeOffset time, List<FtxSpot> found)
    {
        if (found.Count >= 2 || found.Count == 1 && Math.Abs(found[0].Dt) > 0.9)
        {
            var dts = found.Select(s => s.Dt).OrderBy(d => d).ToList();
            var median = dts[dts.Count / 2];
            // viele Meldungen mit gleichem großen Zeitversatz: Seite prüft die Uhr per Zeitserver
            if (Math.Abs(median) > 0.9) ClockSuspect?.Invoke(median);
        }
        StatusChanged?.Invoke(L.F("{0} {1:HH:mm:ss} UTC · {2} Meldung(en)", _p.Name, time, found.Count));
    }

    private readonly record struct Candidate(float Score, int TimeOffset, int TimeSub, int FreqOffset, int FreqSub);

    private int BaseIndex(Candidate c) => ((c.TimeOffset * TimeOsr + c.TimeSub) * FreqOsr + c.FreqSub) * _numBins + c.FreqOffset;

    /// <summary>Betrag in dB je (Block, Zeit-Unterschritt, Frequenz-Unterschritt, Ton-Bin).</summary>
    private float[] Waterfall(float[] audio)
    {
        var mag = new float[_blocks * _blockStride];
        var re = new double[_nfft];
        var im = new double[_nfft];
        var offset = 0;
        var sub = _p.SymbolSamples / TimeOsr;
        for (var block = 0; block < _blocks; block++)
            for (var ts = 0; ts < TimeOsr; ts++)
            {
                // Fenster (2 Symbole lang) endet am Ende des aktuellen Unterschritts
                var start = block * _p.SymbolSamples + (ts + 1) * sub - _nfft;
                for (var i = 0; i < _nfft; i++)
                {
                    var p = start + i;
                    re[i] = p >= 0 && p < audio.Length ? audio[p] * _window[i] : 0;
                    im[i] = 0;
                }
                Fft(re, im);
                for (var fsub = 0; fsub < FreqOsr; fsub++)
                    for (var bin = _minBin; bin < _minBin + _numBins; bin++)
                    {
                        var src = bin * FreqOsr + fsub;
                        mag[offset++] = (float)(10 * Math.Log10(1e-12 + re[src] * re[src] + im[src] * im[src]));
                    }
            }
        return mag;
    }

    private List<Candidate> FindCandidates(float[] mag)
    {
        var list = new List<Candidate>();
        for (var tsub = 0; tsub < TimeOsr; tsub++)
            for (var fsub = 0; fsub < FreqOsr; fsub++)
                for (var toff = -10; toff < 20; toff++)
                    for (var foff = 0; foff + _p.Tones - 1 < _numBins; foff++)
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
    private float SyncScore(float[] mag, Candidate c)
    {
        float score = 0;
        var count = 0;
        var baseIndex = BaseIndex(c);
        int groups = _p.IsFt4 ? 4 : 3, length = _p.IsFt4 ? 4 : 7;
        for (var m = 0; m < groups; m++)
            for (var k = 0; k < length; k++)
            {
                var block = _p.IsFt4 ? 1 + 33 * m + k : 36 * m + k;
                var abs = c.TimeOffset + block;
                if (abs < 0) continue;
                if (abs >= _blocks) break;
                var p = baseIndex + block * _blockStride;
                int sm = _p.IsFt4 ? Ftx.Costas4[m, k] : Ftx.Costas[k];
                var v = mag[p + sm];
                if (sm > 0) { score += v - mag[p + sm - 1]; count++; }
                if (sm < _p.Tones - 1) { score += v - mag[p + sm + 1]; count++; }
                if (k > 0 && abs > 0) { score += v - mag[p + sm - _blockStride]; count++; }
                if (k + 1 < length && abs + 1 < _blocks) { score += v - mag[p + sm + _blockStride]; count++; }
            }
        return count > 0 ? 2 * score / count : 0;
    }

    private void Likelihood(float[] mag, Candidate c, float[] llr)
    {
        var baseIndex = BaseIndex(c);
        Span<float> s = stackalloc float[8];
        if (_p.IsFt4)
        {
            for (var k = 0; k < 87; k++)
            {
                var sym = k + (k < 29 ? 5 : k < 58 ? 9 : 13);
                var bit = 2 * k;
                var block = c.TimeOffset + sym;
                if (block < 0 || block >= _blocks) { llr[bit] = llr[bit + 1] = 0; continue; }
                var p = baseIndex + sym * _blockStride;
                for (var j = 0; j < 4; j++) s[j] = mag[p + Ftx.Gray4[j]];
                llr[bit] = Math.Max(s[2], s[3]) - Math.Max(s[0], s[1]);
                llr[bit + 1] = Math.Max(s[1], s[3]) - Math.Max(s[0], s[2]);
            }
            return;
        }
        for (var k = 0; k < 58; k++)
        {
            var sym = k + (k < 29 ? 7 : 14);
            var bit = 3 * k;
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= _blocks) { llr[bit] = llr[bit + 1] = llr[bit + 2] = 0; continue; }
            var p = baseIndex + sym * _blockStride;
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
        var sample = new List<float>(mag.Length / 6);
        for (var i = 0; i < mag.Length; i += 7) sample.Add(mag[i]);
        sample.Sort();
        // Median einer Exponentialverteilung liegt um ln 2 unter dem Mittelwert
        return Math.Pow(10, sample[sample.Count / 2] / 10.0) / Math.Log(2);
    }

    /// <summary>Signal-Rausch-Abstand in 2,5 kHz Bandbreite wie in WSJT-X üblich (Näherung).</summary>
    private int Snr(float[] mag, Candidate c, byte[] tones, double noise)
    {
        var baseIndex = BaseIndex(c);
        double signal = 0;
        var count = 0;
        for (var sym = 0; sym < tones.Length; sym++)
        {
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= _blocks) continue;
            if (_p.IsFt4 && (sym == 0 || sym == tones.Length - 1)) continue; // Rampensymbole
            signal += Math.Pow(10, mag[baseIndex + sym * _blockStride + tones[sym]] / 10.0);
            count++;
        }
        // Rauschen örtlich schätzen (±40 Ton-Bins um das Signal, ohne dessen 8 Töne): Ein globaler Median über 200–3000 Hz
        // liegt bei schmalem Empfangsfilter im stummen Bereich und ergab viel zu hohe Werte (+30 dB).
        var local = new List<float>();
        var rowStart = baseIndex - c.FreqOffset;
        for (var sym = 0; sym < tones.Length; sym += 2)
        {
            var block = c.TimeOffset + sym;
            if (block < 0 || block >= _blocks) continue;
            var row = rowStart + sym * _blockStride;
            for (var bin = Math.Max(0, c.FreqOffset - 40); bin < Math.Min(_numBins, c.FreqOffset + 48); bin++)
                if (bin < c.FreqOffset - 1 || bin > c.FreqOffset + 8) local.Add(mag[row + bin]);
        }
        if (local.Count >= 40)
        {
            local.Sort();
            noise = Math.Pow(10, local[local.Count / 2] / 10.0) / Math.Log(2);
        }
        if (count == 0 || noise <= 0) return -30;
        var s = Math.Max(signal / count - noise, noise * 1e-3);
        // Hann-Fenster über zwei Symbole: Rauschbandbreite je Bin 1,5 × Rate / Nfft; +1 dB Abgleich mit Testsignalen
        var snr = 10 * Math.Log10(s / noise) + 10 * Math.Log10(1.5 * _p.Rate / _nfft / 2500.0) + 1;
        return (int)Math.Round(Math.Clamp(snr, -30, 30));
    }

    private void Fft(double[] re, double[] im)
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
                    var (wc, ws) = _twiddles[k * stride];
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
