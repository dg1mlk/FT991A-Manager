// WSPR-Sendesignal: 162 Symbole, 4-FSK mit 1,46 Hz Tonabstand, 0,683 s je Symbol, phasenstetig.
// Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard, Konzept „Senden“).
#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal static class WsprEncoder
{
    internal const double ToneSpacing = 12000.0 / 8192.0, SymbolPeriod = 8192.0 / 12000.0;

    /// <summary>Rufzeichen, 4er-Locator, Leistung (dBm: 0, 3, 7, 10 … 60) → 162 Symbole; null bei ungültigen Angaben.</summary>
    internal static byte[]? Symbols(string callsign, string locator, int dbm) => WsprDecoder.EncodeSymbols(callsign, locator, dbm);

    /// <summary>Audio (-1 … 1), 162 × 0,683 s ≈ 110,6 s. centerHz ist die Signalmitte (z. B. 1500 Hz).</summary>
    internal static float[] Audio(byte[] symbols, int sampleRate, double centerHz, double amplitude = 1.0)
    {
        var total = (int)Math.Round(symbols.Length * SymbolPeriod * sampleRate);
        var signal = new float[total];
        double phase = 0;
        for (var n = 0; n < total; n++)
        {
            var symbol = Math.Min(symbols.Length - 1, (int)(n / (SymbolPeriod * sampleRate)));
            signal[n] = (float)(amplitude * Math.Sin(phase));
            phase += 2 * Math.PI * (centerHz + (symbols[symbol] - 1.5) * ToneSpacing) / sampleRate;
            if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
        }
        // 10 ms weiches Ein- und Ausblenden gegen Tastklicks
        var ramp = Math.Max(1, sampleRate / 100);
        for (var i = 0; i < ramp && i < total / 2; i++)
        {
            var env = (float)((1 - Math.Cos(Math.PI * i / ramp)) / 2);
            signal[i] *= env;
            signal[total - 1 - i] *= env;
        }
        return signal;
    }
}
