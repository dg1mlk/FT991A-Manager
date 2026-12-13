#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

internal static class DigitalSelfTest
{
    private const string Letters = "\0E\nA SIU\rDRJNFCKTZLWHYPQOBG\0MXV\0";
    private const string Figures = "\03\n- '87\r$4\0,!:(5\")2#6019?&\0./;\0";
    private const string RttyMessage = "RYRY CQ CQ DE TEST TEST 599 RYRY";

    public static bool Run(TextWriter log)
    {
        string auto = AutoModeDetector.SelfTest();
        string sstv = SstvDecoder.SelfTest();
        string wspr = WsprDecoder.SelfTest();

        log.WriteLine($"Digital Auto RTTY: {auto}; SSTV: {sstv}; WSPR: {wspr}");
        bool sharedInput = TestSharedAudioInput(log);
        bool modeSelection = TestModeSelection(log);
        bool weakCw = TestWeakCw(log);
        bool spectrumTuning = TestSpectrumTuning(log);
        bool defaultRate = TestSignalPath(DigitalAudioInput.DefaultSampleRate, log);
        bool alternateRate = TestSignalPath(DigitalAudioInput.AlternateSampleRate, log);
        bool psk = TestPsk31(log);
        var wsprSpot = WsprSpot.Parse(DateTimeOffset.UnixEpoch, 1500, 0.2, 60, "K1ABC FN42 37 dBm");
        string km = wsprSpot is null ? "" : DigitalPage.WsprDistance(wsprSpot, "JO31", out var deg) + " " + deg;
        string none = wsprSpot is null ? "x" : DigitalPage.WsprDistance(wsprSpot, "", out _);
        bool wsprList = wsprSpot is { Call: "K1ABC", Locator: "FN42", Dbm: 37 } && km.Contains(" km ", StringComparison.Ordinal) &&
            km.EndsWith("°", StringComparison.Ordinal) && none.Length == 0 && WsprSpot.Parse(DateTimeOffset.UnixEpoch, 0, 0, 0, "K1ABC") is null;
        log.WriteLine($"Digital WSPR-Liste: {wsprList} (JO31 → FN42: {km})");
        psk &= wsprList;
        // NCDXF-Bake: Rufzeichen dekodieren und hörbare Leistungsstufen zählen (leise: alle 4, verrauscht: weniger)
        var quiet = BeaconAnalyzer.Analyze(BeaconAnalyzer.Synthesize("4U1UN", 0.01), 48000);
        var noisy = BeaconAnalyzer.Analyze(BeaconAnalyzer.Synthesize("4U1UN", 0.3, seed: 7), 48000);
        var empty = BeaconAnalyzer.Analyze(BeaconAnalyzer.Synthesize("", 0.3, seed: 3).Select(s => (short)(s * 0)).ToArray(), 48000);
        bool beacon = quiet.Decoded == "4U1UN" && quiet.Dashes == 4 && noisy.Dashes is >= 1 and <= 3 && Math.Abs(quiet.ToneHz - 700) <= 10 && !empty.Heard;
        log.WriteLine($"Digital Bake: {beacon} (leise: {quiet.Decoded} {quiet.Dashes} Striche {quiet.SnrDb:0} dB; verrauscht: {noisy.Decoded} {noisy.Dashes} Striche {noisy.SnrDb:0} dB)");
        psk &= beacon;
        bool ftxLoc = DigitalPage.FtxLocator("CQ DX SP2WMU JO92") == "JO92" && DigitalPage.FtxLocator("DL1ABC SP2WMU RR73").Length == 0 && DigitalPage.FtxLocator("DL1ABC SP2WMU -12").Length == 0;
        log.WriteLine($"Digital FT8-Locator: {ftxLoc}");
        psk &= ftxLoc;
        psk &= TestFt8(log);
        psk &= TestWsprEncoder(log);
        psk &= TestRttyEncoder(log);
        psk &= TestCwEncoder(log);
        var t1 = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        var ntp = TimeSync.OffsetFromReply(TimeSync.TestReply(t1.AddSeconds(2.5)), t1, t1.AddMilliseconds(40));
        var invalid = TimeSync.OffsetFromReply(new byte[48], t1, t1);
        TimeSync.SetCorrection(1.5);
        var shifted = (TimeSync.UtcNow - DateTimeOffset.UtcNow).TotalSeconds;
        TimeSync.SetCorrection(0);
        bool clock = ntp is { } n && Math.Abs(n - 2.48) < 0.001 && invalid is null && Math.Abs(shifted - 1.5) < 0.05;
        log.WriteLine($"Digital Zeitabgleich: {(clock ? "OK" : "FEHLER")} (NTP-Auswertung {ntp:0.000} s, ungültige Antwort abgelehnt {invalid is null}, Korrektur {shifted:0.00} s)");
        psk &= clock;
        return auto == "OK" && sstv == "OK" && wspr == "OK" && sharedInput && modeSelection && weakCw && spectrumTuning && defaultRate && alternateRate && psk;
    }

    /// <summary>
    /// FT8: Packen/Entpacken aller unterstützten Meldungsarten, gültige LDPC-Codewörter, dann Encoder → Decoder
    /// mit drei Signalen im Rauschen (-10, -14, -18 dB in 2,5 kHz); Rauschen allein ergibt keine Meldung.
    /// </summary>
    private static bool TestFt8(TextWriter log)
    {
        var table = new FtxCallHash();
        string[][] cases =
        [
            ["CQ K1ABC FN42", "CQ K1ABC FN42"], ["W9XYZ K1ABC -11", "W9XYZ K1ABC -11"], ["K1ABC W9XYZ R-09", "K1ABC W9XYZ R-09"],
            ["W9XYZ K1ABC RR73", "W9XYZ K1ABC RR73"], ["K1ABC W9XYZ 73", "K1ABC W9XYZ 73"], ["CQ DX K1ABC FN42", "CQ DX K1ABC FN42"],
            ["K1ABC/P W9XYZ JO31", "K1ABC/P W9XYZ JO31"], ["CQ PJ4/K1ABC", "CQ PJ4/K1ABC"],
            ["PJ4/K1ABC W9XYZ RR73", "<PJ4/K1ABC> W9XYZ RR73"], ["tnx bob 73 gl", "TNX BOB 73 GL"]
        ];
        var packErrors = new List<string>();
        foreach (var c in cases)
        {
            var payload = Ftx.Pack(c[0], table);
            var back = payload is null ? null : Ftx.Unpack(payload, table);
            var tones = payload is null ? null : Ftx.Ft8Tones(payload);
            var parity = payload is null ? -1 : Ftx.ParityErrors(Ftx.CodewordBits(payload));
            var costas = tones is not null && Enumerable.Range(0, 7).All(i => tones[i] == Ftx.Costas[i] && tones[36 + i] == Ftx.Costas[i] && tones[72 + i] == Ftx.Costas[i]);
            if (back != c[1] || parity != 0 || !costas) packErrors.Add($"{c[0]} → {back ?? "null"} (Parität {parity}, Costas {costas})");
        }
        bool tooLong = Ftx.Pack("DIES IST ZU LANG FUER FT8") is null;

        var ft8 = FtxReceive(log, FtxProtocol.Ft8,
            [("CQ K1ABC FN42", 1000, 0.5, -10), ("W9XYZ K1ABC -11", 1612.5, 0.8, -14), ("K1ABC W9XYZ R-09", 2200, 0.5, -18)]);
        var ft4 = FtxReceive(log, FtxProtocol.Ft4,
            [("CQ K1ABC FN42", 1000, 0.5, -8), ("W9XYZ K1ABC +03", 1500, 0.7, -12), ("K1ABC W9XYZ RR73", 2100, 0.5, -15)]);
        bool ok = packErrors.Count == 0 && tooLong && ft8 && ft4;
        log.WriteLine($"Digital FT8/FT4 Packen: {cases.Length - packErrors.Count}/{cases.Length}"
            + (packErrors.Count > 0 ? ": " + string.Join("; ", packErrors) : "") + $"; zu lang abgelehnt {tooLong}");
        return ok;
    }

    /// <summary>Encoder → Audio (48 kHz) mit Rauschen → Decoder; die ersten beiden Signale müssen mit Frequenz, DT und SNR kommen.</summary>
    private static bool FtxReceive(TextWriter log, FtxProtocol protocol, (string Text, double Hz, double Start, double Snr)[] signals)
    {
        const int rate = 48000;
        const double slotStart = 1_800_000_000; // durch 15 und 7,5 teilbar: Taktbeginn
        var audio = new float[(int)(rate * protocol.SlotSeconds)];
        const double sigma = 0.1;
        foreach (var s in signals)
        {
            // Sinus der Amplitude A: Leistung A²/2; Rauschen in 2,5 kHz: σ² · 2500 / (rate/2)
            var amplitude = Math.Sqrt(2 * sigma * sigma * 2500 / (rate / 2.0) * Math.Pow(10, s.Snr / 10));
            var wave = FtxEncoder.Audio(protocol, FtxEncoder.Tones(protocol, s.Text)!, rate, s.Hz, amplitude);
            var offset = (int)(s.Start * rate);
            for (var i = 0; i < wave.Length && offset + i < audio.Length; i++) audio[offset + i] += wave[i];
        }
        var random = new Random(8);
        var noiseOnly = new float[audio.Length];
        for (var i = 0; i < audio.Length; i++)
        {
            var g = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
            audio[i] += (float)(sigma * g);
            noiseOnly[i] = (float)(sigma * g);
        }
        List<FtxSpot> Run(float[] data)
        {
            var spots = new List<FtxSpot>();
            var decoder = new FtxDecoder(rate, protocol) { DecodeSynchronously = true };
            decoder.SpotDecoded += spots.Add;
            for (var p = 0; p < data.Length; p += 4800)
                decoder.ProcessAt(data[p..Math.Min(data.Length, p + 4800)], slotStart + p / (double)rate);
            decoder.Flush();
            return spots;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = Run(audio);
        var ms = watch.ElapsedMilliseconds;
        var silent = Run(noiseOnly);
        bool Has(string text, double hz, double dt, out FtxSpot? spot)
        {
            spot = found.FirstOrDefault(f => f.Message == text);
            return spot is not null && Math.Abs(spot.AudioHz - hz) <= 4 && Math.Abs(spot.Dt - dt) <= 0.2;
        }
        var strong = Has(signals[0].Text, signals[0].Hz, signals[0].Start - 0.5, out var a);
        var middle = Has(signals[1].Text, signals[1].Hz, signals[1].Start - 0.5, out var b);
        var weak = Has(signals[2].Text, signals[2].Hz, signals[2].Start - 0.5, out var c2);
        var snrOk = a is not null && Math.Abs(a.Snr - signals[0].Snr) <= 4;
        bool ok = strong && middle && snrOk && silent.Count == 0;
        log.WriteLine($"Digital {protocol.Name}: {(ok ? "OK" : "FEHLER")} ("
            + $"Empfang {signals[0].Snr} dB {strong} (SNR {a?.Snr}, DT {a?.Dt}), {signals[1].Snr} dB {middle} (SNR {b?.Snr}, DT {b?.Dt}), {signals[2].Snr} dB {weak} (SNR {c2?.Snr})"
            + $"; {found.Count} Meldung(en) in {ms} ms; nur Rauschen {silent.Count})");
        foreach (var f in found) log.Write("  " + f.Line);
        return ok;
    }

    /// <summary>CW: Encoder → Audio mit Rauschen → Decoder (automatische Tonhöhe und Tempo), 18 und 28 WPM; Morse-Umsetzung und Farnsworth-Dauer.</summary>
    private static bool TestCwEncoder(TextWriter log)
    {
        const int rate = 48000;
        const string message = "CQ CQ DE DG0TEST DG0TEST PSE K 599 TU 73";
        string Decode(double wpm, double tone)
        {
            var wave = CwEncoder.Audio("VVV " + message + " " + message, rate, tone, wpm, amplitude: 0.3);
            var random = new Random((int)wpm);
            var pcm = new short[wave.Length];
            for (var i = 0; i < pcm.Length; i++)
            {
                var g = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
                pcm[i] = (short)Math.Clamp((wave[i] + 0.03 * g) * 32767, -32768, 32767);
            }
            var engine = new DecoderEngine(new DecoderSelection("CW").Settings(rate));
            var text = new StringBuilder();
            engine.TextDecoded += value => text.Append(value);
            for (var i = 0; i < pcm.Length; i += 1024) engine.Process(pcm[i..Math.Min(pcm.Length, i + 1024)]);
            return Regex.Replace(text.ToString(), @"\s+", " ");
        }
        var slow = Decode(18, 650);
        var fast = Decode(28, 800);
        var morse = CwEncoder.Morse("sos <sk> 5nn");
        bool morseOk = morse == "... --- ... / ...-.- / ..... -. -.";
        // PARIS bei 20 WPM = 3 s; Farnsworth 20/10: Wort dauert 6 s
        var paris = (CwEncoder.Audio("PARIS", rate, wpm: 20).Length - 0.2 * rate) / rate;
        var farnsworth = (CwEncoder.Audio("PARIS", rate, wpm: 20, farnsworthWpm: 10).Length - 0.2 * rate) / rate;
        bool timing = Math.Abs(paris - 3.0) < 0.01 && Math.Abs(farnsworth - 6.0) < 0.02;
        bool unsupported = CwEncoder.Unsupported("CQ <AR> #ü*") == "#*";
        bool Has(string s) => s.Contains("DE DG0TEST DG0TEST PSE K 599 TU 73", StringComparison.Ordinal);
        bool ok = Has(slow) && Has(fast) && morseOk && timing && unsupported;
        log.WriteLine($"Digital CW-Encoder: {(ok ? "OK" : "FEHLER")} (18 WPM/650 Hz {Has(slow)}, 28 WPM/800 Hz {Has(fast)}, Morse {morseOk}, "
            + $"PARIS {paris:0.00} s, Farnsworth {farnsworth:0.00} s, nicht sendbar {unsupported})");
        if (!ok) log.WriteLine($"  18 WPM: {slow}\n  28 WPM: {fast}\n  Morse: {morse}");
        return ok;
    }

    /// <summary>RTTY: Encoder → Audio mit Rauschen → Decoder, Amateurfunk (45,45 Bd/170 Hz) und DWD-Format (50 Bd/450 Hz).</summary>
    private static bool TestRttyEncoder(TextWriter log)
    {
        const int rate = 48000;
        const string message = "RYRYRY CQ CQ DE DG0TEST DG0TEST PSE K\nUR RST 599 5NN 73 TU ?";
        string Decode(int baudX100, int shift, int center)
        {
            var wave = RttyEncoder.Audio(message, rate, center + shift / 2.0, shift, baudX100 / 100.0, amplitude: 0.3);
            var random = new Random(baudX100);
            var pcm = new short[wave.Length + rate];
            for (var i = 0; i < pcm.Length; i++)
            {
                var g = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
                var v = (i < wave.Length ? wave[i] : 0) + 0.08 * g;
                pcm[i] = (short)Math.Clamp(v * 32767, -32768, 32767);
            }
            var engine = new DecoderEngine(new DecoderSelection("RTTY", baudX100, shift, center).Settings(rate));
            var text = new StringBuilder();
            engine.TextDecoded += value => text.Append(value);
            for (var i = 0; i < pcm.Length; i += 1024) engine.Process(pcm[i..Math.Min(pcm.Length, i + 1024)]);
            return text.ToString().Replace("\r", "");
        }
        var ham = Decode(4545, 170, 2040);
        var dwd = Decode(5000, 450, 1900);
        bool Contains(string s) => s.Contains("CQ CQ DE DG0TEST DG0TEST PSE K", StringComparison.Ordinal) &&
                                   s.Contains("UR RST 599 5NN 73 TU ?", StringComparison.Ordinal);
        var codes = RttyEncoder.Codes("A1 2");
        bool shifts = codes.SequenceEqual([RttyEncoder.Ltrs, RttyEncoder.Ltrs, 3, RttyEncoder.Figs, 23, 4, RttyEncoder.Figs, 19]);
        bool unsupported = RttyEncoder.Unsupported("ÄB+c") == "Ä+";
        bool ok = Contains(ham) && Contains(dwd) && shifts && unsupported;
        log.WriteLine($"Digital RTTY-Encoder: {(ok ? "OK" : "FEHLER")} (45,45 Bd/170 Hz {Contains(ham)}, 50 Bd/450 Hz {Contains(dwd)}, Umschaltung {shifts}, nicht sendbar {unsupported})");
        if (!ok) log.WriteLine($"  Text 170 Hz: {ham.Replace('\n', '|')}\n  Text 450 Hz: {dwd.Replace('\n', '|')}");
        return ok;
    }

    /// <summary>WSPR: Encoder → Audio mit Rauschen (-20 dB in 2,5 kHz) → Decoder; ungültige Angaben werden abgelehnt.</summary>
    private static bool TestWsprEncoder(TextWriter log)
    {
        const int rate = 12000;
        const double cycleStart = 1_800_000_000; // durch 120 teilbar
        var symbols = WsprEncoder.Symbols("K1ABC", "FN42", 37);
        bool rejects = WsprEncoder.Symbols("K1ABC", "FN42", 36) is null && WsprEncoder.Symbols("K1ABC", "ZZ99", 37) is null
            && WsprEncoder.Symbols("ABCDEFG", "FN42", 37) is null && WsprEncoder.Symbols("DG1MLK", "JO31", 30) is not null;
        var audio = new float[rate * 120];
        const double sigma = 0.1;
        var amplitude = Math.Sqrt(2 * sigma * sigma * 2500 / (rate / 2.0) * Math.Pow(10, -20 / 10.0));
        var wave = symbols is null ? [] : WsprEncoder.Audio(symbols, rate, 1520, amplitude);
        for (var i = 0; i < wave.Length; i++) audio[rate + i] = wave[i];
        var random = new Random(3);
        for (var i = 0; i < audio.Length; i++)
            audio[i] += (float)(sigma * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
        var decoder = new WsprDecoder(rate, new WsprSettings(1500, 200, 35, 0)) { DecodeSynchronously = true };
        WsprSpot? spot = null;
        decoder.SpotDecoded += s => spot = s;
        var block = new short[rate / 10];
        for (var p = 0; p < audio.Length; p += block.Length)
        {
            for (var i = 0; i < block.Length; i++) block[i] = (short)Math.Clamp(audio[p + i] * 32767, -32768, 32767);
            decoder.ProcessAt(block, cycleStart + p / (double)rate);
        }
        decoder.Flush();
        bool ok = rejects && spot is { Call: "K1ABC", Locator: "FN42", Dbm: 37 } && Math.Abs(spot.AudioHz - 1520) < 3;
        log.WriteLine($"Digital WSPR-Encoder: {(ok ? "OK" : "FEHLER")} (Ablehnung ungültiger Angaben {rejects}; -20 dB → {spot?.Call} {spot?.Locator} {spot?.Dbm} dBm bei {spot?.AudioHz:0.0} Hz, DT {spot?.Dt:0.00} s)");
        return ok;
    }

    /// <summary>PSK31: Encoder → Decoder (beide Abtastraten, Rauschen, 15 Hz Ablage für die AFC), Rauschen allein bleibt still.</summary>
    private static bool TestPsk31(TextWriter log)
    {
        const string message = "CQ CQ DE DG0TEST DG0TEST PSE K";
        bool table = Psk31Varicode.TableValid();
        var selection = new DecoderSelection("PSK31").SelectAudio(1234);
        bool select = selection.Settings(12000).Mode == DecodeMode.PSK31 && selection.Settings(12000).PskCarrier == 1234 &&
            DigitalPresets.IsDecodable("PSK31");

        string Decode(int rate, double signalHz, double tuneHz, double noise, double amplitude)
        {
            var rnd = new Random(31);
            var audio = Psk31Encoder.Audio(message, rate, signalHz, amplitude);
            for (int i = 0; i < audio.Length; i++)
            {
                // Gaußsches Rauschen (Box-Muller)
                double g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
                audio[i] = (short)Math.Clamp(audio[i] + g * noise * 32767, -32768, 32767);
            }
            var engine = new DecoderEngine(new DecoderSelection("PSK31").SelectAudio(tuneHz).Settings(rate));
            var text = new StringBuilder();
            engine.TextDecoded += t => text.Append(t);
            for (int i = 0; i < audio.Length; i += 1024) engine.Process(audio[i..Math.Min(audio.Length, i + 1024)]);
            return text.ToString();
        }

        string clean44 = Decode(DigitalAudioInput.DefaultSampleRate, 1000, 1000, 0, .4);
        string clean48 = Decode(DigitalAudioInput.AlternateSampleRate, 1500, 1500, 0, .4);
        string offset = Decode(DigitalAudioInput.DefaultSampleRate, 1000, 1015, 0, .4);
        string noisy = Decode(DigitalAudioInput.DefaultSampleRate, 1000, 1010, .25, .1);
        string noiseOnly = Decode(DigitalAudioInput.DefaultSampleRate, 1000, 1000, .25, 0);
        bool ok = table && select && clean44.Contains(message, StringComparison.Ordinal) && clean48.Contains(message, StringComparison.Ordinal) &&
            offset.Contains("DG0TEST PSE K", StringComparison.Ordinal) && noisy.Contains("DG0TEST", StringComparison.Ordinal) && noiseOnly.Length <= 3;
        log.WriteLine($"Digital PSK31: Tabelle {table}; Auswahl {select}; 44,1 kHz „{clean44.Trim()}“; 48 kHz „{clean48.Trim()}“; " +
            $"+15 Hz „{offset.Trim()}“; Rauschen „{noisy.Trim()}“; nur Rauschen {noiseOnly.Length} Zeichen");
        return ok;
    }

    private static bool TestSpectrumTuning(TextWriter log)
    {
        const int rate = 12000;
        const int width = 501;
        double cwFrequency = DigitalSpectrum.FrequencyAt(75, width);
        var cw = new DecoderSelection("CW").SelectAudio(cwFrequency);
        bool cwTone = cw.Settings(rate).CwTone == 750 && cw.AudioMarkers() == (750, 0);

        double center = DigitalSpectrum.FrequencyAt(265, width);
        var rtty = new DecoderSelection("RTTY", 5000, 450, 2000).SelectAudio(center);
        var settings = rtty.Settings(rate);
        var engine = new DecoderEngine(settings);
        var text = new StringBuilder();
        engine.TextDecoded += value => text.Append(value);
        var signal = CreateRtty(rate, 2875, 450, 50, false, 1.5);
        for (int i = 0; i < signal.Length; i += 1024) engine.Process(signal[i..Math.Min(signal.Length, i + 1024)]);
        bool rttyTones = settings.RttyBaud == 50 && settings.RttyMark == 2875 && settings.RttyShift == 450 &&
            rtty.AudioMarkers() == (2875, 2425) && text.ToString().Contains("CQ CQ DE TEST", StringComparison.Ordinal);

        var automatic = new DecoderSelection("AUTO").SelectAudio(cwFrequency);
        bool hint = automatic.Settings(rate).Mode == DecodeMode.Auto && automatic.SelectedAudioHz == 750 &&
            automatic.AudioMarkers() == (750, 0);
        bool edges = DigitalSpectrum.FrequencyAt(-1, width) == 0 && DigitalSpectrum.FrequencyAt(width, width) == DigitalSpectrum.MaxHz &&
            rtty.SelectAudio(0).AudioMarkers().Second == 20 && rtty.SelectAudio(DigitalSpectrum.MaxHz).AudioMarkers().First == DigitalSpectrum.MaxHz;
        log.WriteLine($"Digital Spektrum-Klick: CW: {cwTone}; RTTY-Mitte und Dekodierung: {rttyTones}; Automatik: {hint}; Bereichsgrenzen: {edges}");
        return cwTone && rttyTones && hint && edges;
    }

    private static bool TestWeakCw(TextWriter log)
    {
        const int rate = 12000;
        var settings = new DecoderSelection("CW").Settings(rate) with { CwTone = 703, CwWpm = 18, CwAutoTune = false };
        var engine = new DecoderEngine(settings);
        var text = new StringBuilder();
        engine.TextDecoded += value => text.Append(value);
        var signal = CreateCw(rate, amplitude: .075, frequency: 703, wpm: 16, noise: .24, disturbed: true);
        for (int i = 0; i < signal.Length; i += 1024) engine.Process(signal[i..Math.Min(signal.Length, i + 1024)]);
        string received = text.ToString().Trim();
        bool ok = received == "CQ CQ TEST SOS AUTO";
        log.WriteLine($"Digital CW 703 Hz, 16 WPM im Rauschen mit Impulsen und Aussetzern: {(ok ? "OK" : "FEHLER")} ({received})");
        return ok;
    }

    private static bool TestModeSelection(TextWriter log)
    {
        const int rate = 12000;
        var dwd = DigitalPresets.All.Find(preset => preset.Mode == "RTTY" && preset.Band == "DWD");
        if (dwd is null) return false;
        var settings = DecoderSelection.FromPreset(dwd).Settings(rate);
        var engine = new DecoderEngine(settings);
        var text = new StringBuilder();
        engine.TextDecoded += value => text.Append(value);
        var signal = CreateRtty(rate, 2225, 450, 50, false, 1.5);
        for (int i = 0; i < signal.Length; i += 1024) engine.Process(signal[i..Math.Min(signal.Length, i + 1024)]);
        bool rtty = settings.Mode == DecodeMode.RTTY && settings.RttyBaud == 50 && settings.RttyShift == 450 &&
            settings.RttyMark == 2225 && text.ToString().Contains("CQ CQ DE TEST", StringComparison.Ordinal);

        engine.Configure(new DecoderSelection("CW").Settings(rate));
        text.Clear();
        bool onlyCw = true;
        AutoDetectionResult? cw = null;
        engine.AutoModeDetected += mode => { onlyCw &= mode.Mode == DecodeMode.CW; cw = mode; };
        signal = CreateCw(rate, amplitude: .35);
        for (int i = 0; i < signal.Length; i += 1024) engine.Process(signal[i..Math.Min(signal.Length, i + 1024)]);
        bool adaptiveCw = onlyCw && cw is { Mode: DecodeMode.CW } && Math.Abs(cw.PrimaryFrequency - 737) <= 30 &&
            text.ToString().Contains("TEST", StringComparison.Ordinal);

        var tuningOnly = new DecoderSelection("NONE").Settings(rate);
        engine.Configure(tuningOnly);
        text.Clear();
        bool spectrum = false;
        engine.SpectrumReady += (bins, _) => spectrum = bins.Length > 0;
        engine.Process(signal[..1024]);
        bool ft8 = tuningOnly.Mode == DecodeMode.SpectrumOnly && spectrum && text.Length == 0 && new DecoderSelection("FT8").Settings(rate).Mode == DecodeMode.FT8 && new DecoderSelection("FT4").Settings(rate).Mode == DecodeMode.FT4;
        log.WriteLine($"Digital Betriebsart: DWD-RTTY: {rtty}; CW-Nachführung: {adaptiveCw}; ohne Decoder nur Spektrum, FT8/FT4 Decoder: {ft8}");
        return rtty && adaptiveCw && ft8;
    }

    private static bool TestSharedAudioInput(TextWriter log)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var firstStop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var secondStop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var restartStop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var source = new BlockingCollection<short[]>();
        using var firstBlocks = new BlockingCollection<short>();
        using var secondBlocks = new BlockingCollection<short>();
        using var closed = new SemaphoreSlim(0);
        int opened = 0, active = 0, overlaps = 0;
        const int rate = DigitalAudioInput.DefaultSampleRate;
        var device = new AudioInputDevice(0, "Testeingang");
        var input = new SharedAudioInput((_, token, ready, feed) =>
        {
            if (Interlocked.Increment(ref active) != 1) Interlocked.Increment(ref overlaps);
            Interlocked.Increment(ref opened);
            try
            {
                ready(rate);
                foreach (var samples in source.GetConsumingEnumerable(token)) feed(samples);
            }
            finally
            {
                Interlocked.Decrement(ref active);
                closed.Release();
            }
        });

        var workers = new List<Task>();
        int Start(CancellationToken token, BlockingCollection<short> destination)
        {
            var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            workers.Add(Task.Factory.StartNew(() => input.ReadFromDevice(device, token,
                value => ready.SetResult(value), samples => destination.Add(samples[0])),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            return ready.Task.WaitAsync(timeout.Token).GetAwaiter().GetResult();
        }

        try
        {
            int firstRate = Start(firstStop.Token, firstBlocks);
            int secondRate = Start(secondStop.Token, secondBlocks);
            source.Add([123]);
            bool shared = firstRate == rate && secondRate == rate &&
                firstBlocks.Take(timeout.Token) == 123 && secondBlocks.Take(timeout.Token) == 123 &&
                Volatile.Read(ref opened) == 1;

            firstStop.Cancel();
            workers[0].WaitAsync(timeout.Token).GetAwaiter().GetResult();
            source.Add([456]);
            bool independent = secondBlocks.Take(timeout.Token) == 456 && Volatile.Read(ref active) == 1;

            secondStop.Cancel();
            workers[1].WaitAsync(timeout.Token).GetAwaiter().GetResult();
            int restartedRate = Start(restartStop.Token, secondBlocks);
            source.Add([789]);
            bool restart = restartedRate == rate && secondBlocks.Take(timeout.Token) == 789 &&
                Volatile.Read(ref opened) == 2 && Volatile.Read(ref overlaps) == 0;
            restartStop.Cancel();
            for (int i = 0; i < 2; i++) closed.Wait(timeout.Token);
            log.WriteLine($"Digital Audioquelle: geteilt: {shared}; getrennt stoppbar: {independent}; Neustart: {restart}");
            return shared && independent && restart;
        }
        catch (Exception ex)
        {
            log.WriteLine($"Digital Audioquelle FEHLER: {ex}");
            return false;
        }
        finally
        {
            timeout.Cancel();
            try { Task.WhenAll(workers).GetAwaiter().GetResult(); }
            catch (Exception ex) { log.WriteLine($"Digital Audioquelle beim Beenden: {ex}"); }
        }
    }

    private static bool TestSignalPath(int rate, TextWriter log)
    {
        var engine = new DecoderEngine(new DecoderSettings(DecodeMode.Auto, rate, 600, 20, .08,
            2125, 170, 45.45, false, 1900, 120, 576));
        AutoDetectionResult? last = null;
        var text = new StringBuilder();
        bool spectrumValid = true;
        int spectrumFrames = 0;
        engine.AutoModeDetected += detection => last = detection;
        engine.TextDecoded += value => text.Append(value);
        engine.SpectrumReady += (bins, rms) =>
        {
            spectrumFrames++;
            spectrumValid &= bins.Length == 256 && float.IsFinite(rms);
        };
        void Feed(short[] signal)
        {
            for (int i = 0; i < signal.Length; i += 1024)
                engine.Process(signal[i..Math.Min(signal.Length, i + 1024)]);
        }

        Feed(new short[rate * 2]);
        bool silent = last is null && text.Length == 0;
        var random = new Random(737);
        var noise = new short[rate * 3];
        for (int i = 0; i < noise.Length; i++) noise[i] = (short)random.Next(-260, 261);
        Feed(noise);
        bool noiseRejected = last is null && text.Length == 0;

        engine.Reset();
        Feed(CreateRtty(rate, 2125, 170, 45.45, false, 2));
        bool rtty = last?.Mode == DecodeMode.RTTY && text.ToString().Contains("CQ CQ DE TEST", StringComparison.Ordinal);
        if (!rtty) log.WriteLine($"RTTY: {last?.Summary}; Text: {text}");

        last = null;
        text.Clear();
        engine.Reset();
        Feed(CreateCw(rate));
        bool cw = last is { Mode: DecodeMode.CW } && Math.Abs(last.PrimaryFrequency - 737) <= 30 &&
            Math.Abs(last.CwWpm - 20) <= 2 && text.ToString().Contains("TEST", StringComparison.Ordinal);
        if (!cw) log.WriteLine($"CW: {last?.Summary}; Text: {text}");

        bool spectrum = spectrumValid && spectrumFrames > 100;
        log.WriteLine($"Digital {rate} Hz: Stille: {silent}; Rauschen: {noiseRejected}; RTTY-Empfang: {rtty}; CW nach Wechsel: {cw}; Spektrum: {spectrum}");
        return silent && noiseRejected && rtty && cw && spectrum;
    }

    private static short[] CreateCw(int rate, double amplitude = .045, double frequency = 737,
        int wpm = 20, double noise = .008, bool disturbed = false)
    {
        // CQ CQ TEST SOS AUTO with repeatable broadband noise.
        string[] words = ["-.-. --.-", "-.-. --.-", "- . ... -", "... --- ...", ".- ..- - ---"];
        var random = new Random(20737);
        var samples = new List<short>();
        double step = 2 * Math.PI * frequency / rate;
        int unit = rate * 1200 / (1000 * wpm);
        int segment = 0;

        void Segment(int units, bool tone)
        {
            int length = unit * units;
            int ramp = rate / 250;
            bool disrupt = disturbed && ++segment % 3 == 0;
            for (int i = 0; i < length; i++)
            {
                double level = tone ? amplitude * Math.Min(1, Math.Min(i, length - 1 - i) / (double)ramp) : 0;
                if (disrupt && (tone || units >= 3) && Math.Abs(i - length / 2) < rate * .005)
                    level = tone ? 0 : amplitude * 2;
                double value = Math.Sin(samples.Count * step) * level + (random.NextDouble() * 2 - 1) * noise;
                samples.Add((short)(value * short.MaxValue));
            }
        }

        Segment(7, false);
        foreach (string word in words)
        {
            foreach (string letter in word.Split(' '))
            {
                for (int i = 0; i < letter.Length; i++)
                {
                    if (i > 0) Segment(1, false);
                    Segment(letter[i] == '.' ? 1 : 3, true);
                }
                Segment(3, false);
            }
            Segment(4, false);
        }
        return samples.ToArray();
    }

    internal static short[] CreateRtty(int rate, double mark, double shift, double baud, bool reverse, double stopBits)
    {
        var samples = new List<short>();
        double phase = 0;
        double one = reverse ? mark - shift : mark;
        double zero = reverse ? mark : mark - shift;
        void Tone(double frequency, double bits)
        {
            int count = (int)Math.Round(rate * bits / baud);
            double step = 2 * Math.PI * frequency / rate;
            for (int i = 0; i < count; i++)
            {
                samples.Add((short)(Math.Sin(phase) * short.MaxValue * .72));
                phase = (phase + step) % (2 * Math.PI);
            }
        }
        void Frame(int code)
        {
            Tone(zero, 1);
            for (int bit = 0; bit < 5; bit++) Tone((code & (1 << bit)) != 0 ? one : zero, 1);
            Tone(one, stopBits);
        }

        Tone(one, 10);
        Frame(31);
        bool figures = false;
        foreach (char character in RttyMessage)
        {
            int code = Letters.IndexOf(character);
            if (code < 0 && !figures) Frame(27);
            if (code >= 0 && figures) Frame(31);
            figures = code < 0;
            Frame(figures ? Figures.IndexOf(character) : code);
        }
        Tone(one, 10);
        return samples.ToArray();
    }
}

