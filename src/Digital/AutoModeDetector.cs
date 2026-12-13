// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace Ft991aBackup.Digital;

internal sealed record AutoDetectionResult(
    DecodeMode Mode, int Confidence, string Summary,
    double PrimaryFrequency = 0, double SecondaryFrequency = 0, string SstvMode = "Auto (VIS)",
    int CwWpm = 0, double RttyBaud = 0, bool RttyReverse = false);

internal sealed class AutoModeDetector
{
    private readonly int _sampleRate;
    private readonly DecoderSettings _defaults;
    private readonly double[] _histogram = new double[256];
    private readonly double[] _dominantHistogram = new double[256];
    private readonly Queue<double> _transitions = new();
    private readonly List<short> _cwAudio = [];
    private readonly SstvDecoder _sstvProbe;
    private double _elapsed, _continuous, _lastStatus;
    private bool _tonePresent;
    private DecodeMode? _lastMode;
    private AutoDetectionResult? _lastResult;
    private double _lastEmission;
    private double? _cwFrequencyHint;
    private double _lastPolarityProbe;
    private double _lastPolarityMark, _lastPolarityShift, _lastPolarityBaud;
    private bool? _rttyPolarity;
    private double? _rttyBaud, _rttyBaudCandidate;
    private double _rttyFirstSeen = -1;
    private double _fskCheckTime = -10, _fskCheckMark, _fskCheckSpace;
    private bool _fskKeyed;
    private DecodeMode? _pendingMode;
    private double _pendingSince;

    public event Action<string>? StatusChanged;
    public event Action<AutoDetectionResult>? ModeDetected;

    public AutoModeDetector(int sampleRate, DecoderSettings defaults)
    {
        _sampleRate = sampleRate;
        _defaults = defaults;
        _sstvProbe = new SstvDecoder(sampleRate, new SstvSettings("Auto (VIS)", 180, 0, 0));
        _sstvProbe.ModeIdentified += mode => Emit(new AutoDetectionResult(DecodeMode.SSTV, 99,
            L.F("SSTV-VIS erkannt: {0}", mode), 1900, 0, mode));
    }

    public void SetCwFrequencyHint(double? frequency)
    {
        _cwFrequencyHint = frequency is > 0 ? frequency : null;
    }

    /// <summary>
    /// Selbsttest mit echtem RTTY-Audio (ITA2, synthetisch): Shift 85/170/450 Hz,
    /// 45,45/50 Baud, normale und umgekehrte Polarität. Geprüft werden Modus, Shift, gemessene Baudrate
    /// und Polarität – unabhängig von der eingestellten Vorgabe-Baudrate.
    /// </summary>
    internal static string SelfTest()
    {
        const int sampleRate = 12000;
        var failures = new List<string>();
        foreach (var (shift, baud) in new[] { (85.0, 50.0), (170.0, 45.45), (170.0, 50.0), (450.0, 50.0) })
        foreach (var reverse in new[] { false, true })
        foreach (var configuredBaud in new[] { 45.45, 50.0 })
        {
            var settings = new DecoderSettings(DecodeMode.Auto, sampleRate, 600, 20, .08,
                2125, 170, configuredBaud, false, 1900, 120, 576);
            var detector = new AutoModeDetector(sampleRate, settings);
            AutoDetectionResult? result = null;
            detector.ModeDetected += value => result = value;
            var audio = DigitalSelfTest.CreateRtty(sampleRate, 2335, shift, baud, reverse, 1.5);
            var block = sampleRate / 10;
            for (var i = 0; i < audio.Length; i += block)
            {
                var chunk = audio[i..Math.Min(audio.Length, i + block)];
                detector.Process(chunk, DecoderEngine.AnalyzeSpectrum(chunk, sampleRate), 5000, DecoderEngine.AnalyzeRms(chunk));
            }
            var name = $"{shift:0} Hz/{baud} Bd/{(reverse ? "rev" : "norm")}/Vorgabe {configuredBaud}";
            if (result is not { Mode: DecodeMode.RTTY }) failures.Add($"{name}: kein RTTY ({result?.Summary ?? "-"})");
            else if (Math.Abs(result.PrimaryFrequency - result.SecondaryFrequency - shift) > 30 ||
                     Math.Abs(result.RttyBaud - baud) > .5 || result.RttyReverse != reverse)
                failures.Add($"{name}: {result.Summary}");
        }
        return failures.Count == 0 ? "OK" : string.Join("; ", failures);
    }

    public void Process(short[] samples, float[] spectrum, double maximumFrequency, float rms)
    {
        if (!_defaults.CwAutoTune) _sstvProbe.Process(samples);
        _cwAudio.AddRange(samples);
        var maximumCwSamples = _sampleRate * 10;
        if (_cwAudio.Count > maximumCwSamples)
            _cwAudio.RemoveRange(0, _cwAudio.Count - maximumCwSamples);
        var seconds = samples.Length / (double)_sampleRate;
        _elapsed += seconds;
        // Während ein SSTV-Bild läuft, keine anderen Modi vorschlagen – die Bildsignale sähen sonst wie
        // RTTY, CW oder WSPR aus und würden den Bildempfang abbrechen. Nach dem Bild geht die Analyse weiter.
        if (_sstvProbe.IsReceivingImage && _lastMode == DecodeMode.SSTV)
        {
            Array.Clear(_histogram);
            Array.Clear(_dominantHistogram);
            _continuous = 0;
            return;
        }

        for (var i = 0; i < _histogram.Length; i++)
        {
            _histogram[i] *= .992;
            _dominantHistogram[i] *= .992;
        }
        var peak = 0;
        for (var i = 1; i < spectrum.Length; i++)
            if (spectrum[i] > spectrum[peak]) peak = i;
        var peakFrequency = (peak + 1) * maximumFrequency / spectrum.Length;
        // The USB input in the live DWD test was often around -52 dBFS. The
        // former -48 dBFS gate discarded its RTTY tone history while the CW
        // probe still saw enough audio to produce a false positive.
        var average = spectrum.Average(value => (double)value);
        var present = rms > .001f && spectrum[peak] > .0015f && spectrum[peak] > average * 4;
        if (present)
        {
            var dominantBin = Math.Clamp(peak * _dominantHistogram.Length / Math.Max(1, spectrum.Length),
                0, _dominantHistogram.Length - 1);
            _dominantHistogram[dominantBin] += 1;
            var localPeaks = Enumerable.Range(1, Math.Max(0, spectrum.Length - 2))
                .Where(index => spectrum[index] >= spectrum[index - 1] && spectrum[index] >= spectrum[index + 1] &&
                                spectrum[index] >= Math.Max(.002f, spectrum[peak] * .08f))
                .OrderByDescending(index => spectrum[index])
                .Take(8);
            foreach (var localPeak in localPeaks)
            {
                var target = Math.Clamp(localPeak * _histogram.Length / Math.Max(1, spectrum.Length), 0, _histogram.Length - 1);
                _histogram[target] += Math.Max(.12, spectrum[localPeak] / Math.Max(.0001f, spectrum[peak]));
            }
            _continuous += seconds;
        }
        else _continuous = 0;

        if (present != _tonePresent)
        {
            _tonePresent = present;
            _transitions.Enqueue(_elapsed);
        }
        while (_transitions.Count > 0 && _elapsed - _transitions.Peek() > 6) _transitions.Dequeue();

        if (_elapsed - _lastStatus >= 1)
        {
            _lastStatus = _elapsed;
            StatusChanged?.Invoke(_lastResult is { Mode: DecodeMode.CW } cw
                ? L.F("CW aktiv · {0:0} Hz · {1} WPM · automatische Nachführung", cw.PrimaryFrequency, cw.CwWpm)
                : present
                    ? L.F("Analysiere Audiosignal · stärkste Komponente {0:0} Hz · {1} Pegelwechsel", peakFrequency, _transitions.Count)
                    : L.T("Analysiere Audiosignal · warte auf verwertbares Signal"));
        }
        if (_elapsed < 2) return;

        if (_cwFrequencyHint is double selectedFrequency &&
            TryDetectCw(selectedFrequency, out var selectedCwFrequency, out var selectedCwWpm, out var selectedCwQuality))
        {
            var selectedConfidence = Math.Clamp((int)Math.Round(76 + selectedCwQuality * 20), 76, 97);
            Emit(new AutoDetectionResult(DecodeMode.CW, selectedConfidence,
                L.F("CW ausgewählt · Filter {0:0} Hz / 50 Hz · Tempo {1} WPM", selectedCwFrequency, selectedCwWpm),
                selectedCwFrequency, 0, "Auto (VIS)", selectedCwWpm));
            return;
        }
        var peaks = FindHistogramPeaks(maximumFrequency);
        if (_defaults.CwAutoTune)
        {
            if (!_cwFrequencyHint.HasValue && _elapsed >= 4 && peaks.Count > 0) TryEmitCw(peaks[0].Frequency);
            return;
        }
        // RTTY keeps one of its two tones continuously keyed. Requiring a stable
        // continuous signal prevents CW spectral side-lobes from looking like a
        // standard 170 Hz Mark/Space pair.
        var dominantPeaks = FindDominantPeaks(maximumFrequency);
        if (dominantPeaks.Count >= 2)
        {
            var pair = (from first in dominantPeaks
                        from second in dominantPeaks
                        where first.Frequency < second.Frequency
                        where !_cwFrequencyHint.HasValue || Math.Abs((first.Frequency + second.Frequency) / 2 - _cwFrequencyHint.Value) <= 120
                        let shift = second.Frequency - first.Frequency
                        where shift is >= 70 and <= 1000
                        let standardDistance = new[] { 85.0, 170.0, 425.0, 450.0, 850.0 }.Min(value => Math.Abs(value - shift))
                        where standardDistance <= 55
                        let score = Math.Min(first.Weight, second.Weight) * (1 + 1 / (1 + standardDistance / 35))
                        orderby score descending
                        select (Space: first, Mark: second, Shift: shift, StandardDistance: standardDistance)).FirstOrDefault();
            var weaker = Math.Min(pair.Space.Weight, pair.Mark.Weight);
            var stronger = Math.Max(pair.Space.Weight, pair.Mark.Weight);
            if (weaker >= 2 && weaker >= stronger * .06 && IsKeyedFsk(pair.Mark.Frequency, pair.Space.Frequency))
            {
                var mark = pair.Mark.Frequency;
                var space = pair.Space.Frequency;
                var ratio = weaker / stronger;
                if (_rttyFirstSeen < 0) _rttyFirstSeen = _elapsed;
                // Ändert sich das Tonpaar deutlich, ist es ein anderes Signal: Baud und Polarität neu bestimmen.
                // Schwelle über zwei Histogrammbins (≈ 20 Hz), damit Bin-Springen das Einrasten nicht aufhebt.
                var signalChanged = Math.Abs(mark - _lastPolarityMark) >= 45 || Math.Abs(pair.Shift - _lastPolarityShift) >= 45;
                if (signalChanged)
                {
                    _rttyBaud = _rttyBaudCandidate = null;
                    _rttyPolarity = null;
                    _rttyFirstSeen = _elapsed;
                }
                // Solange Baud oder Polarität offen sind, alle 0,5 s prüfen, danach nur noch bei Signalwechsel.
                var probeDue = signalChanged || ((_rttyPolarity is null || _rttyBaud is null) && _elapsed - _lastPolarityProbe >= .5);
                // Baudrate aus den Bitlängen messen und dann festhalten (Einrasten statt Springen).
                // Übernommen wird erst, wenn zwei aufeinanderfolgende Messungen übereinstimmen.
                if (probeDue && _rttyBaud is null)
                {
                    var measured = RttyBaudEstimator.Estimate(_cwAudio.ToArray(), _sampleRate, mark, pair.Shift);
                    if (measured is not null && measured == _rttyBaudCandidate)
                    {
                        // Wurde die Polarität mit einer anderen Baudrate bestimmt, neu prüfen.
                        if (Math.Abs(measured.Value - _lastPolarityBaud) >= .5) _rttyPolarity = null;
                        _rttyBaud = measured;
                    }
                    _rttyBaudCandidate = measured;
                }
                // Bis zur Bestätigung gilt die letzte Einzelmessung, sonst die Vorgabe bzw. das DWD-Profil.
                var baud = _rttyBaud ?? _rttyBaudCandidate ?? DetectRttyBaud(pair.Shift);
                if (probeDue)
                {
                    _lastPolarityProbe = _elapsed;
                    _lastPolarityMark = mark;
                    _lastPolarityShift = pair.Shift;
                    _lastPolarityBaud = baud;
                    var recentSampleCount = Math.Min(_cwAudio.Count, _sampleRate * 4);
                    var audio = _cwAudio.GetRange(_cwAudio.Count - recentSampleCount, recentSampleCount).ToArray();
                    var polarity = RttyPolarityDetector.Detect(audio, _sampleRate, mark, pair.Shift, baud);
                    // Einmal sicher erkannte Polarität bleibt, bis sich das Signal ändert.
                    if (polarity.Reverse.HasValue && _rttyPolarity is null) _rttyPolarity = polarity.Reverse;
                }
                // Erst melden, wenn Rahmen und Polarität belastbar sind; sonst würde der Decoder mit falscher
                // Polarität starten. Der Vorlaufpuffer der Engine dekodiert den Anfang danach nach.
                // Ebenso muss eine Baudmessung vorliegen. Rückfall auf die Vorgaben, wenn nach 6 s nichts sicher ist.
                if ((_rttyPolarity is null || (_rttyBaud ?? _rttyBaudCandidate) is null) && _elapsed - _rttyFirstSeen < 6) return;
                // Bei weiter Shift (≥ 600 Hz) sieht schwarz-weißes FAX wie FSK aus: nur mit gemessenem Bittakt melden.
                if (pair.Shift >= 600 && (_rttyBaud ?? _rttyBaudCandidate) is null) return;
                var reverse = _rttyPolarity ?? _defaults.RttyReverse;
                // Unequal tone occupancy is normal in Baudot text, so confidence
                // must not depend mainly on an even Mark/Space duty cycle. Reward
                // a persistent weaker tone and proximity to a standard shift.
                var stability = Math.Clamp(weaker / 6, 0, 1);
                var confidence = Math.Clamp((int)Math.Round(
                    72 + 8 * stability + 10 / (1 + pair.StandardDistance / 35)), 72, 96);
                Emit(new AutoDetectionResult(DecodeMode.RTTY, confidence,
                    L.F("RTTY erkannt · Mark {0:0} Hz · Space {1:0} Hz · Shift {2:0} Hz · {3:0.##} Baud", mark, space, mark - space, baud) +
                    (reverse ? " · " + L.T("Mark/Space umgekehrt") : ""),
                    mark, space, RttyBaud: baud, RttyReverse: reverse));
                return;
            }
        }

        // WSPR vor CW prüfen: ein Dauersignal im WSPR-Fenster ist kein getastetes CW. Es bleibt ein Kandidat,
        // bestätigt ist erst ein Decode.
        if (_continuous >= 8 && peaks.Count > 0 && Math.Abs(peaks[0].Frequency - _defaults.WsprCenterFrequency) <= _defaults.WsprSearchWidth / 2 &&
            !HasFmSpread(maximumFrequency))
        {
            Emit(new AutoDetectionResult(DecodeMode.WSPR, 72,
                L.F("WSPR-Kandidat · kontinuierliches Schmalbandsignal bei {0:0} Hz", peaks[0].Frequency),
                peaks[0].Frequency));
            return;
        }

        // Give a weaker alternating FSK tone time to accumulate before a
        // single keyed RTTY tone can be mistaken for Morse code.
        if (!_cwFrequencyHint.HasValue && _elapsed >= 4 && peaks.Count > 0 && TryEmitCw(peaks[0].Frequency)) return;

        if (_continuous >= 10 && peaks.Count >= 3)
        {
            var occupied = peaks.Take(6).Max(item => item.Frequency) - peaks.Take(6).Min(item => item.Frequency);
            // FAX belegt rund 800 Hz (1500–2300 Hz); mehrere WSPR-Stationen im 200-Hz-Fenster sind kein FAX.
            var allInWsprWindow = peaks.Take(6).All(item =>
                Math.Abs(item.Frequency - _defaults.WsprCenterFrequency) <= _defaults.WsprSearchWidth / 2 + 25);
            if (occupied >= 400 && !allInWsprWindow && HasFmSpread(maximumFrequency))
            {
                var carrier = peaks.Take(6).Average(item => item.Frequency);
                Emit(new AutoDetectionResult(DecodeMode.FAX, 68,
                    L.F("FAX-Kandidat · FM-Bereich um {0:0} Hz", carrier), carrier));
            }
        }
    }

    private bool TryEmitCw(double peakFrequency)
    {
        if (!TryDetectCw(peakFrequency, out var frequency, out var wpm, out var quality)) return false;
        var confidence = Math.Clamp((int)Math.Round(72 + quality * 22), 72, 96);
        Emit(new AutoDetectionResult(DecodeMode.CW, confidence,
            L.F("CW erkannt · Ton {0:0} Hz · Tempo {1} WPM", frequency, wpm),
            frequency, 0, "Auto (VIS)", wpm));
        return true;
    }

    /// <summary>
    /// RTTY tastet zwischen zwei Tönen um: Ist der eine an, ist der andere aus (negative Korrelation der Pegel).
    /// Zwei unabhängige Dauersignale (z. B. zwei WSPR-Stationen im Abstand einer Shift) zeigen das nicht.
    /// </summary>
    private bool IsKeyedFsk(double mark, double space)
    {
        if (_elapsed - _fskCheckTime < .5 && Math.Abs(mark - _fskCheckMark) < 45 && Math.Abs(space - _fskCheckSpace) < 45)
            return _fskKeyed;
        _fskCheckTime = _elapsed;
        _fskCheckMark = mark;
        _fskCheckSpace = space;
        var count = Math.Min(_cwAudio.Count, _sampleRate * 3);
        var audio = _cwAudio.GetRange(_cwAudio.Count - count, count).ToArray();
        var window = Math.Max(32, (int)(_sampleRate * .015));
        var a = new List<double>();
        var b = new List<double>();
        for (var offset = 0; offset + window <= audio.Length; offset += window)
        {
            var part = audio.AsSpan(offset, window).ToArray();
            a.Add(ToneLevel(part, mark));
            b.Add(ToneLevel(part, space));
        }
        _fskKeyed = a.Count >= 20 && Correlation(a, b) <= -.25;
        return _fskKeyed;
    }

    private static double Correlation(List<double> a, List<double> b)
    {
        var meanA = a.Average();
        var meanB = b.Average();
        double ab = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Count; i++)
        {
            ab += (a[i] - meanA) * (b[i] - meanB);
            aa += (a[i] - meanA) * (a[i] - meanA);
            bb += (b[i] - meanB) * (b[i] - meanB);
        }
        return aa <= 0 || bb <= 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    /// <summary>
    /// FAX ist frequenzmoduliert: Die jeweils stärkste Frequenz wandert mit dem Bildinhalt über 1500–2300 Hz.
    /// Ein reiner (weißer) Träger mit HF-Störungen bleibt dagegen bei einer Frequenz, auch wenn das Spektrum
    /// daneben Rauschspitzen zeigt. Verlangt: höchstens 70 % der Dominanz-Historie in ±60 Hz um den Hauptwert
    /// und eine Streuung (10.–90. Perzentil) von mindestens 300 Hz.
    /// </summary>
    private bool HasFmSpread(double maximumFrequency)
    {
        var total = _dominantHistogram.Sum();
        if (total <= 0) return false;
        var binWidth = maximumFrequency / _dominantHistogram.Length;
        var top = Array.IndexOf(_dominantHistogram, _dominantHistogram.Max());
        var span = Math.Max(1, (int)Math.Ceiling(60 / binWidth));
        double near = 0;
        for (var i = Math.Max(0, top - span); i <= Math.Min(_dominantHistogram.Length - 1, top + span); i++) near += _dominantHistogram[i];
        if (near / total > .7) return false;
        double cumulative = 0;
        double? low = null, high = null;
        for (var i = 0; i < _dominantHistogram.Length; i++)
        {
            cumulative += _dominantHistogram[i];
            if (low is null && cumulative >= total * .1) low = i * binWidth;
            if (high is null && cumulative >= total * .9) high = i * binWidth;
        }
        return high - low >= 300;
    }

    private double DetectRttyBaud(double shift)
    {
        // Maritime weather services such as DWD use 50 baud with a 425/450 Hz
        // shift. A 170 Hz signal is ambiguous, so retain the configured amateur
        // RTTY rate unless a distinctive profile was found.
        if (shift is >= 350 and <= 550) return 50;
        return _defaults.RttyBaud;
    }

    private bool TryDetectCw(double coarseFrequency, out double frequency, out int wpm, out double quality)
    {
        frequency = coarseFrequency;
        wpm = 0;
        quality = 0;
        if (_cwAudio.Count < _sampleRate * 2) return false;

        var audio = _cwAudio.ToArray();
        var refineStart = Math.Max(0, audio.Length - _sampleRate * 5);
        var refine = audio[refineStart..];
        frequency = Enumerable.Range(-6, 13)
            .Select(step => Math.Clamp(coarseFrequency + step * 5.0, 100, Math.Min(3000, _sampleRate / 2.0 - 200)))
            .OrderByDescending(candidate => ToneLevel(refine, candidate))
            .First();
        var detectedFrequency = frequency;

        var windowSamples = Math.Max(40, _sampleRate / 100); // 10 ms
        var runs = new List<(bool Tone, double Duration)>();
        var levels = new List<double>();
        var envelopes = new List<double>();
        bool? previous = null;
        double duration = 0;
        for (var offset = 0; offset + windowSamples <= audio.Length; offset += windowSamples)
        {
            var window = audio.AsSpan(offset, windowSamples).ToArray();
            var peak = new[] { -20.0, -10.0, 0.0, 10.0, 20.0 }
                .Max(delta => ToneLevel(window, detectedFrequency + delta));
            var reference = new[] { -200.0, -150.0, 150.0, 200.0 }
                .Where(delta => detectedFrequency + delta > 30 && detectedFrequency + delta < _sampleRate / 2.0)
                .Select(delta => ToneLevel(window, detectedFrequency + delta))
                .DefaultIfEmpty(0).Average();
            levels.Add(peak);
            double energy = 0;
            foreach (var value in window) energy += (double)value * value;
            envelopes.Add(Math.Sqrt(energy / window.Length));
            var tone = peak >= .0012 && peak >= reference * 2.15;
            if (previous == tone) duration += 10;
            else
            {
                if (previous.HasValue) runs.Add((previous.Value, duration));
                previous = tone;
                duration = 10;
            }
        }
        if (previous.HasValue) runs.Add((previous.Value, duration));
        if (runs.Count > 2) { runs.RemoveAt(0); runs.RemoveAt(runs.Count - 1); }

        var keyedRuns = runs.Where(run => run.Tone && run.Duration >= 15 && run.Duration <= 900).ToArray();
        if (keyedRuns.Length < 5) return false;

        // Getastetes CW hat echte Pausen: zwischen Ton und Pause liegen deutlich mehr als 15 dB. Ein Dauersignal
        // (WSPR, Träger) mit Fading oder Rauschen schwankt nur – das darf nicht als CW gelten.
        var sorted = levels.OrderBy(value => value).ToList();
        var onLevel = sorted[(int)(sorted.Count * .85)];
        var offLevel = sorted[(int)(sorted.Count * .15)];
        if (onLevel < offLevel * 6) return false;
        // Mindestens vier echte Pausen (≥ 30 ms deutlich unter dem Tonpegel) – ein einzelner Signalbeginn reicht nicht.
        var deepGaps = 0;
        var gapLength = 0;
        foreach (var level in levels)
        {
            if (level < onLevel / 6) { gapLength++; continue; }
            if (gapLength >= 3) deepGaps++;
            gapLength = 0;
        }
        if (deepGaps < 4) return false;
        // Bei CW verschwindet in den Pausen das ganze Signal. Bei FM (FAX, SSTV, FSK) wandert nur die Frequenz
        // weg und der Gesamtpegel bleibt – das ist kein CW.
        var gapEnvelope = Enumerable.Range(0, levels.Count).Where(i => levels[i] < onLevel / 6).Select(i => envelopes[i]).DefaultIfEmpty(0).Average();
        var toneEnvelope = Enumerable.Range(0, levels.Count).Where(i => levels[i] >= onLevel / 2).Select(i => envelopes[i]).DefaultIfEmpty(0).Average();
        if (toneEnvelope < gapEnvelope * 2) return false;

        var bestUnit = 0.0;
        var bestError = double.MaxValue;
        for (var unit = 20.0; unit <= 240; unit += 1)
        {
            double error = 0;
            var used = 0;
            foreach (var run in runs.Where(run => run.Duration >= 15 && run.Duration <= 1800))
            {
                var multiples = run.Tone ? new[] { 1.0, 3.0 } : new[] { 1.0, 3.0, 7.0 };
                var normalized = run.Duration / unit;
                var nearest = multiples.MinBy(value => Math.Abs(normalized - value));
                var relative = Math.Abs(normalized - nearest) / nearest;
                error += Math.Min(1.5, relative * relative);
                used++;
            }
            if (used == 0) continue;
            error /= used;
            if (error < bestError) { bestError = error; bestUnit = unit; }
        }
        if (bestUnit <= 0 || bestError > .18) return false;

        wpm = Math.Clamp((int)Math.Round(1200 / bestUnit), 5, 60);
        quality = Math.Clamp((1 - bestError / .18) * .7 + Math.Min(1, keyedRuns.Length / 14.0) * .3, 0, 1);
        return true;
    }

    private double ToneLevel(short[] samples, double frequency)
    {
        var omega = 2 * Math.PI * frequency / _sampleRate;
        var coeff = 2 * Math.Cos(omega);
        double q0, q1 = 0, q2 = 0;
        foreach (var value in samples)
        {
            q0 = value + coeff * q1 - q2;
            q2 = q1;
            q1 = q0;
        }
        var power = q1 * q1 + q2 * q2 - coeff * q1 * q2;
        return Math.Sqrt(Math.Max(0, power)) * 2 / samples.Length / short.MaxValue;
    }

    private List<(double Frequency, double Weight)> FindHistogramPeaks(double maximumFrequency)
    {
        var result = new List<(double, double)>();
        for (var i = 1; i < _histogram.Length - 1; i++)
            if (_histogram[i] > 1 && _histogram[i] >= _histogram[i - 1] && _histogram[i] >= _histogram[i + 1])
                result.Add(((i + .5) * maximumFrequency / _histogram.Length, _histogram[i]));
        return result.OrderByDescending(item => item.Item2).Take(12).ToList();
    }

    private List<(double Frequency, double Weight)> FindDominantPeaks(double maximumFrequency)
    {
        var result = new List<(double, double)>();
        for (var i = 1; i < _dominantHistogram.Length - 1; i++)
            if (_dominantHistogram[i] > 1 && _dominantHistogram[i] >= _dominantHistogram[i - 1] &&
                _dominantHistogram[i] >= _dominantHistogram[i + 1])
                result.Add(((i + .5) * maximumFrequency / _dominantHistogram.Length, _dominantHistogram[i]));
        return result.OrderByDescending(item => item.Item2).Take(12).ToList();
    }

    private void Emit(AutoDetectionResult result)
    {
        // Hysterese beim Moduswechsel: Ein anderer Modus übernimmt erst, wenn er 3 s lang ununterbrochen
        // vorgeschlagen wird (VIS-Erkennung mit 99 % sofort). So springt die Anzeige nicht hin und her.
        if (_lastMode is not null && _lastMode != result.Mode && result.Confidence < 95)
        {
            if (_pendingMode != result.Mode) { _pendingMode = result.Mode; _pendingSince = _elapsed; return; }
            if (_elapsed - _pendingSince < 3) return;
        }
        _pendingMode = null;
        if (_lastMode == result.Mode)
        {
            var meaningfulCwChange = result.Mode == DecodeMode.CW && _lastResult is not null &&
                (Math.Abs(result.PrimaryFrequency - _lastResult.PrimaryFrequency) >= 15 ||
                 Math.Abs(result.CwWpm - _lastResult.CwWpm) >= 2);
            var crossedReliableThreshold = _lastResult is not null &&
                _lastResult.Confidence < 80 && result.Confidence >= 80;
            var confidenceImproved = _lastResult is not null &&
                result.Confidence >= _lastResult.Confidence + 3;
            var meaningfulRttyChange = result.Mode == DecodeMode.RTTY && _lastResult is not null &&
                // Hysterese: Histogrammbins sind ≈ 20 Hz breit; kleinere Sprünge starten den Decoder nicht neu.
                (Math.Abs(result.PrimaryFrequency - _lastResult.PrimaryFrequency) >= 45 ||
                 Math.Abs(result.SecondaryFrequency - _lastResult.SecondaryFrequency) >= 45 ||
                 Math.Abs(result.RttyBaud - _lastResult.RttyBaud) >= .5 ||
                 result.RttyReverse != _lastResult.RttyReverse);
            // Neues VIS mit anderem Format (z. B. Martin M1 -> Robot 36) muss die Anzeige nachziehen.
            var meaningfulSstvChange = result.Mode == DecodeMode.SSTV && _lastResult is not null &&
                result.SstvMode != _lastResult.SstvMode;
            if (!meaningfulSstvChange &&
                (!(meaningfulCwChange || crossedReliableThreshold || confidenceImproved || meaningfulRttyChange) ||
                 _elapsed - _lastEmission < 2)) return;
        }
        _lastMode = result.Mode;
        _lastResult = result;
        _lastEmission = _elapsed;
        StatusChanged?.Invoke(result.Summary);
        ModeDetected?.Invoke(result);
    }
}

/// <summary>
/// Misst die RTTY-Baudrate aus den Lauflängen des demodulierten Bitstroms. Lauflängen einer Tonart sind ganze
/// Vielfache der Bitdauer; die Läufe mit Stoppbit (1,5 Bit) liegen dazwischen, daher zählt die besser passende Seite.
/// </summary>
internal static class RttyBaudEstimator
{
    private static readonly double[] Candidates = [45.45, 50, 75];

    public static double? Estimate(short[] audio, int sampleRate, double mark, double shift)
    {
        if (audio.Length < sampleRate * 2) return null;
        var step = Math.Max(1, sampleRate / 2000); // 0,5 ms
        var window = Math.Max(16, (int)(sampleRate * .006));
        var markCoeff = 2 * Math.Cos(2 * Math.PI * mark / sampleRate);
        var spaceCoeff = 2 * Math.Cos(2 * Math.PI * (mark - shift) / sampleRate);
        var runsHigh = new List<double>();
        var runsLow = new List<double>();
        bool? state = null;
        var runStart = 0;
        double smooth = 0;
        for (var position = 0; position + window <= audio.Length; position += step)
        {
            var markLevel = Goertzel(audio, position, window, markCoeff);
            var spaceLevel = Goertzel(audio, position, window, spaceCoeff);
            var total = markLevel + spaceLevel;
            if (total <= 1e-9) continue;
            smooth += .5 * ((markLevel - spaceLevel) / total - smooth);
            bool? bit = smooth >= .2 ? true : smooth <= -.2 ? false : state;
            if (bit is null) continue;
            if (state is null) { state = bit; runStart = position; continue; }
            if (bit == state) continue;
            var runMs = (position - runStart) * 1000.0 / sampleRate;
            (state.Value ? runsHigh : runsLow).Add(runMs);
            state = bit;
            runStart = position;
        }
        // Der erste Lauf jeder Seite ist angeschnitten.
        if (runsHigh.Count > 0) runsHigh.RemoveAt(0);
        if (runsLow.Count > 0) runsLow.RemoveAt(0);
        if (runsHigh.Count + runsLow.Count < 24) return null;

        double? best = null;
        double bestError = double.MaxValue, secondError = double.MaxValue;
        foreach (var baud in Candidates)
        {
            var error = Math.Min(Fit(runsHigh, 1000 / baud), Fit(runsLow, 1000 / baud));
            if (error < bestError) { secondError = bestError; bestError = error; best = baud; }
            else if (error < secondError) secondError = error;
        }
        // Nur eindeutige Ergebnisse übernehmen.
        return bestError <= .03 && bestError <= secondError * .6 ? best : null;
    }

    /// <summary>Mittlerer quadratischer Abstand der Läufe vom nächsten ganzen Vielfachen (in Bitdauern).</summary>
    private static double Fit(List<double> runs, double bitMs)
    {
        var used = runs.Where(run => run >= bitMs * .6 && run <= bitMs * 6.5).ToList();
        if (used.Count < 8) return double.MaxValue;
        return used.Average(run =>
        {
            var bits = run / bitMs;
            var distance = bits - Math.Round(bits);
            return distance * distance;
        });
    }

    private static double Goertzel(short[] samples, int start, int length, double coefficient)
    {
        double q1 = 0, q2 = 0;
        for (var i = start; i < start + length; i++)
        {
            var q0 = samples[i] + coefficient * q1 - q2;
            q2 = q1;
            q1 = q0;
        }
        return Math.Sqrt(Math.Max(0, q1 * q1 + q2 * q2 - coefficient * q1 * q2));
    }
}
