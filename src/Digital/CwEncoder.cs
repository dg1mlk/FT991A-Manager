// CW als Audiosignal (für Betrieb in DATA-USB oder Tests): Morse nach PARIS-Zeitmaß, wahlweise Farnsworth,
// Ein-/Ausschwingen mit 5 ms Kosinusflanke gegen Tastklicks.
// Das Programm sendet damit nichts – nur Selbsttest; Senden erst nach Freigabe (TxGuard, Konzept „Senden“).
// Hinweis: Normal-CW tastet der FT-991A selbst (eingebauter Keyer); dieser Encoder ist für Audio-Betrieb gedacht.
#nullable enable
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Ft991aBackup.Digital;

internal static class CwEncoder
{
    private static readonly Dictionary<char, string> Codes = new()
    {
        ['A'] = ".-", ['B'] = "-...", ['C'] = "-.-.", ['D'] = "-..", ['E'] = ".", ['F'] = "..-.", ['G'] = "--.", ['H'] = "....",
        ['I'] = "..", ['J'] = ".---", ['K'] = "-.-", ['L'] = ".-..", ['M'] = "--", ['N'] = "-.", ['O'] = "---", ['P'] = ".--.",
        ['Q'] = "--.-", ['R'] = ".-.", ['S'] = "...", ['T'] = "-", ['U'] = "..-", ['V'] = "...-", ['W'] = ".--", ['X'] = "-..-",
        ['Y'] = "-.--", ['Z'] = "--..",
        ['0'] = "-----", ['1'] = ".----", ['2'] = "..---", ['3'] = "...--", ['4'] = "....-", ['5'] = ".....", ['6'] = "-....",
        ['7'] = "--...", ['8'] = "---..", ['9'] = "----.",
        ['.'] = ".-.-.-", [','] = "--..--", ['?'] = "..--..", ['/'] = "-..-.", ['='] = "-...-", ['+'] = ".-.-.", ['-'] = "-....-",
        ['@'] = ".--.-.", ['\''] = ".----.", ['('] = "-.--.", [')'] = "-.--.-", [':'] = "---...", ['"'] = ".-..-.",
        ['Ä'] = ".-.-", ['Ö'] = "---.", ['Ü'] = "..--"
    };

    /// <summary>Zeichen zu einem Punkt-Strich-Muster (z. B. ".-" → A), null wenn unbekannt. Für die Bakenauswertung.</summary>
    internal static char? CharOf(string code)
    {
        foreach (var kv in Codes) if (kv.Value == code) return kv.Key;
        return null;
    }

    /// <summary>Zeichen ohne Morsezeichen (leer, wenn alles geht). Betriebszeichen in spitzen Klammern sind erlaubt, z. B. &lt;SK&gt;.</summary>
    internal static string Unsupported(string text)
    {
        var bad = new List<char>();
        foreach (var c in Regex.Replace(text.ToUpperInvariant(), "<[A-Z]{2,3}>", ""))
            if (!char.IsWhiteSpace(c) && !Codes.ContainsKey(c) && !bad.Contains(c)) bad.Add(c);
        return new string(bad.ToArray());
    }

    /// <summary>Text → Morse ("." und "-", Zeichen durch " ", Wörter durch " / "). &lt;AR&gt;, &lt;SK&gt;, &lt;KN&gt; usw. werden ohne Pause gegeben.</summary>
    internal static string Morse(string text)
    {
        var words = new List<string>();
        foreach (var word in Regex.Split(text.Trim().ToUpperInvariant(), @"\s+"))
        {
            var letters = new List<string>();
            for (var i = 0; i < word.Length; i++)
            {
                var prosign = Regex.Match(word[i..], "^<([A-Z]{2,3})>");
                if (prosign.Success)
                {
                    var joined = "";
                    foreach (var c in prosign.Groups[1].Value) joined += Codes[c];
                    letters.Add(joined);
                    i += prosign.Length - 1;
                }
                else if (Codes.TryGetValue(word[i], out var code)) letters.Add(code);
            }
            if (letters.Count > 0) words.Add(string.Join(' ', letters));
        }
        return string.Join(" / ", words);
    }

    /// <summary>
    /// Audio (-1 … 1). wpm: Zeichentempo (PARIS, Punkt = 1,2 s / wpm). farnsworthWpm &gt; 0 und kleiner als wpm:
    /// Zeichen im vollen Tempo, Pausen zwischen Zeichen und Wörtern gedehnt auf das langsamere Gesamttempo.
    /// </summary>
    internal static float[] Audio(string text, int sampleRate, double toneHz = 700, double wpm = 20, double farnsworthWpm = 0,
        double amplitude = 1.0)
    {
        var dit = 1.2 / wpm;
        // Farnsworth (ARRL): zusätzliche Pause je Einheit aus dem Unterschied der beiden Tempi
        var gap = dit;
        if (farnsworthWpm > 0 && farnsworthWpm < wpm)
            gap = (60.0 * wpm - 37.2 * farnsworthWpm) / (wpm * farnsworthWpm) / 19.0;
        var parts = new List<(bool On, double Seconds)> { (false, 0.1) };
        foreach (var word in Morse(text).Split(" / "))
        {
            var letters = word.Split(' ');
            for (var l = 0; l < letters.Length; l++)
            {
                for (var e = 0; e < letters[l].Length; e++)
                {
                    parts.Add((true, letters[l][e] == '-' ? 3 * dit : dit));
                    if (e + 1 < letters[l].Length) parts.Add((false, dit));
                }
                if (l + 1 < letters.Length) parts.Add((false, 3 * gap));
            }
            parts.Add((false, 7 * gap));
        }
        parts.Add((false, 0.1));

        var total = 0;
        foreach (var p in parts) total += (int)Math.Round(p.Seconds * sampleRate);
        var signal = new float[total];
        var ramp = Math.Max(1, sampleRate / 200); // 5 ms
        var step = 2 * Math.PI * toneHz / sampleRate;
        var position = 0;
        foreach (var (on, seconds) in parts)
        {
            var length = (int)Math.Round(seconds * sampleRate);
            if (on)
            {
                var r = Math.Min(ramp, length / 2);
                for (var i = 0; i < length; i++)
                {
                    var edge = Math.Min(i, length - 1 - i);
                    var env = edge >= r ? 1.0 : (1 - Math.Cos(Math.PI * edge / r)) / 2;
                    // Phase läuft über das ganze Signal durch (keine Sprünge zwischen Elementen)
                    signal[position + i] = (float)(amplitude * env * Math.Sin(step * (position + i)));
                }
            }
            position += length;
        }
        return signal;
    }
}
