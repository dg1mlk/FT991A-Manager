// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace Ft991aBackup.Digital;

internal sealed record SstvSettings(string Mode, int SyncToleranceHz, int FrequencyCorrectionHz, int SlantPpm);

internal sealed record SstvModeSpec(
    string Name, int VisCode, int Width, int Height, double SyncMs, SstvFamily Family,
    double ScanMs, double PorchMs = 0, double SeparatorMs = 0);

internal enum SstvFamily { Robot36, Robot72, Martin, Scottie, Pd }

internal sealed class SstvDecoder
{
    public static readonly SstvModeSpec[] Modes =
    [
        new("Robot 36", 8, 320, 240, 9, SstvFamily.Robot36, 88, 3, 4.5),
        new("Robot 72", 12, 320, 240, 9, SstvFamily.Robot72, 138, 3, 4.5),
        new("Martin M1", 44, 320, 256, 4.862, SstvFamily.Martin, 146.432, .572, .572),
        new("Martin M2", 40, 320, 256, 4.862, SstvFamily.Martin, 73.216, .572, .572),
        new("Scottie S1", 60, 320, 256, 9, SstvFamily.Scottie, 138.24, 0, 1.5),
        new("Scottie S2", 56, 320, 256, 9, SstvFamily.Scottie, 88.064, 0, 1.5),
        new("Scottie DX", 76, 320, 256, 9, SstvFamily.Scottie, 345.6, 0, 1.5),
        new("PD 120", 95, 640, 496, 20, SstvFamily.Pd, 121.6, 2.08),
        new("PD 160", 98, 512, 400, 20, SstvFamily.Pd, 195.584, 2.08),
        new("PD 180", 96, 640, 496, 20, SstvFamily.Pd, 182.4, 2.08),
        new("PD 240", 97, 640, 496, 20, SstvFamily.Pd, 244.48, 2.08)
    ];

    private readonly int _sampleRate;
    private readonly SstvSettings _settings;
    private readonly List<double> _line = [];
    private readonly Queue<double> _history = new();
    private SstvModeSpec? _mode;
    private double _oscillator, _i, _q, _lastPhase, _frequency = 1900;
    private bool _hasPhase, _sync, _havePreviousSync;
    private int _syncSamples, _syncStart, _lineNumber, _linePeriod;
    private long _samplesSinceRealSync;
    private byte[]? _robotY, _robotChroma;
    private byte[]? _scottieGreen, _scottieBlue;

    /// <summary>
    /// Im Auto-Modus: ein per VIS gestartetes Bild läuft noch. Gilt nur, solange echte Zeilen-Syncs kommen
    /// (höchstens 3 s ohne Sync) – ein abgebrochenes Bild blockiert die übrige Auto-Erkennung nicht bis zum
    /// rechnerischen Bildende.
    /// </summary>
    internal bool IsReceivingImage => _mode is not null && _havePreviousSync &&
        _samplesSinceRealSync < _sampleRate * 3 &&
        _settings.Mode.StartsWith("Auto", StringComparison.OrdinalIgnoreCase);

    public event Action<string>? StatusChanged;
    public event Action<string, int, int>? ImageStarted;
    public event Action<int, byte[]>? LineReady;
    public event Action<string>? ModeIdentified;

    public SstvDecoder(int sampleRate, SstvSettings settings)
    {
        _sampleRate = sampleRate;
        _settings = settings;
        if (!settings.Mode.StartsWith("Auto", StringComparison.OrdinalIgnoreCase))
            _mode = Modes.FirstOrDefault(mode => mode.Name == settings.Mode) ?? Modes[0];
    }

    public void Process(short[] samples)
    {
        foreach (var sample in samples)
        {
            var frequency = Demodulate(sample) - _settings.FrequencyCorrectionHz;
            _samplesSinceRealSync++;
            _history.Enqueue(frequency);
            while (_history.Count > _sampleRate) _history.Dequeue();
            // Ohne Modus wird keine Zeile gebraucht (VIS nutzt _history); sonst höchstens vier Zeilendauern
            // puffern – ein Dauerträger oder ein Bildende ohne Syncs darf den Speicher nicht füllen.
            if (_mode is null) _line.Clear();
            else
            {
                var limit = 4 * Math.Max(_linePeriod, ExpectedLinePeriod(_mode));
                if (_line.Count >= limit)
                {
                    var drop = _line.Count - limit / 2;
                    _line.RemoveRange(0, drop);
                    _syncStart = Math.Max(0, _syncStart - drop);
                }
            }
            _line.Add(frequency);

            // Schwungrad: bleibt ein Zeilen-Sync aus (Bildende, Fading), wird die Zeile nach der
            // zuletzt gemessenen Zeilendauer trotzdem ausgewertet.
            if (_havePreviousSync && _mode is not null && _linePeriod > 0 && !_sync &&
                _line.Count >= _linePeriod * 1.15 && _lineNumber < _mode.Height)
            {
                DecodeLine(_line.GetRange(0, _linePeriod).ToArray());
                _line.RemoveRange(0, _linePeriod);
                if (RearmIfComplete()) continue;
            }

            var syncNow = Math.Abs(frequency - 1200) <= _settings.SyncToleranceHz;
            if (syncNow)
            {
                if (!_sync) { _sync = true; _syncSamples = 0; _syncStart = _line.Count - 1; }
                _syncSamples++;
                continue;
            }
            if (!_sync) continue;

            var syncMs = _syncSamples * 1000.0 / _sampleRate;
            _sync = false;
            var modeBeforeVis = _mode;
            if (_mode is null) TryDetectVis();
            if (modeBeforeVis is null && _mode is not null)
            {
                // The VIS stop bit is followed directly by the first sync pulse (1200 Hz as well),
                // so this sync run already ended with the first line sync: start the image now.
                _line.Clear();
                _line.Add(frequency);
                _havePreviousSync = true;
                _lineNumber = 0;
                _samplesSinceRealSync = 0;
                _scottieGreen = _scottieBlue = null;
                _linePeriod = ExpectedLinePeriod(_mode);
                ImageStarted?.Invoke(_mode.Name, _mode.Width, _mode.Height);
                StatusChanged?.Invoke(L.F("{0} erkannt – Bildempfang läuft", _mode.Name));
                continue;
            }
            if (_mode is null || syncMs < _mode.SyncMs * .55 || syncMs > _mode.SyncMs * 1.4) continue;
            _samplesSinceRealSync = 0;

            if (_havePreviousSync && _syncStart > 0)
            {
                var expected = ExpectedLinePeriod(_mode);
                if (_syncStart > expected * .8 && _syncStart < expected * 1.2) _linePeriod = _syncStart;
                DecodeLine(_line.GetRange(0, _syncStart).ToArray());
                if (RearmIfComplete()) continue;
            }
            else
            {
                _havePreviousSync = true;
                _lineNumber = 0;
                _scottieGreen = _scottieBlue = null;
                _linePeriod = ExpectedLinePeriod(_mode);
                ImageStarted?.Invoke(_mode.Name, _mode.Width, _mode.Height);
                StatusChanged?.Invoke(L.F("{0} erkannt – Bildempfang läuft", _mode.Name));
            }
            _line.Clear();
            _line.Add(frequency);
        }
    }

    /// <summary>
    /// Im Auto-Modus nach der letzten Bildzeile wieder auf ein neues VIS warten, damit ein zweites Bild
    /// (auch im selben Modus) erkannt wird. Bei fest eingestelltem Modus bleibt das Verhalten unverändert.
    /// </summary>
    /// <summary>
    /// Gibt eine Zeile aus und zählt weiter – auch ohne Abonnenten. (Mit LineReady?.Invoke(_lineNumber++, …)
    /// würde der Zähler ohne Abonnenten nicht erhöht, z. B. im SSTV-Probe der Auto-Erkennung.)
    /// </summary>
    private void EmitLine(byte[] pixels)
    {
        LineReady?.Invoke(_lineNumber, pixels);
        _lineNumber++;
    }

    private bool RearmIfComplete()
    {
        if (_mode is null || _lineNumber < _mode.Height ||
            !_settings.Mode.StartsWith("Auto", StringComparison.OrdinalIgnoreCase)) return false;
        StatusChanged?.Invoke(L.F("{0}: Bild vollständig – warte auf nächstes VIS", _mode.Name));
        _mode = null;
        _havePreviousSync = false;
        _sync = false;
        _linePeriod = 0;
        _line.Clear();
        return true;
    }

    private double Demodulate(short sample)
    {
        var x = sample / 32768.0;
        _oscillator += 2 * Math.PI * 1900 / _sampleRate;
        if (_oscillator >= 2 * Math.PI) _oscillator -= 2 * Math.PI;
        // A narrow complex low-pass suppresses the sum-frequency component of the
        // real input before the phase-difference FM discriminator is evaluated.
        const double alpha = .03;
        _i += alpha * (x * Math.Cos(_oscillator) - _i);
        _q += alpha * (-x * Math.Sin(_oscillator) - _q);
        var phase = Math.Atan2(_q, _i);
        if (!_hasPhase) { _hasPhase = true; _lastPhase = phase; return 1900; }
        var delta = phase - _lastPhase;
        if (delta > Math.PI) delta -= 2 * Math.PI;
        if (delta < -Math.PI) delta += 2 * Math.PI;
        _lastPhase = phase;
        var instantaneous = 1900 + delta * _sampleRate / (2 * Math.PI);
        _frequency += .03 * (instantaneous - _frequency);
        return _frequency;
    }

    /// <summary>
    /// Sucht den VIS-Kopf (Vorspann 1900 Hz, Startbit 1200 Hz, 7 Datenbits 1100/1300 Hz, Parität, Stopbit)
    /// im letzten Audioabschnitt. Die Lage wird über die Kante Vorspann → Startbit bestimmt und nicht über das
    /// Ende des 1200-Hz-Laufs, denn an das Stopbit schließt sich je nach Modus ein 5–20 ms langer Zeilen-Sync an,
    /// und bei großer Sync-Toleranz zählen auch die Datenbits als „Sync“.
    /// </summary>
    private void TryDetectVis()
    {
        var values = _history.ToArray();
        var n = values.Length;
        if (n < Ms(450)) return;
        var prefix = new double[n + 1];
        for (var i = 0; i < n; i++) prefix[i + 1] = prefix[i] + values[i];
        double Mean(int from, int count)
        {
            from = Math.Clamp(from, 0, n - 1);
            var to = Math.Clamp(from + count, from + 1, n);
            return (prefix[to] - prefix[from]) / (to - from);
        }

        // Startbit-Beginn liegt ca. 300 ms (Start+7 Bits+Parität+Stop) plus Zeilen-Sync (bis ca. 30 ms) zurück.
        var best = -1; var bestError = double.MaxValue;
        for (var s = n - Ms(370); s <= n - Ms(290); s++)
        {
            if (s - Ms(60) < 0) continue;
            var leader = Mean(s - Ms(60), Ms(55));
            var startBit = Mean(s + Ms(4), Ms(22));
            var error = Math.Abs(leader - 1900) + Math.Abs(startBit - 1200);
            if (error < bestError) { bestError = error; best = s; }
        }
        if (best < 0 || bestError > 250) return;

        var code = 0; var ones = 0;
        for (var bit = 0; bit < 7; bit++)
        {
            var average = Mean(best + Ms(30 + bit * 30 + 6), Ms(18));
            if (Math.Abs(average - 1200) > 170) return;           // kein Datenbit
            if (average < 1200) { code |= 1 << bit; ones++; }
        }
        var parity = Mean(best + Ms(240 + 6), Ms(18));
        var stop = Mean(best + Ms(270 + 6), Ms(18));
        if (Math.Abs(stop - 1200) > 120) return;
        if (((ones + (parity < 1200 ? 1 : 0)) & 1) != 0) return;  // gerade Parität
        // Optional: zweiter Vorspann und 10-ms-Unterbrechung davor bestätigen (nur wenn noch im Puffer).
        if (best - Ms(320) >= 0 && Math.Abs(Mean(best - Ms(290), Ms(200)) - 1900) > 200) return;

        _mode = Modes.FirstOrDefault(mode => mode.VisCode == code);
        if (_mode is not null)
        {
            StatusChanged?.Invoke($"VIS {code}: {_mode.Name}");
            ModeIdentified?.Invoke(_mode.Name);
        }
    }

    private bool Tone(double[] values, int start, int count, double expected) =>
        Math.Abs(Average(values, start, count) - expected) <= Math.Max(180, _settings.SyncToleranceHz);

    private static double Average(double[] values, int start, int count)
    {
        start = Math.Clamp(start, 0, values.Length - 1);
        count = Math.Clamp(count, 1, values.Length - start);
        double sum = 0;
        for (var i = start; i < start + count; i++) sum += values[i];
        return sum / count;
    }

    /// <summary>Nominale Dauer von Sync zu Sync in Samples (Robot 36/PD: ein Sync je Segment).</summary>
    private int ExpectedLinePeriod(SstvModeSpec mode)
    {
        var ms = mode.Family switch
        {
            SstvFamily.Robot36 => mode.SyncMs + mode.PorchMs + mode.ScanMs + mode.SeparatorMs + 1.5 + 44,
            SstvFamily.Robot72 => mode.SyncMs + mode.PorchMs + mode.ScanMs + 2 * (mode.SeparatorMs + 1.5 + 69),
            SstvFamily.Martin => mode.SyncMs + mode.PorchMs + 3 * mode.ScanMs + 2 * mode.SeparatorMs,
            SstvFamily.Scottie => mode.SyncMs + 3 * (mode.SeparatorMs + mode.ScanMs),
            _ => mode.SyncMs + mode.PorchMs + 4 * mode.ScanMs
        };
        return Ms(ms);
    }

    private int Ms(double value) => Math.Max(1, (int)Math.Round(value * _sampleRate / 1000.0));

    private void DecodeLine(double[] values)
    {
        if (_mode is null || _lineNumber >= _mode.Height) return;
        var scale = 1 + _settings.SlantPpm / 1_000_000.0;
        var cursor = 0.0;
        byte[] Read(double duration)
        {
            var pixels = new byte[_mode.Width];
            var length = duration * scale * _sampleRate / 1000.0;
            for (var x = 0; x < pixels.Length; x++)
            {
                var index = Math.Clamp((int)Math.Round(cursor + (x + .5) * length / pixels.Length), 0, values.Length - 1);
                pixels[x] = ToByte(values[index]);
            }
            cursor += length;
            return pixels;
        }
        void Skip(double duration) => cursor += duration * scale * _sampleRate / 1000.0;

        try
        {
            switch (_mode.Family)
            {
                case SstvFamily.Robot36:
                    Skip(_mode.PorchMs);
                    var y36 = Read(_mode.ScanMs);
                    Skip(_mode.SeparatorMs + 1.5);
                    var chroma36 = Read(44);
                    if ((_lineNumber & 1) == 0) { _robotY = y36; _robotChroma = chroma36; }
                    else if (_robotY is not null && _robotChroma is not null)
                    {
                        LineReady?.Invoke(_lineNumber - 1, Yuv(_robotY, chroma36, _robotChroma));
                        LineReady?.Invoke(_lineNumber, Yuv(y36, chroma36, _robotChroma));
                    }
                    _lineNumber++;
                    break;
                case SstvFamily.Robot72:
                    Skip(_mode.PorchMs);
                    var y72 = Read(_mode.ScanMs);
                    Skip(_mode.SeparatorMs + 1.5);
                    var v72 = Read(69);
                    Skip(_mode.SeparatorMs + 1.5);
                    var u72 = Read(69);
                    EmitLine(Yuv(y72, u72, v72));
                    break;
                case SstvFamily.Martin:
                    Skip(_mode.PorchMs);
                    var green = Read(_mode.ScanMs); Skip(_mode.SeparatorMs);
                    var blue = Read(_mode.ScanMs); Skip(_mode.SeparatorMs);
                    var red = Read(_mode.ScanMs);
                    EmitLine(Rgb(red, green, blue));
                    break;
                case SstvFamily.Scottie:
                    // Scottie-Zeile: Sep G Sep B Sync Sep R. Ein Segment von Sync zu Sync enthält daher
                    // Rot der Zeile n und Grün/Blau der Zeile n+1. Grün/Blau werden bis zum passenden Rot gepuffert.
                    if (values.Length < ExpectedLinePeriod(_mode) * .8)
                    {
                        // Erstes Segment nach dem Start-Sync: nur Grün und Blau der ersten Zeile.
                        Skip(_mode.SeparatorMs);
                        _scottieGreen = Read(_mode.ScanMs); Skip(_mode.SeparatorMs);
                        _scottieBlue = Read(_mode.ScanMs);
                        break;
                    }
                    Skip(_mode.SeparatorMs);
                    var sr = Read(_mode.ScanMs); Skip(_mode.SeparatorMs);
                    var sg = Read(_mode.ScanMs); Skip(_mode.SeparatorMs);
                    var sb = Read(_mode.ScanMs);
                    if (_scottieGreen is not null && _scottieBlue is not null)
                        EmitLine(Rgb(sr, _scottieGreen, _scottieBlue));
                    _scottieGreen = sg;
                    _scottieBlue = sb;
                    break;
                case SstvFamily.Pd:
                    Skip(_mode.PorchMs);
                    var yEven = Read(_mode.ScanMs);
                    var pv = Read(_mode.ScanMs);
                    var pu = Read(_mode.ScanMs);
                    var yOdd = Read(_mode.ScanMs);
                    EmitLine(Yuv(yEven, pu, pv));
                    if (_lineNumber < _mode.Height) EmitLine(Yuv(yOdd, pu, pv));
                    break;
            }
        }
        catch (ArgumentOutOfRangeException) { }
    }

    private static byte ToByte(double frequency) => (byte)Math.Clamp((int)Math.Round((frequency - 1500) * 255 / 800), 0, 255);

    private static byte[] Rgb(byte[] r, byte[] g, byte[] b)
    {
        var result = new byte[r.Length * 3];
        for (var x = 0; x < r.Length; x++) { result[x * 3] = r[x]; result[x * 3 + 1] = g[x]; result[x * 3 + 2] = b[x]; }
        return result;
    }

    private static byte[] Yuv(byte[] y, byte[] u, byte[] v)
    {
        var result = new byte[y.Length * 3];
        for (var x = 0; x < y.Length; x++)
        {
            var ui = u[Math.Min(u.Length - 1, x * u.Length / y.Length)] - 128;
            var vi = v[Math.Min(v.Length - 1, x * v.Length / y.Length)] - 128;
            result[x * 3] = Clamp(y[x] + 1.402 * vi);
            result[x * 3 + 1] = Clamp(y[x] - .344136 * ui - .714136 * vi);
            result[x * 3 + 2] = Clamp(y[x] + 1.772 * ui);
        }
        return result;
    }

    /// <summary>
    /// Selbsttest ohne Hardware: VIS-Kopf + zwei Robot-72-Zeilen, automatische Moduserkennung bei
    /// kleiner und großer Sync-Toleranz sowie bei 12 kHz und 48 kHz. Liefert "OK" oder eine Fehlerbeschreibung.
    /// </summary>
    internal static string SelfTest()
    {
        foreach (var (rate, tolerance) in new[] { (44100, 160), (44100, 60), (12000, 160), (48000, 190) })
        {
            var signal = new List<short>();
            double phase = 0;
            void Tone(double frequency, double ms)
            {
                var count = (int)Math.Round(rate * ms / 1000);
                for (var i = 0; i < count; i++)
                {
                    phase += 2 * Math.PI * frequency / rate;
                    signal.Add((short)(Math.Sin(phase) * 20000));
                }
            }
            void Robot72Line()
            {
                Tone(1200, 9); Tone(1500, 3); Tone(1900, 138);
                Tone(1500, 4.5); Tone(1900, 1.5); Tone(1900, 69);
                Tone(1500, 4.5); Tone(1900, 1.5); Tone(1900, 69);
            }
            Tone(1500, 50);
            Tone(1900, 300); Tone(1200, 10); Tone(1900, 300); Tone(1200, 30);
            var vis = 12; var ones = 0;
            for (var bit = 0; bit < 7; bit++)
            {
                var one = (vis >> bit & 1) == 1;
                if (one) ones++;
                Tone(one ? 1100 : 1300, 30);
            }
            Tone((ones & 1) == 1 ? 1100 : 1300, 30);
            Tone(1200, 30);
            for (var line = 0; line < 4; line++) Robot72Line();
            Tone(1500, 20);

            var decoder = new SstvDecoder(rate, new SstvSettings("Auto (VIS)", tolerance, 0, 0));
            string? mode = null; var lines = 0;
            decoder.ModeIdentified += name => mode = name;
            decoder.LineReady += (_, rgb) => { if (rgb.Length == 320 * 3) lines++; };
            var samples = signal.ToArray();
            for (var offset = 0; offset < samples.Length; offset += 517)
                decoder.Process(samples.AsSpan(offset, Math.Min(517, samples.Length - offset)).ToArray());
            if (mode != "Robot 72" || lines < 3)
                return $"Auto-VIS {rate} Hz/Toleranz {tolerance}: Modus={mode ?? "-"}, Zeilen={lines}";
        }

        // Gegenprobe: Rauschen darf keinen VIS auslösen.
        var random = new Random(4711);
        var noise = new short[44100 * 5];
        for (var i = 0; i < noise.Length; i++) noise[i] = (short)((random.NextDouble() * 2 - 1) * 12000);
        var probe = new SstvDecoder(44100, new SstvSettings("Auto (VIS)", 160, 0, 0));
        string? falseMode = null;
        probe.ModeIdentified += name => falseMode = name;
        probe.Process(noise);
        return falseMode is null ? "OK" : $"Fehlalarm im Rauschen: {falseMode}";
    }

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
