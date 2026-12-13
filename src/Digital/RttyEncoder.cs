// RTTY-Sendesignal (AFSK): Baudot/ITA2 mit Buchstaben-/Ziffernumschaltung, phasenstetige Töne,
// weiche Frequenzübergänge (gegen Tastklicks und breites Spektrum), weiches Ein- und Ausblenden.
// Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard, Konzept „Senden“).
#nullable enable
using System;
using System.Collections.Generic;

namespace Ft991aBackup.Digital;

internal static class RttyEncoder
{
    // gleiche Tabellen wie im Decoder (DecoderEngine): Index = 5-Bit-Code
    private const string Letters = "\0E\nA SIU\rDRJNFCKTZLWHYPQOBG\0MXV\0";
    private const string Figures = "\03\n- '87\r$4\0,!:(5\")2#6019?&\0./;\0";
    internal const int Ltrs = 31, Figs = 27;

    /// <summary>Zeichen, die sich nicht senden lassen (z. B. Umlaute); leer, wenn alles geht.</summary>
    internal static string Unsupported(string text)
    {
        var bad = new List<char>();
        foreach (var c in text.ToUpperInvariant())
            if (c != '\r' && c != '\n' && Letters.IndexOf(c) < 1 && Figures.IndexOf(c) < 1 && !bad.Contains(c)) bad.Add(c);
        return new string(bad.ToArray());
    }

    /// <summary>
    /// Text → 5-Bit-Codes. Beginnt mit zwei LTRS zum Einrasten; Zeilenende wird CR LF.
    /// Nach einem Leerzeichen wird vor Ziffern erneut FIGS gesendet (passt zu Empfängern mit und ohne „Unshift on Space“).
    /// Nicht darstellbare Zeichen werden ausgelassen.
    /// </summary>
    internal static List<int> Codes(string text)
    {
        var codes = new List<int> { Ltrs, Ltrs };
        var figures = false;
        var afterSpace = false;
        foreach (var raw in text.Replace("\r\n", "\n").ToUpperInvariant())
        {
            if (raw == '\n') { codes.Add(8); codes.Add(2); afterSpace = true; continue; } // CR LF
            if (raw == ' ') { codes.Add(4); afterSpace = true; continue; }
            var letter = Letters.IndexOf(raw);
            var figure = Figures.IndexOf(raw);
            if (letter > 0)
            {
                if (figures) { codes.Add(Ltrs); figures = false; }
                codes.Add(letter);
            }
            else if (figure > 0)
            {
                if (!figures || afterSpace) { codes.Add(Figs); figures = true; }
                codes.Add(figure);
            }
            else continue;
            afterSpace = false;
        }
        return codes;
    }

    /// <summary>
    /// Audio (-1 … 1). Mark = markHz (höherer Ton), Space = markHz - shiftHz; reverse tauscht beide.
    /// Je Zeichen: 1 Startbit (Space), 5 Datenbits (LSB zuerst), stopBits Stoppbits (Mark). Vor- und Nachlauf je 0,3 s Mark.
    /// </summary>
    internal static float[] Audio(string text, int sampleRate, double markHz = 2125, double shiftHz = 170, double baud = 45.45,
        bool reverse = false, double stopBits = 1.5, double amplitude = 1.0)
    {
        double one = reverse ? markHz - shiftHz : markHz, zero = reverse ? markHz : markHz - shiftHz;
        // Frequenzverlauf: Bitfolge als Liste (Frequenz, Dauer in Bit)
        var bits = new List<(double Hz, double Length)> { (one, 0.3 * baud) };
        foreach (var code in Codes(text))
        {
            bits.Add((zero, 1));
            for (var b = 0; b < 5; b++) bits.Add(((code >> b & 1) != 0 ? one : zero, 1));
            bits.Add((one, stopBits));
        }
        bits.Add((one, 0.3 * baud));

        var samplesPerBit = sampleRate / baud;
        var total = 0.0;
        foreach (var b in bits) total += b.Length;
        var count = (int)Math.Round(total * samplesPerBit);
        var frequency = new double[count];
        double position = 0;
        foreach (var (hz, length) in bits)
        {
            int from = (int)Math.Round(position * samplesPerBit), to = Math.Min(count, (int)Math.Round((position + length) * samplesPerBit));
            for (var i = from; i < to; i++) frequency[i] = hz;
            position += length;
        }
        // Übergänge mit Kosinus-Flanke über 20 % eines Bits glätten (gleitender Mittelwert mit Kosinusfenster)
        var half = Math.Max(1, (int)(0.1 * samplesPerBit));
        var kernel = new double[2 * half + 1];
        double sum = 0;
        for (var i = 0; i < kernel.Length; i++) { kernel[i] = 1 - Math.Cos(2 * Math.PI * (i + 1) / (kernel.Length + 1)); sum += kernel[i]; }
        var smooth = new double[count];
        for (var i = 0; i < count; i++)
        {
            double v = 0;
            for (var k = -half; k <= half; k++) v += frequency[Math.Clamp(i + k, 0, count - 1)] * kernel[k + half];
            smooth[i] = v / sum;
        }

        var signal = new float[count];
        double phase = 0;
        for (var i = 0; i < count; i++)
        {
            signal[i] = (float)(amplitude * Math.Sin(phase));
            phase += 2 * Math.PI * smooth[i] / sampleRate;
            if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
        }
        var ramp = Math.Min(count / 2, sampleRate / 200); // 5 ms
        for (var i = 0; i < ramp; i++)
        {
            var env = (float)((1 - Math.Cos(Math.PI * i / ramp)) / 2);
            signal[i] *= env;
            signal[count - 1 - i] *= env;
        }
        return signal;
    }
}
