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

        const int rate = DigitalAudioInput.SampleRate;
        var engine = new DecoderEngine(new DecoderSettings(DecodeMode.Auto, rate, 600, 20, .08,
            2125, 170, 45.45, false, 1900, 120, 576));
        DecodeMode lastMode = DecodeMode.Auto;
        var text = new StringBuilder();
        engine.AutoModeDetected += detection => lastMode = detection.Mode;
        engine.TextDecoded += value => text.Append(value);
        bool silent = true;
        for (int i = 0; i < 100; i++)
        {
            engine.ProcessDecodedAudio(new short[1024]);
            silent &= lastMode == DecodeMode.Auto && text.Length == 0;
        }

        engine.Reset();
        var signal = CreateRtty(rate, 2125, 170, 45.45, false, 2);
        for (int i = 0; i < signal.Length; i += 1024)
            engine.ProcessDecodedAudio(signal[i..Math.Min(signal.Length, i + 1024)]);
        bool decoded = lastMode == DecodeMode.RTTY && text.ToString().Contains("CQ CQ DE TEST", StringComparison.Ordinal);

        log.WriteLine($"Digital Auto RTTY: {auto}; SSTV: {sstv}; WSPR: {wspr}; Stille: {silent}; RTTY-Empfang: {decoded}");
        if (!decoded) log.WriteLine(text.ToString());
        return auto == "OK" && sstv == "OK" && wspr == "OK" && silent && decoded;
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

