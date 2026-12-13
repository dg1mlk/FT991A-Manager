#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace Ft991aBackup.Digital;

/// <summary>PSK31-Varicode (G3PLX): Zeichencodes ohne „00“; zwischen zwei Zeichen stehen zwei Nullen.</summary>
internal static class Psk31Varicode
{
    // Index = ASCII 0–127
    internal static readonly string[] Codes =
    [
        "1010101011", "1011011011", "1011101101", "1101110111", "1011101011", "1101011111", "1011101111", "1011111101",
        "1011111111", "11101111", "11101", "1101101111", "1011011101", "11111", "1101110101", "1110101011",
        "1011110111", "1011110101", "1110101101", "1110101111", "1101011011", "1101101011", "1101101101", "1101010111",
        "1101111011", "1101111101", "1110110111", "1101010101", "1101011101", "1110111011", "1011111011", "1101111111",
        "1", "111111111", "101011111", "111110101", "111011011", "1011010101", "1010111011", "101111111",
        "11111011", "11110111", "101101111", "111011111", "1110101", "110101", "1010111", "110101111",
        "10110111", "10111101", "11101101", "11111111", "101110111", "101011011", "101101011", "110101101",
        "110101011", "110110111", "11110101", "110111101", "111101101", "1010101", "111010111", "1010101111",
        "1010111101", "1111101", "11101011", "10101101", "10110101", "1110111", "11011011", "11111101",
        "101010101", "1111111", "111111101", "101111101", "11010111", "10111011", "11011101", "10101011",
        "11010101", "111011101", "10101111", "1101111", "1101101", "101010111", "110110101", "101011101",
        "101110101", "101111011", "1010101101", "111110111", "111101111", "111111011", "1010111111", "101101101",
        "1011011111", "1011", "1011111", "101111", "101101", "11", "111101", "1011011",
        "101011", "1101", "111101011", "10111111", "11011", "111011", "1111", "111",
        "111111", "110111111", "10101", "10111", "101", "110111", "1111011", "1101011",
        "11011111", "1011101", "111010101", "1010110111", "110111011", "1010110101", "1011010111", "1110110101",
    ];

    private static readonly Dictionary<string, char> Lookup = Build();

    private static Dictionary<string, char> Build()
    {
        var d = new Dictionary<string, char>();
        for (int i = 0; i < Codes.Length; i++) d[Codes[i]] = (char)i;
        return d;
    }

    internal static bool TryDecode(string code, out char c) => Lookup.TryGetValue(code, out c);

    /// <summary>Prüft die Tabelle: 128 Einträge, eindeutig, nur 0/1, beginnt und endet mit 1, kein „00“.</summary>
    internal static bool TableValid()
    {
        if (Codes.Length != 128 || Lookup.Count != 128) return false;
        foreach (var c in Codes)
            if (c.Length == 0 || c[0] != '1' || c[^1] != '1' || c.Contains("00", StringComparison.Ordinal) || c.Trim('0', '1').Length != 0) return false;
        return Codes[' '] == "1" && Codes['e'] == "11";
    }
}

/// <summary>
/// PSK31-Empfänger (BPSK, 31,25 Baud): Mischung auf Basisband, Mittelung über 1/16 Symbol, Symbolfilter (gleitender
/// Mittelwert über ein Symbol), Takt aus der Amplitude je Unterabtastung, Bit aus der Phasendifferenz
/// (gleich = 1, Umkehr = 0), Frequenznachführung (AFC) und Rauschsperre über die Phasenqualität.
/// </summary>
internal sealed class Psk31Decoder
{
    private const double Baud = 31.25;
    private const int Sub = 16; // Unterabtastungen je Symbol

    private readonly int _rate;
    private double _carrier;
    private readonly double _startCarrier;
    private double _phase;
    private double _accI, _accQ, _accN, _subPos;
    private readonly double _subLen;
    private readonly double[] _histI = new double[Sub], _histQ = new double[Sub];
    private double _sumI, _sumQ;
    private int _histPos;
    private readonly double[] _binAmp = new double[Sub];
    private int _subIndex, _sampleAt;
    private double _prevI, _prevQ;
    private bool _havePrev;
    private double _quality;
    private double _afcR, _afcI, _sqPrevR, _sqPrevI;
    private string _bits = "";

    public event Action<string>? TextDecoded;

    /// <summary>Aktuelle (nachgeführte) Tonfrequenz in Hz.</summary>
    public double Carrier => _carrier;
    /// <summary>Signalqualität 0–1 (1 = saubere Phasensprünge).</summary>
    public double Quality => _quality;

    public Psk31Decoder(int sampleRate, double carrierHz)
    {
        _rate = sampleRate;
        _carrier = _startCarrier = carrierHz;
        _subLen = sampleRate / (Baud * Sub);
    }

    public void Process(short[] samples)
    {
        foreach (var s in samples)
        {
            double x = s / 32768.0;
            _accI += x * Math.Cos(_phase);
            _accQ -= x * Math.Sin(_phase);
            _accN++;
            _phase += 2 * Math.PI * _carrier / _rate;
            if (_phase > Math.PI) _phase -= 2 * Math.PI;
            _subPos += 1;
            if (_subPos >= _subLen)
            {
                _subPos -= _subLen;
                SubSample(_accI / _accN, _accQ / _accN);
                _accI = _accQ = _accN = 0;
            }
        }
    }

    private void SubSample(double i, double q)
    {
        // Symbolfilter: gleitender Mittelwert über ein Symbol (16 Unterabtastungen)
        _sumI += i - _histI[_histPos]; _sumQ += q - _histQ[_histPos];
        _histI[_histPos] = i; _histQ[_histPos] = q;
        _histPos = (_histPos + 1) % Sub;
        double fi = _sumI / Sub, fq = _sumQ / Sub;

        // AFC: Quadrieren entfernt die BPSK-Modulation; die Drehung von z² je Unterabtastung entspricht der doppelten Ablage.
        double wr = fi * fi - fq * fq, wi = 2 * fi * fq;
        _afcR = _afcR * 0.98 + (wr * _sqPrevR + wi * _sqPrevI) * 0.02;
        _afcI = _afcI * 0.98 + (wi * _sqPrevR - wr * _sqPrevI) * 0.02;
        _sqPrevR = wr; _sqPrevI = wi;
        if (_afcR * _afcR + _afcI * _afcI > 1e-20)
        {
            double offset = Math.Atan2(_afcI, _afcR) * (Baud * Sub) / (4 * Math.PI);
            _carrier = Math.Clamp(_carrier + Math.Clamp(offset * 0.01, -0.5, 0.5), _startCarrier - 80, _startCarrier + 80);
        }

        // Takt: in der Symbolmitte ist der gefilterte Betrag am größten
        double amp = Math.Sqrt(fi * fi + fq * fq);
        _binAmp[_subIndex] = _binAmp[_subIndex] * 0.985 + amp * 0.015;
        int best = 0;
        for (int k = 1; k < Sub; k++) if (_binAmp[k] > _binAmp[best]) best = k;
        int bin = _subIndex;
        _subIndex = (_subIndex + 1) % Sub;
        if (bin != _sampleAt) return; // genau eine Entscheidung je Symbol
        // Abtastzeitpunkt schrittweise zur Stelle mit dem größten Betrag ziehen (Symbolmitte nach dem Filter)
        if (_binAmp[best] < _binAmp[_sampleAt] * 1.03) best = _sampleAt; // Totzone: nur bei deutlichem Unterschied nachstellen
        int diff = ((best - _sampleAt + Sub + Sub / 2) % Sub) - Sub / 2;
        if (diff > 0) _sampleAt = (_sampleAt + 1) % Sub;
        else if (diff < 0) _sampleAt = (_sampleAt + Sub - 1) % Sub;

        if (!_havePrev) { _prevI = fi; _prevQ = fq; _havePrev = true; return; }
        // Phasendifferenz zum vorigen Symbol
        double dr = fi * _prevI + fq * _prevQ, di = fq * _prevI - fi * _prevQ;
        _prevI = fi; _prevQ = fq;
        double mag = Math.Sqrt(dr * dr + di * di);
        if (mag < 1e-12) return;
        double angle = Math.Atan2(di, dr);
        bool one = dr > 0;

        // Qualität: bei BPSK liegt die Differenz nahe 0° oder 180° → cos(2·Winkel) ≈ 1; Rauschen ≈ 0
        _quality = _quality * 0.9 + Math.Cos(2 * angle) * 0.1;

        Bit(one);
    }

    private void Bit(bool one)
    {
        if (one)
        {
            _bits += '1';
            if (_bits.Length > 12) _bits = ""; // kein gültiger Code
            return;
        }
        if (_bits.Length == 0) return;       // Leerlauf (nur Phasenumkehr)
        if (_bits[^1] == '0')
        {
            string code = _bits[..^1];
            _bits = "";
            if (_quality > 0.35 && Psk31Varicode.TryDecode(code, out var c))
            {
                if (c == '\n' || c == '\r') TextDecoded?.Invoke(c == '\n' ? "\n" : "");
                else if (c >= ' ' && c != (char)127) TextDecoded?.Invoke(c.ToString());
            }
            return;
        }
        _bits += '0';
    }
}

/// <summary>PSK31-Sender (nur Testsignal für den Selbsttest – es wird nichts an die Soundkarte ausgegeben).</summary>
internal static class Psk31Encoder
{
    /// <summary>Bitfolge: Vorlauf (Phasenumkehren), Text in Varicode mit „00“, Nachlauf (Träger).</summary>
    internal static string Bits(string text, int preamble = 32, int postamble = 32)
    {
        var sb = new StringBuilder(new string('0', preamble));
        foreach (var ch in text)
        {
            int c = ch;
            if (c < 0 || c > 127) c = '?';
            sb.Append(Psk31Varicode.Codes[c]).Append("00");
        }
        sb.Append('1', postamble);
        return sb.ToString();
    }

    /// <summary>Erzeugt PSK31 mit Kosinus-Übergängen bei Phasenumkehr (schmales Spektrum wie im Original).</summary>
    internal static short[] Audio(string text, int sampleRate, double carrierHz, double amplitude = 0.4)
    {
        string bits = Bits(text);
        double spb = sampleRate / 31.25;
        int total = (int)Math.Ceiling(bits.Length * spb);
        var outp = new short[total];
        double sign = 1, phase = 0;
        for (int n = 0; n < total; n++)
        {
            int k = Math.Min(bits.Length - 1, (int)(n / spb));
            double t = n / spb - k; // 0..1 innerhalb des Symbols
            bool reverse = bits[k] == '0';
            double a = reverse ? sign * Math.Cos(Math.PI * t) : sign;
            if (n + 1 < total && (int)((n + 1) / spb) != k && reverse) sign = -sign;
            outp[n] = (short)Math.Round(32767 * amplitude * a * Math.Cos(phase));
            phase += 2 * Math.PI * carrierHz / sampleRate;
            if (phase > Math.PI) phase -= 2 * Math.PI;
        }
        return outp;
    }
}
