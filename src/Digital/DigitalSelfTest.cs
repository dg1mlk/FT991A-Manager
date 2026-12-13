#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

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
        bool defaultRate = TestSignalPath(DigitalAudioInput.DefaultSampleRate, log);
        bool alternateRate = TestSignalPath(DigitalAudioInput.AlternateSampleRate, log);
        return auto == "OK" && sstv == "OK" && wspr == "OK" && defaultRate && alternateRate;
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

    private static short[] CreateCw(int rate)
    {
        // CQ CQ TEST SOS AUTO at 737 Hz and 20 WPM, with low-level broadband noise.
        string[] words = ["-.-. --.-", "-.-. --.-", "- . ... -", "... --- ...", ".- ..- - ---"];
        var random = new Random(20737);
        var samples = new List<short>();
        double step = 2 * Math.PI * 737 / rate;
        int unit = rate * 60 / 1000;

        void Segment(int units, bool tone)
        {
            int length = unit * units;
            int ramp = rate / 250;
            for (int i = 0; i < length; i++)
            {
                double level = tone ? .045 * Math.Min(1, Math.Min(i, length - 1 - i) / (double)ramp) : 0;
                double value = Math.Sin(samples.Count * step) * level + (random.NextDouble() * 2 - 1) * .008;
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

