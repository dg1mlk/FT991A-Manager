// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Ft991aBackup.Digital;

internal sealed record WsprSettings(int CenterFrequency, int SearchWidth, int MinimumSyncPercent, int StartToleranceMs);

/// <summary>Eine WSPR-Meldung (Typ 1: Rufzeichen, 4er-Locator, Leistung).</summary>
internal sealed record WsprSpot(DateTimeOffset Time, double AudioHz, double Dt, string Call, string Locator, int Dbm, int SyncPercent)
{
    /// <summary>Leistung in Watt aus dBm (37 dBm = 5 W).</summary>
    internal double Watts => Math.Pow(10, (Dbm - 30) / 10.0);

    internal static WsprSpot? Parse(DateTimeOffset time, double audioHz, double dt, int syncPercent, string message)
    {
        var p = message.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 3 || !int.TryParse(p[2], out var dbm)) return null;
        return new WsprSpot(time, audioHz, dt, p[0], p[1], dbm, syncPercent);
    }
}

internal sealed class WsprDecoder
{
    private const int BasebandRate = 375;
    private const int CycleSamples = BasebandRate * 120;
    private const int SymbolSamples = 256;
    private const int SymbolCount = 162;
    private const double ToneSpacing = 12000.0 / 8192.0;
    private const uint Polynomial1 = 0xf2d05351;
    private const uint Polynomial2 = 0xe4613c47;

    private static readonly byte[] Sync =
    [
        1,1,0,0,0,0,0,0,1,0,0,0,1,1,1,0,0,0,1,0,
        0,1,0,1,1,1,1,0,0,0,0,0,0,0,1,0,0,1,0,1,
        0,0,0,0,0,0,1,0,1,1,0,0,1,1,0,1,0,0,0,1,
        1,0,1,0,0,0,0,1,1,0,1,0,1,0,1,0,1,0,0,1,
        0,0,1,0,1,1,0,0,0,1,1,0,1,0,1,0,0,0,1,0,
        0,0,0,0,1,0,0,1,0,0,1,1,1,0,1,1,0,0,1,1,
        0,1,0,0,0,1,1,1,0,0,0,0,0,1,0,1,0,0,1,1,
        0,0,0,0,0,0,0,1,1,0,1,0,1,1,0,0,0,1,1,0,
        0,0
    ];

    private readonly int _sampleRate;
    private readonly WsprSettings _settings;
    private readonly double[] _real = new double[CycleSamples];
    private readonly double[] _imag = new double[CycleSamples];
    private readonly bool[] _filled = new bool[CycleSamples];
    private long _cycle = long.MinValue;
    private int _filledCount;
    private bool _announce;
    private int _minimumIndex = CycleSamples;
    private int _maximumIndex;
    private double _oscillator, _resamplePhase, _sumI, _sumQ;
    private int _sumCount;
    private readonly Biquad _i1, _i2, _q1, _q2;
    private int _decodeBusy;

    /// <summary>Für Datei-Wiedergabe und Tests: Zyklen synchron statt im Hintergrund auswerten.</summary>
    internal bool DecodeSynchronously { get; init; }

    public event Action<string>? TextDecoded;
    public event Action<string>? StatusChanged;
    public event Action<WsprSpot>? SpotDecoded;

    public WsprDecoder(int sampleRate, WsprSettings settings)
    {
        _sampleRate = sampleRate;
        _settings = settings;
        // Butterworth 4. Ordnung vor der Dezimierung auf 375 Hz: Rauschen und Nachbarsignale außerhalb
        // des Suchbereichs dürfen nicht in das WSPR-Band zurückgefaltet werden.
        var cutoff = Math.Clamp(settings.SearchWidth / 2.0 + 25, 60, 170);
        _i1 = new Biquad(sampleRate, cutoff, .541196100146197);
        _i2 = new Biquad(sampleRate, cutoff, 1.306562964876377);
        _q1 = new Biquad(sampleRate, cutoff, .541196100146197);
        _q2 = new Biquad(sampleRate, cutoff, 1.306562964876377);
    }

    internal static string SelfTest()
    {
        const int power = 37;
        var n = PackTestCall("K1ABC");
        var m = PackTestGrid("FN42", power);
        var message = ((ulong)n << 22) | m;
        if (!UnpackMessage(message, out var packedMessage) || !packedMessage.Contains("K1ABC FN42 37 dBm", StringComparison.Ordinal))
            return "Pack/Unpack: " + packedMessage;
        var convolutional = new byte[SymbolCount];
        uint state = 0;
        for (var index = 0; index < 81; index++)
        {
            var bit = index < 50 ? (int)((message >> (49 - index)) & 1) : 0;
            state = (state << 1) | (uint)bit;
            convolutional[index * 2] = (byte)Parity(state & Polynomial1);
            convolutional[index * 2 + 1] = (byte)Parity(state & Polynomial2);
        }
        var interleaved = new byte[SymbolCount];
        var p = 0;
        for (var i = 0; p < SymbolCount; i++)
        {
            var j = ReverseByte((byte)i);
            if (j < SymbolCount) interleaved[j] = convolutional[p++];
        }
        var perfectSoft = Deinterleave(interleaved.Select(bit => bit == 1 ? 10.0 : -10.0).ToArray());
        if (!DecodeConvolutional(perfectSoft, out var decodedBits, out _) || decodedBits != message)
            return $"FEC: {decodedBits:X13} != {message:X13}";

        var real = new double[CycleSamples];
        var imag = new double[CycleSamples];
        const int start = BasebandRate;
        const int baseBin = 8;
        double phase = 0;
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var tone = Sync[symbol] + 2 * interleaved[symbol];
            var frequency = (baseBin + tone) * ToneSpacing;
            for (var i = 0; i < SymbolSamples; i++)
            {
                var index = start + symbol * SymbolSamples + i;
                real[index] = Math.Cos(phase);
                imag[index] = Math.Sin(phase);
                phase += 2 * Math.PI * frequency / BasebandRate;
            }
        }
        var decoder = new WsprDecoder(44100, new WsprSettings(1500, 200, 35, 0));
        string? decoded = null;
        decoder.TextDecoded += text => decoded = text;
        WsprSpot? spot = null;
        decoder.SpotDecoded += s => spot = s;
        decoder.DecodeCycle(real, imag, 0);
        if (decoded?.Contains("K1ABC FN42 37 dBm", StringComparison.Ordinal) != true) return "Audio: " + decoded;
        return spot is { Call: "K1ABC", Locator: "FN42", Dbm: 37 } && Math.Abs(spot.Watts - 5.01) < 0.01 ? "OK" : "Liste: " + spot;
    }

    /// <summary>
    /// WSPR-Typ-1-Meldung (Rufzeichen, 4er-Locator, Leistung in dBm) → 162 Kanalsymbole (0–3).
    /// null bei ungültigem Rufzeichen, Locator oder Leistungswert (erlaubt: 0, 3, 7, 10 … 60 dBm).
    /// </summary>
    internal static byte[]? EncodeSymbols(string callsign, string locator, int dbm)
    {
        var call = callsign.Trim().ToUpperInvariant();
        var grid = locator.Trim().ToUpperInvariant();
        if (call.Length is < 3 or > 6 || grid.Length != 4 || dbm is < 0 or > 60 || (dbm % 10) is not (0 or 3 or 7)) return null;
        if (!char.IsAsciiDigit(call[2]) && char.IsAsciiDigit(call[1])) call = " " + call;
        call = call.PadRight(6);
        if (call.Length != 6 || !char.IsAsciiDigit(call[2])) return null;
        static bool AlnumOrSpace(char c) => c == ' ' || char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c);
        static bool LetterOrSpace(char c) => c == ' ' || char.IsAsciiLetterUpper(c);
        if (!AlnumOrSpace(call[0]) || !char.IsAsciiDigit(call[1]) && !char.IsAsciiLetterUpper(call[1]) ||
            !LetterOrSpace(call[3]) || !LetterOrSpace(call[4]) || !LetterOrSpace(call[5])) return null;
        if (grid[0] is < 'A' or > 'R' || grid[1] is < 'A' or > 'R' || !char.IsAsciiDigit(grid[2]) || !char.IsAsciiDigit(grid[3])) return null;
        static int Code(char value) => value == ' ' ? 36 : char.IsAsciiDigit(value) ? value - '0' : value - 'A' + 10;
        uint n = (uint)Code(call[0]);
        n = n * 36 + (uint)Code(call[1]);
        n = n * 10 + (uint)Code(call[2]);
        n = n * 27 + (uint)(Code(call[3]) - 10);
        n = n * 27 + (uint)(Code(call[4]) - 10);
        n = n * 27 + (uint)(Code(call[5]) - 10);
        var message = ((ulong)n << 22) | PackTestGrid(grid, dbm);
        var convolutional = new byte[SymbolCount];
        uint state = 0;
        for (var index = 0; index < 81; index++)
        {
            var bit = index < 50 ? (int)((message >> (49 - index)) & 1) : 0;
            state = (state << 1) | (uint)bit;
            convolutional[index * 2] = (byte)Parity(state & Polynomial1);
            convolutional[index * 2 + 1] = (byte)Parity(state & Polynomial2);
        }
        var symbols = new byte[SymbolCount];
        var p = 0;
        for (var i = 0; p < SymbolCount; i++)
        {
            var j = ReverseByte((byte)i);
            if (j < SymbolCount) symbols[j] = (byte)(Sync[j] + 2 * convolutional[p++]);
        }
        return symbols;
    }

    private static uint PackTestCall(string callsign)
    {
        var call = callsign.PadLeft(6);
        static int Code(char value) => value == ' ' ? 36 : char.IsDigit(value) ? value - '0' : value - 'A' + 10;
        uint n = (uint)Code(call[0]);
        n = n * 36 + (uint)Code(call[1]);
        n = n * 10 + (uint)Code(call[2]);
        n = n * 27 + (uint)(Code(call[3]) - 10);
        n = n * 27 + (uint)(Code(call[4]) - 10);
        return n * 27 + (uint)(Code(call[5]) - 10);
    }

    private static uint PackTestGrid(string grid, int power)
    {
        var a = grid[0] - 'A';
        var b = grid[1] - 'A';
        var c = grid[2] - '0';
        var d = grid[3] - '0';
        return (uint)(((179 - 10 * a - c) * 180 + 10 * b + d) * 128 + power + 64);
    }

    /// <summary>Live-Eingang: Zeitstempel aus der Systemuhr (NTP-Abgleich über SystemMonitor).</summary>
    public void Process(short[] samples) =>
        ProcessAt(samples, TimeSync.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - samples.Length / (double)_sampleRate);

    /// <summary>
    /// Verarbeitet Samples mit ausdrücklicher Startzeit des ersten Samples (Unix-Sekunden, UTC).
    /// Damit lassen sich Aufnahmen mit bekannter Slotzeit wiedergeben (Datei, Test).
    /// </summary>
    public void ProcessAt(short[] samples, double unixStartSeconds)
    {
        for (var n = 0; n < samples.Length; n++)
        {
            var value = samples[n] / 32768.0;
            _oscillator += 2 * Math.PI * _settings.CenterFrequency / _sampleRate;
            if (_oscillator >= 2 * Math.PI) _oscillator -= 2 * Math.PI;
            _sumI += _i2.Process(_i1.Process(value * Math.Cos(_oscillator)));
            _sumQ += _q2.Process(_q1.Process(-value * Math.Sin(_oscillator)));
            _sumCount++;
            _resamplePhase += BasebandRate;
            if (_resamplePhase < _sampleRate) continue;
            _resamplePhase -= _sampleRate;
            // Mittelwert über das Ausgabeintervall (Boxcar) als zweite Dezimierungsstufe.
            StoreBaseband(_sumI / _sumCount, _sumQ / _sumCount, unixStartSeconds + n / (double)_sampleRate);
            _sumI = _sumQ = 0;
            _sumCount = 0;
        }
    }

    /// <summary>Letzten Zyklus (Basisband) speichern, damit ein Fehlschlag nachträglich mit --wspr-zyklus geprüft werden kann.</summary>
    private void SaveCycle(double[] real, double[] imag, long cycle)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup");
            System.IO.Directory.CreateDirectory(dir);
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(dir, "wspr-letzter-zyklus.bin")));
            w.Write(cycle); w.Write(_settings.CenterFrequency); w.Write(_settings.SearchWidth); w.Write(real.Length);
            for (var i = 0; i < real.Length; i++) { w.Write(real[i]); w.Write(imag[i]); }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Entwickler-Hilfe: gespeicherten Zyklus erneut auswerten und Ergebnis ausgeben.</summary>
    internal static void DecodeSavedCycle(string path, System.IO.TextWriter log)
    {
        using var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path));
        long cycle = r.ReadInt64(); int center = r.ReadInt32(), width = r.ReadInt32(), n = r.ReadInt32();
        var real = new double[n]; var imag = new double[n];
        for (var i = 0; i < n; i++) { real[i] = r.ReadDouble(); imag[i] = r.ReadDouble(); }
        var d = new WsprDecoder(12000, new WsprSettings(center, width, 20, 2000)) { DecodeSynchronously = true };
        d.StatusChanged += s => log.WriteLine("Status: " + s);
        d.TextDecoded += t => log.Write(t);
        log.WriteLine($"Zyklus {DateTimeOffset.FromUnixTimeSeconds(cycle * 120):yyyy-MM-dd HH:mm} UTC, Mitte {center} Hz, Breite {width} Hz");
        d.DecodeCycle(real, imag, cycle);
    }

    /// <summary>Wertet einen angefangenen Zyklus sofort aus (Ende einer Datei-Wiedergabe).</summary>
    internal void Flush()
    {
        if (_cycle == long.MinValue || _minimumIndex >= BasebandRate * 2 || _maximumIndex <= BasebandRate * 112) return;
        DecodeCycle((double[])_real.Clone(), (double[])_imag.Clone(), _cycle);
        _cycle = long.MinValue;
    }

    private void StoreBaseband(double real, double imag, double unixSeconds)
    {
        var cycle = (long)Math.Floor(unixSeconds / 120.0);
        if (cycle != _cycle)
        {
            if (_cycle != long.MinValue && _minimumIndex < BasebandRate * 2 &&
                _maximumIndex > BasebandRate * 112 && Interlocked.CompareExchange(ref _decodeBusy, 1, 0) == 0)
            {
                var oldReal = (double[])_real.Clone();
                var oldImag = (double[])_imag.Clone();
                var oldCycle = _cycle;
                if (DecodeSynchronously)
                {
                    try { DecodeCycle(oldReal, oldImag, oldCycle); }
                    finally { Interlocked.Exchange(ref _decodeBusy, 0); }
                }
                else
                    Task.Run(() =>
                    {
                        try { DecodeCycle(oldReal, oldImag, oldCycle); }
                        finally { Interlocked.Exchange(ref _decodeBusy, 0); }
                    });
            }
            Array.Clear(_real);
            Array.Clear(_imag);
            Array.Clear(_filled);
            _filledCount = 0;
            _minimumIndex = CycleSamples;
            _maximumIndex = 0;
            _cycle = cycle;
            _announce = true;
        }

        var position = (int)Math.Round((unixSeconds - cycle * 120) * BasebandRate);
        if (position < 0 || position >= CycleSamples) return;
        if (_announce)
        {
            // Zyklus beginnt bei voller gerader Minute; ausgewertet wird nur, wenn die Aufnahme in den ersten 2 s begann
            _announce = false;
            var start = DateTimeOffset.FromUnixTimeSeconds(_cycle * 120);
            StatusChanged?.Invoke(position > BasebandRate * 2
                ? L.F("WSPR: Zyklus {0:HH:mm} UTC hat schon begonnen – erste Auswertung um {1:HH:mm} UTC", start, start.AddMinutes(4))
                : L.F("WSPR-Aufzeichnung · Zyklus {0:HH:mm} UTC · Auswertung um {1:HH:mm} UTC", start, start.AddMinutes(2)));
        }
        _real[position] = real;
        _imag[position] = imag;
        if (!_filled[position]) { _filled[position] = true; _filledCount++; }
        _minimumIndex = Math.Min(_minimumIndex, position);
        _maximumIndex = Math.Max(_maximumIndex, position);
    }

    private void DecodeCycle(double[] real, double[] imag, long cycle)
    {
        StatusChanged?.Invoke(L.T("WSPR-Zyklus wird ausgewertet …"));
        if (!DecodeSynchronously) SaveCycle(real, imag, cycle);
        var nominalStart = BasebandRate;
        var tolerance = Math.Clamp(_settings.StartToleranceMs, 0, 2000) * BasebandRate / 1000;
        var step = Math.Max(6, BasebandRate / 40);
        var halfBins = Math.Max(4, (int)Math.Round(_settings.SearchWidth / 2 / ToneSpacing));
        // Mindest-Sync = Kandidatenschwelle wie eingestellt (Standard 20 %); angenommen wird ein Decode zusätzlich
        // nur mit ausreichender FEC-Güte (Pfadmetrik je Symbol). Echte Decodes lagen in Tests bei ≥ 2,3, Fehldecodes bei ≤ 1,6.
        var threshold = Math.Clamp(_settings.MinimumSyncPercent, 1, 100) / 100.0;
        const double minimumMetric = 2.0;

        // Suche: je Frequenz (Bin, zusätzlich halber Bin versetzt) den besten Startzeitpunkt bestimmen.
        var offsets = new[] { 0.0, .5 };
        var best = new Dictionary<(int Offset, int Bin), (int Start, double Score)>();
        for (var o = 0; o < offsets.Length; o++)
        {
            var (shiftedReal, shiftedImag) = Shift(real, imag, offsets[o]);
            for (var start = nominalStart - tolerance; start <= nominalStart + tolerance; start += step)
            {
                if (start < 0 || start + SymbolCount * SymbolSamples >= real.Length) continue;
                var power = SymbolPowers(shiftedReal, shiftedImag, start);
                for (var baseBin = -halfBins; baseBin <= halfBins - 3; baseBin++)
                {
                    var score = SyncScore(power, baseBin);
                    if (!best.TryGetValue((o, baseBin), out var current) || score > current.Score)
                        best[(o, baseBin)] = (start, score);
                }
            }
        }

        // Kandidaten: lokale Maxima über der Schwelle, stärkste zuerst, höchstens 16 je Zyklus.
        var candidates = best
            .Where(entry => entry.Value.Score >= threshold)
            .Select(entry => (entry.Key.Offset, entry.Key.Bin, entry.Value.Start, entry.Value.Score,
                Frequency: entry.Key.Bin + offsets[entry.Key.Offset]))
            .OrderByDescending(candidate => candidate.Score)
            .ToList();
        var chosen = new List<(int Offset, int Bin, int Start, double Score, double Frequency)>();
        foreach (var candidate in candidates)
        {
            if (chosen.Any(other => Math.Abs(other.Frequency - candidate.Frequency) < 1.5)) continue;
            chosen.Add(candidate);
            if (chosen.Count == 16) break;
        }
        if (chosen.Count == 0)
        {
            var top = best.Count == 0 ? 0 : best.Values.Max(value => value.Score);
            StatusChanged?.Invoke(L.F("WSPR: kein decodierbares Signal (Sync {0:0} %)", top * 100));
            return;
        }

        var cycleTime = DateTimeOffset.FromUnixTimeSeconds(cycle * 120);
        var messages = new HashSet<string>();
        var lines = new List<(double Frequency, string Text)>();
        foreach (var candidate in chosen)
        {
            var (shiftedReal, shiftedImag) = Shift(real, imag, offsets[candidate.Offset]);
            string? decoded = null; var decodedStart = candidate.Start; double metric = 0;
            // Feinsuche um den besten Start (± halber Suchschritt) und über die Frequenzdrift, erst dann FEC.
            foreach (var drift in new[] { 0.0, -1.0, 1.0, -2.0, 2.0 })
            {
                var (driftReal, driftImag) = drift == 0 ? (shiftedReal, shiftedImag)
                    : Drift(shiftedReal, shiftedImag, candidate.Start, drift);
                foreach (var delta in new[] { 0, -step / 2, step / 2 })
                {
                    var start = candidate.Start + delta;
                    if (start < 0 || start + SymbolCount * SymbolSamples >= real.Length) continue;
                    var soft = SoftBits(SymbolPowers(driftReal, driftImag, start), candidate.Bin);
                    if (DecodeConvolutional(Deinterleave(soft), out var messageBits, out var pathMetric) &&
                        pathMetric >= minimumMetric && UnpackMessage(messageBits, out var message))
                    { decoded = message; decodedStart = start; metric = pathMetric; break; }
                }
                if (decoded is not null) break;
            }
            if (decoded is null || !messages.Add(decoded)) continue;
            var audioFrequency = _settings.CenterFrequency + candidate.Frequency * ToneSpacing;
            var dt = (decodedStart - BasebandRate) / (double)BasebandRate;
            lines.Add((audioFrequency, $"{cycleTime:HH:mm}  WSPR  {audioFrequency:0.0} Hz  DT {dt:+0.00;-0.00;0.00} s  {decoded}  (Sync {candidate.Score * 100:0} %, FEC {metric:0.00})\n"));
            if (WsprSpot.Parse(cycleTime, audioFrequency, dt, (int)Math.Round(candidate.Score * 100), decoded) is { } spot) SpotDecoded?.Invoke(spot);
        }

        foreach (var line in lines.OrderBy(line => line.Frequency)) TextDecoded?.Invoke(line.Text);
        StatusChanged?.Invoke(lines.Count > 0
            ? L.F("WSPR {0:HH:mm} UTC · {1} Decode(s) · {2} Kandidaten geprüft", cycleTime, lines.Count, chosen.Count)
            : L.F("WSPR-Signal(e) erkannt, FEC nicht eindeutig · {0} Kandidaten · bester Sync {1:0} %", chosen.Count, chosen[0].Score * 100));
    }

    /// <summary>Verschiebt das Basisband um einen Bruchteil des Tonabstands (Signale zwischen zwei FFT-Bins).</summary>
    private static (double[] Real, double[] Imag) Shift(double[] real, double[] imag, double binOffset)
    {
        if (binOffset == 0) return (real, imag);
        var resultReal = new double[real.Length];
        var resultImag = new double[imag.Length];
        var step = -2 * Math.PI * binOffset * ToneSpacing / BasebandRate;
        for (var n = 0; n < real.Length; n++)
        {
            var c = Math.Cos(step * n); var sn = Math.Sin(step * n);
            resultReal[n] = real[n] * c - imag[n] * sn;
            resultImag[n] = real[n] * sn + imag[n] * c;
        }
        return (resultReal, resultImag);
    }

    /// <summary>Gleicht eine lineare Frequenzdrift (gesamt driftHz über die Aussendung) aus.</summary>
    private static (double[] Real, double[] Imag) Drift(double[] real, double[] imag, int start, double driftHz)
    {
        var resultReal = new double[real.Length];
        var resultImag = new double[imag.Length];
        var length = (double)(SymbolCount * SymbolSamples);
        var center = start + length / 2;
        double phase = 0;
        for (var n = 0; n < real.Length; n++)
        {
            var frequency = driftHz * (n - center) / length;
            phase -= 2 * Math.PI * frequency / BasebandRate;
            var c = Math.Cos(phase); var sn = Math.Sin(phase);
            resultReal[n] = real[n] * c - imag[n] * sn;
            resultImag[n] = real[n] * sn + imag[n] * c;
        }
        return (resultReal, resultImag);
    }

    private static double SyncScore(double[][] power, int baseBin)
    {
        double score = 0;
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var p = power[symbol];
            double P(int tone) => p[((baseBin + tone) % SymbolSamples + SymbolSamples) % SymbolSamples];
            var expected = Sync[symbol] == 0 ? Math.Max(P(0), P(2)) : Math.Max(P(1), P(3));
            var opposite = Sync[symbol] == 0 ? Math.Max(P(1), P(3)) : Math.Max(P(0), P(2));
            score += (expected - opposite) / (expected + opposite + 1e-18);
        }
        return score / SymbolCount;
    }

    /// <summary>
    /// Weiche Datenbits unter Nutzung des bekannten Sync-Vektors: Ton = Sync + 2·Daten, also wird nur
    /// Ton (Sync+2) gegen Ton (Sync) verglichen – statt jeweils des Maximums zweier Töne.
    /// </summary>
    private static double[] SoftBits(double[][] power, int baseBin)
    {
        var soft = new double[SymbolCount];
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var p = power[symbol];
            double P(int tone) => p[((baseBin + tone) % SymbolSamples + SymbolSamples) % SymbolSamples];
            var sync = Sync[symbol];
            soft[symbol] = Math.Log(P(sync + 2) + 1e-18) - Math.Log(P(sync) + 1e-18);
        }
        return soft;
    }

    private static readonly double[] Window = Enumerable.Range(0, SymbolSamples)
        .Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / (SymbolSamples - 1))).ToArray();
    private static readonly ComplexSample[] Twiddles = Enumerable.Range(0, SymbolSamples / 2)
        .Select(k => new ComplexSample(Math.Cos(-2 * Math.PI * k / SymbolSamples), Math.Sin(-2 * Math.PI * k / SymbolSamples))).ToArray();

    private static double[][] SymbolPowers(double[] real, double[] imag, int start)
    {
        var result = new double[SymbolCount][];
        var data = new ComplexSample[SymbolSamples];
        for (var symbol = 0; symbol < SymbolCount; symbol++)
        {
            var offset = start + symbol * SymbolSamples;
            for (var i = 0; i < SymbolSamples; i++)
                data[i] = new ComplexSample(real[offset + i] * Window[i], imag[offset + i] * Window[i]);
            Fft(data);
            var power = new double[SymbolSamples];
            for (var i = 0; i < SymbolSamples; i++) power[i] = data[i].Real * data[i].Real + data[i].Imaginary * data[i].Imaginary;
            result[symbol] = power;
        }
        return result;
    }

    private static void Fft(ComplexSample[] data)
    {
        var j = 0;
        for (var i = 1; i < data.Length; i++)
        {
            var bit = data.Length >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j) (data[i], data[j]) = (data[j], data[i]);
        }
        for (var length = 2; length <= data.Length; length <<= 1)
        {
            var stride = SymbolSamples / length;
            for (var offset = 0; offset < data.Length; offset += length)
                for (var k = 0; k < length / 2; k++)
                {
                    var twiddle = Twiddles[k * stride];
                    var even = data[offset + k];
                    var odd = data[offset + k + length / 2] * twiddle;
                    data[offset + k] = even + odd;
                    data[offset + k + length / 2] = even - odd;
                }
        }
    }

    private static double[] Deinterleave(double[] symbols)
    {
        var result = new double[SymbolCount];
        var p = 0;
        for (var i = 0; p < SymbolCount; i++)
        {
            var j = ReverseByte((byte)i);
            if (j < SymbolCount) result[p++] = symbols[j];
        }
        return result;
    }

    private static byte ReverseByte(byte value)
    {
        value = (byte)((value >> 4) | (value << 4));
        value = (byte)(((value & 0xcc) >> 2) | ((value & 0x33) << 2));
        return (byte)(((value & 0xaa) >> 1) | ((value & 0x55) << 1));
    }

    private static bool DecodeConvolutional(double[] soft, out ulong message, out double metric)
    {
        var paths = new Dictionary<uint, PathNode> { [0] = new PathNode(0, 0, 0) };
        for (var bitIndex = 0; bitIndex < 81; bitIndex++)
        {
            var next = new Dictionary<uint, PathNode>();
            foreach (var path in paths.Values)
            {
                var maximumBit = bitIndex < 50 ? 1 : 0;
                for (var bit = 0; bit <= maximumBit; bit++)
                {
                    var state = (path.State << 1) | (uint)bit;
                    var output1 = Parity(state & Polynomial1);
                    var output2 = Parity(state & Polynomial2);
                    var score = path.Score + (output1 == 1 ? soft[bitIndex * 2] : -soft[bitIndex * 2]) +
                                (output2 == 1 ? soft[bitIndex * 2 + 1] : -soft[bitIndex * 2 + 1]);
                    var bits = bitIndex < 50 ? (path.Message << 1) | (uint)bit : path.Message;
                    if (!next.TryGetValue(state, out var previous) || score > previous.Score)
                        next[state] = new PathNode(state, bits, score);
                }
            }
            paths = next.Count <= 8192
                ? next
                : next.Values.OrderByDescending(path => path.Score).Take(8192).ToDictionary(path => path.State);
        }
        var best = paths.Values.OrderByDescending(path => path.Score).FirstOrDefault();
        message = best.Message;
        metric = best.Score / 162;
        return paths.Count > 0;
    }

    private static int Parity(uint value)
    {
        value ^= value >> 16;
        value ^= value >> 8;
        value ^= value >> 4;
        value &= 0xf;
        return (0x6996 >> (int)value) & 1;
    }

    private static bool UnpackMessage(ulong bits, out string message)
    {
        var n = (uint)(bits >> 22);
        var m = (uint)(bits & 0x3fffff);
        var call = UnpackCall(n);
        var type = (int)(m & 127) - 64;
        if (call is null || type < 0 || type > 62 || type % 10 is not (0 or 3 or 7))
        {
            message = "";
            return false;
        }
        var locator = UnpackGrid(m);
        if (locator is null) { message = ""; return false; }
        message = $"{call} {locator} {type} dBm";
        return true;
    }

    private static string? UnpackCall(uint value)
    {
        if (value >= 262177560) return null;
        const string characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ ";
        Span<char> result = stackalloc char[6];
        result[5] = characters[(int)(value % 27) + 10]; value /= 27;
        result[4] = characters[(int)(value % 27) + 10]; value /= 27;
        result[3] = characters[(int)(value % 27) + 10]; value /= 27;
        result[2] = characters[(int)(value % 10)]; value /= 10;
        result[1] = characters[(int)(value % 36)]; value /= 36;
        result[0] = characters[(int)value];
        return new string(result).Trim();
    }

    private static string? UnpackGrid(uint value)
    {
        const string characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var gridValue = value >> 7;
        if (gridValue >= 32400) return null;
        var latitude = (int)(gridValue % 180) - 90;
        var longitude = (int)(gridValue / 180) * 2 - 178;
        if (longitude < -180) longitude += 360;
        if (longitude > 180) longitude += 360;
        var nlong = (int)(60.0 * (180.0 - longitude) / 5.0);
        var nlat = (int)(60.0 * (latitude + 90) / 2.5);
        return string.Concat(characters[10 + nlong / 240], characters[10 + nlat / 240],
            characters[(nlong % 240) / 24], characters[(nlat % 240) / 24]);
    }

    private sealed class Biquad
    {
        private readonly double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;
        internal Biquad(int sampleRate, double cutoff, double q)
        {
            var omega = 2 * Math.PI * cutoff / sampleRate;
            var cosine = Math.Cos(omega); var alpha = Math.Sin(omega) / (2 * q); var a0 = 1 + alpha;
            _b0 = _b2 = (1 - cosine) / (2 * a0); _b1 = (1 - cosine) / a0;
            _a1 = -2 * cosine / a0; _a2 = (1 - alpha) / a0;
        }
        internal double Process(double x)
        { var y = _b0 * x + _z1; _z1 = _b1 * x - _a1 * y + _z2; _z2 = _b2 * x - _a2 * y; return y; }
    }
    private readonly record struct PathNode(uint State, ulong Message, double Score);
    private readonly record struct ComplexSample(double Real, double Imaginary)
    {
        public static ComplexSample operator +(ComplexSample a, ComplexSample b) => new(a.Real + b.Real, a.Imaginary + b.Imaginary);
        public static ComplexSample operator -(ComplexSample a, ComplexSample b) => new(a.Real - b.Real, a.Imaginary - b.Imaginary);
        public static ComplexSample operator *(ComplexSample a, ComplexSample b) =>
            new(a.Real * b.Real - a.Imaginary * b.Imaginary, a.Real * b.Imaginary + a.Imaginary * b.Real);
    }
}
