#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
        return auto == "OK" && sstv == "OK" && wspr == "OK" && sharedInput && modeSelection && weakCw && spectrumTuning && defaultRate && alternateRate && psk;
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

        var tuningOnly = new DecoderSelection("FT8").Settings(rate);
        engine.Configure(tuningOnly);
        text.Clear();
        bool spectrum = false;
        engine.SpectrumReady += (bins, _) => spectrum = bins.Length > 0;
        engine.Process(signal[..1024]);
        bool ft8 = tuningOnly.Mode == DecodeMode.SpectrumOnly && spectrum && text.Length == 0;
        log.WriteLine($"Digital Betriebsart: DWD-RTTY: {rtty}; CW-Nachführung: {adaptiveCw}; FT8 nur Spektrum: {ft8}");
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

