// FT8/FT4-Kern: Nachricht packen/entpacken (77 Bit), CRC-14, LDPC (174,91) kodieren und dekodieren, Töne.
// Portiert aus ft8_lib von Kārlis Goba (MIT-Lizenz, siehe THIRD-PARTY-NOTICES.txt). Kein Code aus WSJT-X.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ft991aBackup.Digital;

/// <summary>Merkt sich Rufzeichen zu ihren Hash-Werten (für &lt;…&gt;-Rufzeichen in FT8-Meldungen).</summary>
internal sealed class FtxCallHash
{
    private readonly Dictionary<uint, string> _calls = new();
    private readonly object _gate = new();

    internal void Save(string call, uint n22)
    {
        lock (_gate)
        {
            if (_calls.Count > 5000) _calls.Clear();
            _calls[n22] = call;
        }
    }

    /// <summary>bits = 22, 12 oder 10.</summary>
    internal string? Lookup(int bits, uint hash)
    {
        lock (_gate)
            foreach (var pair in _calls)
                if ((bits == 22 ? pair.Key : bits == 12 ? pair.Key >> 10 : pair.Key >> 12) == hash) return pair.Value;
        return null;
    }
}

internal static partial class Ftx
{
    internal const int N = 174, K = 91, M = 83;
    internal const int Ft8Symbols = 79;
    internal static readonly byte[] Costas = [3, 1, 4, 0, 6, 5, 2];
    internal static readonly byte[] Gray = [0, 1, 3, 2, 5, 6, 4, 7];

    private const uint Ntokens = 2063592, Max22 = 4194304;
    private const int MaxGrid4 = 32400;
    private const string Full = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?";
    private const string AlnumSpaceSlash = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ/";
    private const string AlnumSpace = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string LettersSpace = " ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Numeric = "0123456789";

    // ------------------------------------------------------------------ CRC und LDPC

    internal static ushort Crc(byte[] message, int bits)
    {
        int remainder = 0, index = 0;
        for (var bit = 0; bit < bits; bit++)
        {
            if (bit % 8 == 0) remainder ^= message[index++] << 6;
            remainder = (remainder & 0x2000) != 0 ? (remainder << 1) ^ 0x2757 : remainder << 1;
            remainder &= 0x3FFF;
        }
        return (ushort)remainder;
    }

    /// <summary>77 Bit Nutzdaten (10 Byte) + CRC-14 = 91 Bit (12 Byte).</summary>
    private static byte[] AddCrc(byte[] payload)
    {
        var a91 = new byte[12];
        Array.Copy(payload, a91, 10);
        a91[9] &= 0xF8;
        a91[10] = 0;
        var crc = Crc(a91, 82);
        a91[9] |= (byte)(crc >> 11);
        a91[10] = (byte)(crc >> 3);
        a91[11] = (byte)(crc << 5);
        return a91;
    }

    private static int Parity8(int x) { x ^= x >> 4; x ^= x >> 2; x ^= x >> 1; return x & 1; }

    /// <summary>91 Bit → 174 Bit Codewort (22 Byte, MSB zuerst).</summary>
    private static byte[] Encode174(byte[] a91)
    {
        var codeword = new byte[22];
        Array.Copy(a91, codeword, 12);
        int mask = 0x80 >> (K % 8), index = 11;
        for (var i = 0; i < M; i++)
        {
            var sum = 0;
            for (var j = 0; j < 12; j++) sum ^= Parity8(a91[j] & Generator[i, j]);
            if (sum != 0) codeword[index] |= (byte)mask;
            mask >>= 1;
            if (mask == 0) { mask = 0x80; index++; }
        }
        return codeword;
    }

    /// <summary>Zahl der verletzten Prüfgleichungen (0 = gültiges Codewort).</summary>
    internal static int ParityErrors(byte[] bits174)
    {
        var errors = 0;
        for (var m = 0; m < M; m++)
        {
            var x = 0;
            for (var i = 0; i < NumRows[m]; i++) x ^= bits174[Nm[m, i] - 1];
            if (x != 0) errors++;
        }
        return errors;
    }

    /// <summary>Belief-Propagation-Dekodierung. llr &gt; 0 bedeutet Bit 1. Liefert die verbliebenen Paritätsfehler.</summary>
    internal static int DecodeLdpc(float[] llr, int iterations, byte[] plain)
    {
        var tov = new float[N, 3];
        var toc = new float[M, 7];
        var minErrors = M;
        for (var iter = 0; iter < iterations; iter++)
        {
            var sum = 0;
            for (var n = 0; n < N; n++)
            {
                plain[n] = (byte)(llr[n] + tov[n, 0] + tov[n, 1] + tov[n, 2] > 0 ? 1 : 0);
                sum += plain[n];
            }
            if (sum == 0) break;
            var errors = ParityErrors(plain);
            if (errors < minErrors) { minErrors = errors; if (errors == 0) break; }

            for (var m = 0; m < M; m++)
                for (var ni = 0; ni < NumRows[m]; ni++)
                {
                    var n = Nm[m, ni] - 1;
                    var t = llr[n];
                    for (var mi = 0; mi < 3; mi++) if (Mn[n, mi] - 1 != m) t += tov[n, mi];
                    toc[m, ni] = FastTanh(-t / 2);
                }
            for (var n = 0; n < N; n++)
                for (var mi = 0; mi < 3; mi++)
                {
                    var m = Mn[n, mi] - 1;
                    var t = 1f;
                    for (var ni = 0; ni < NumRows[m]; ni++) if (Nm[m, ni] - 1 != n) t *= toc[m, ni];
                    tov[n, mi] = -2 * FastAtanh(t);
                }
        }
        return minErrors;
    }

    private static float FastTanh(float x)
    {
        if (x < -4.97f) return -1;
        if (x > 4.97f) return 1;
        var x2 = x * x;
        return x * (945f + x2 * (105f + x2)) / (945f + x2 * (420f + x2 * 15f));
    }

    private static float FastAtanh(float x)
    {
        var x2 = x * x;
        return x * (945f + x2 * (-735f + x2 * 64f)) / (945f + x2 * (-1050f + x2 * 225f));
    }

    /// <summary>Prüft dekodierte 174 Bit: CRC stimmt → 10 Byte Nutzdaten (77 Bit), sonst null.</summary>
    internal static byte[]? CheckCrc(byte[] plain174)
    {
        var a91 = new byte[12];
        for (var i = 0; i < K; i++) if (plain174[i] != 0) a91[i / 8] |= (byte)(0x80 >> (i % 8));
        var extracted = ((a91[9] & 0x07) << 11) | (a91[10] << 3) | (a91[11] >> 5);
        a91[9] &= 0xF8;
        a91[10] = 0;
        a91[11] = 0;
        if (Crc(a91, 82) != extracted) return null;
        var payload = new byte[10];
        Array.Copy(a91, payload, 10);
        return payload;
    }

    /// <summary>10 Byte Nutzdaten → 79 FT8-Töne (0–7): Costas 7 · Daten 29 · Costas 7 · Daten 29 · Costas 7.</summary>
    internal static byte[] Ft8Tones(byte[] payload)
    {
        var codeword = Encode174(AddCrc(payload));
        var tones = new byte[Ft8Symbols];
        var bit = 0;
        for (var i = 0; i < Ft8Symbols; i++)
        {
            if (i < 7) tones[i] = Costas[i];
            else if (i >= 36 && i < 43) tones[i] = Costas[i - 36];
            else if (i >= 72) tones[i] = Costas[i - 72];
            else
            {
                var bits3 = 0;
                for (var b = 0; b < 3; b++, bit++) bits3 = (bits3 << 1) | ((codeword[bit / 8] >> (7 - bit % 8)) & 1);
                tones[i] = Gray[bits3];
            }
        }
        return tones;
    }

    internal static readonly byte[,] Costas4 = { { 0, 1, 3, 2 }, { 1, 0, 2, 3 }, { 2, 3, 1, 0 }, { 3, 2, 0, 1 } };
    internal static readonly byte[] Gray4 = [0, 1, 3, 2];
    private static readonly byte[] Ft4Xor = [0x4A, 0x5E, 0x89, 0xB4, 0xB0, 0x8A, 0x79, 0x55, 0xBE, 0x28];

    /// <summary>FT4 verwürfelt die 77 Bit vor CRC und LDPC (keine langen Nullfolgen); zweimal angewandt hebt es sich auf.</summary>
    internal static void Ft4Scramble(byte[] payload)
    {
        for (var i = 0; i < 10; i++) payload[i] ^= Ft4Xor[i];
    }

    /// <summary>10 Byte Nutzdaten → 105 FT4-Töne (0–3): Rampe · Costas · 29 Daten · Costas · 29 · Costas · 29 · Costas · Rampe.</summary>
    internal static byte[] Ft4Tones(byte[] payload)
    {
        var scrambled = (byte[])payload.Clone();
        Ft4Scramble(scrambled);
        var codeword = Encode174(AddCrc(scrambled));
        var tones = new byte[105];
        var bit = 0;
        for (var i = 0; i < 105; i++)
        {
            if (i == 0 || i == 104) tones[i] = 0;
            else if (i is >= 1 and < 5) tones[i] = Costas4[0, i - 1];
            else if (i is >= 34 and < 38) tones[i] = Costas4[1, i - 34];
            else if (i is >= 67 and < 71) tones[i] = Costas4[2, i - 67];
            else if (i is >= 100 and < 104) tones[i] = Costas4[3, i - 100];
            else
            {
                var bits2 = 0;
                for (var b = 0; b < 2; b++, bit++) bits2 = (bits2 << 1) | ((codeword[bit / 8] >> (7 - bit % 8)) & 1);
                tones[i] = Gray4[bits2];
            }
        }
        return tones;
    }

    /// <summary>Für den Selbsttest: das zu den Nutzdaten gehörende Codewort als Bits.</summary>
    internal static byte[] CodewordBits(byte[] payload)
    {
        var codeword = Encode174(AddCrc(payload));
        var bits = new byte[N];
        for (var i = 0; i < N; i++) bits[i] = (byte)((codeword[i / 8] >> (7 - i % 8)) & 1);
        return bits;
    }

    // ------------------------------------------------------------------ Nachricht packen

    private static int Index(string table, char c) => table.IndexOf(c);

    /// <summary>Hash eines Rufzeichens (22 Bit) wie in der FT8-Spezifikation; speichert es in der Tabelle.</summary>
    private static uint HashCall(string call, FtxCallHash? table)
    {
        ulong n58 = 0;
        for (var i = 0; i < 11; i++)
        {
            var j = i < call.Length ? Index(AlnumSpaceSlash, call[i]) : 0;
            if (j < 0) j = 0;
            n58 = 38 * n58 + (ulong)j;
        }
        var n22 = (uint)((47055833459ul * n58) >> (64 - 22)) & 0x3FFFFF;
        table?.Save(call, n22);
        return n22;
    }

    private static bool ValidCallChars(string call) => call.Length > 0 && call.All(c => AlnumSpaceSlash.IndexOf(c) > 0);

    private static int PackBaseCall(string call, int length)
    {
        if (length <= 2) return -1;
        var c6 = "      ".ToCharArray();
        var s = call.Substring(0, length);
        if (s.StartsWith("3DA0", StringComparison.Ordinal) && length > 4 && length <= 7) { "3D0".CopyTo(0, c6, 0, 3); s.CopyTo(4, c6, 3, length - 4); }
        else if (s.StartsWith("3X", StringComparison.Ordinal) && char.IsAsciiLetter(s[2]) && length <= 7) { c6[0] = 'Q'; s.CopyTo(2, c6, 1, length - 2); }
        else if (char.IsAsciiDigit(s[2]) && length <= 6) s.CopyTo(0, c6, 0, length);
        else if (char.IsAsciiDigit(s[1]) && length <= 5) s.CopyTo(0, c6, 1, length);
        else return -1;
        int i0 = Index(AlnumSpace, c6[0]), i1 = Index(Alnum, c6[1]), i2 = Index(Numeric, c6[2]);
        int i3 = Index(LettersSpace, c6[3]), i4 = Index(LettersSpace, c6[4]), i5 = Index(LettersSpace, c6[5]);
        if (i0 < 0 || i1 < 0 || i2 < 0 || i3 < 0 || i4 < 0 || i5 < 0) return -1;
        return ((((i0 * 36 + i1) * 10 + i2) * 27 + i3) * 27 + i4) * 27 + i5;
    }

    /// <summary>"CQ DX", "CQ 123", "CQ POTA": Zahl des Zusatzes, sonst -1.</summary>
    private static int CqModifier(string token)
    {
        int digits = 0, letters = 0, m = 0;
        foreach (var c in token.Take(5))
        {
            if (char.IsAsciiDigit(c)) digits++;
            else if (char.IsAsciiLetterUpper(c)) { letters++; m = 27 * m + (c - 'A' + 1); }
            else return -1;
        }
        if (token.Length > 4) return -1;
        if (digits == 3 && letters == 0) return int.Parse(token, CultureInfo.InvariantCulture);
        if (digits == 0 && letters is > 0 and <= 4) return 1000 + m;
        return -1;
    }

    private static long Pack28(string call, FtxCallHash? table, out int ip)
    {
        ip = 0;
        if (call == "DE") return 0;
        if (call == "QRZ") return 1;
        if (call == "CQ") return 2;
        if (call.StartsWith("CQ ", StringComparison.Ordinal))
        {
            var v = CqModifier(call[3..]);
            return v < 0 ? -1 : 3 + v;
        }
        var baseLength = call.Length;
        if (call.EndsWith("/P", StringComparison.Ordinal) || call.EndsWith("/R", StringComparison.Ordinal)) { ip = 1; baseLength -= 2; }
        if (!ValidCallChars(call)) return -1;
        var n28 = PackBaseCall(call, baseLength);
        if (n28 >= 0) { HashCall(call, table); return Ntokens + Max22 + (uint)n28; }
        if (call.Length >= 3 && call.Length <= 11) { ip = 0; return Ntokens + HashCall(call, table); }
        return -1;
    }

    private static readonly Regex GridRegex = new("^[A-R]{2}[0-9]{2}$", RegexOptions.CultureInvariant);
    private static readonly Regex ReportRegex = new("^R?[+-][0-9]{1,2}$", RegexOptions.CultureInvariant);

    /// <summary>Locator, Rapport oder RRR/RR73/73 → 16 Bit (Bit 15 = "R"). -1 bei ungültigem Feld.</summary>
    private static int PackGrid(string extra)
    {
        if (extra.Length == 0) return MaxGrid4 + 1;
        if (extra == "RRR") return MaxGrid4 + 2;
        if (extra == "RR73") return MaxGrid4 + 3;
        if (extra == "73") return MaxGrid4 + 4;
        if (GridRegex.IsMatch(extra))
            return (((extra[0] - 'A') * 18 + (extra[1] - 'A')) * 10 + (extra[2] - '0')) * 10 + (extra[3] - '0');
        if (!ReportRegex.IsMatch(extra)) return -1;
        var r = extra[0] == 'R';
        var dd = int.Parse(r ? extra[1..] : extra, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (dd < -30 || dd > 49) return -1;
        return (MaxGrid4 + 35 + dd) | (r ? 0x8000 : 0);
    }

    /// <summary>
    /// Text → 77 Bit (10 Byte). Standardmeldung (Typ 1/2), Rufzeichen mit Zusatz (Typ 4) oder freier Text (bis 13 Zeichen).
    /// null, wenn der Text sich nicht kodieren lässt.
    /// </summary>
    internal static byte[]? Pack(string text, FtxCallHash? table = null)
    {
        var tokens = Regex.Split(text.Trim().ToUpperInvariant(), @"\s+").Where(t => t.Length > 0).ToArray();
        if (tokens.Length >= 2)
        {
            int i;
            string to;
            if (tokens[0] == "CQ" && tokens.Length >= 3 && CqModifier(tokens[1]) >= 0) { to = "CQ " + tokens[1]; i = 2; }
            else { to = tokens[0]; i = 1; }
            if (tokens.Length - i is 1 or 2)
            {
                var de = tokens[i];
                var extra = tokens.Length - i == 2 ? tokens[i + 1] : "";
                if (to.Length <= 11 && de.Length <= 13)
                    if (PackStandard(to, de, extra, table) is { } std) return std;
                    else if (PackNonStandard(to, de, extra, table) is { } nonstd) return nonstd;
            }
        }
        return PackFree(string.Join(' ', tokens));
    }

    private static byte[]? PackStandard(string to, string de, string extra, FtxCallHash? table)
    {
        var n28a = Pack28(to, table, out var ipa);
        var n28b = Pack28(de, table, out var ipb);
        if (n28a < 0 || n28b < 0) return null;
        // Rufzeichen über Hash erscheinen beim Empfänger als <…>: dafür lieber Typ 4 verwenden
        if (n28a >= Ntokens && n28a < Ntokens + Max22 || n28b >= Ntokens && n28b < Ntokens + Max22) return null;
        var i3 = 1;
        if (to.EndsWith("/P", StringComparison.Ordinal) || de.EndsWith("/P", StringComparison.Ordinal))
        {
            i3 = 2;
            if (to.EndsWith("/R", StringComparison.Ordinal) || de.EndsWith("/R", StringComparison.Ordinal)) return null;
        }
        var grid = PackGrid(extra);
        if (grid < 0) return null;
        uint n29a = ((uint)n28a << 1) | (uint)ipa, n29b = ((uint)n28b << 1) | (uint)ipb;
        var p = new byte[10];
        p[0] = (byte)(n29a >> 21);
        p[1] = (byte)(n29a >> 13);
        p[2] = (byte)(n29a >> 5);
        p[3] = (byte)((n29a << 3) | (n29b >> 26));
        p[4] = (byte)(n29b >> 18);
        p[5] = (byte)(n29b >> 10);
        p[6] = (byte)(n29b >> 2);
        p[7] = (byte)((n29b << 6) | ((uint)grid >> 10));
        p[8] = (byte)(grid >> 2);
        p[9] = (byte)((grid << 6) | (i3 << 3));
        return p;
    }

    private static byte[]? PackNonStandard(string to, string de, string extra, FtxCallHash? table)
    {
        var cq = to == "CQ";
        if (to.StartsWith("CQ ", StringComparison.Ordinal)) return null;
        to = to.Trim('<', '>');
        var deBracket = de.StartsWith('<') && de.EndsWith('>');
        de = de.Trim('<', '>');
        if (!cq && (to.Length < 3 || !ValidCallChars(to))) return null;
        if (de.Length < 3 || de.Length > 11 || !ValidCallChars(de)) return null;
        int nrpt;
        if (cq) { if (extra.Length > 0) return null; nrpt = 0; }
        else nrpt = extra switch { "" => 0, "RRR" => 1, "RR73" => 2, "73" => 3, _ => -1 };
        if (nrpt < 0) return null;
        // iflip = 1: das erste Rufzeichen wird ausgeschrieben, das zweite als Hash
        var flip = !cq && deBracket ? 1 : 0;
        var call12 = cq ? "" : flip == 0 ? to : de;
        var call58 = cq ? de : flip == 0 ? de : to;
        uint n12 = cq ? 0 : HashCall(call12, table) >> 10;
        ulong n58 = 0;
        foreach (var c in call58) n58 = n58 * 38 + (ulong)Index(AlnumSpaceSlash, c);
        HashCall(call58, table);
        var icq = cq ? 1 : 0;
        var p = new byte[10];
        p[0] = (byte)(n12 >> 4);
        p[1] = (byte)((n12 << 4) | (uint)(n58 >> 54));
        p[2] = (byte)(n58 >> 46);
        p[3] = (byte)(n58 >> 38);
        p[4] = (byte)(n58 >> 30);
        p[5] = (byte)(n58 >> 22);
        p[6] = (byte)(n58 >> 14);
        p[7] = (byte)(n58 >> 6);
        p[8] = (byte)((n58 << 2) | (uint)(flip << 1) | (uint)(nrpt >> 1));
        p[9] = (byte)((nrpt << 7) | (icq << 6) | (4 << 3));
        return p;
    }

    private static byte[]? PackFree(string text)
    {
        if (text.Length > 13 || text.Any(c => Full.IndexOf(c) < 0)) return null;
        var b71 = new byte[9];
        for (var idx = 0; idx < 13; idx++)
        {
            var rem = Full.IndexOf(idx < text.Length ? text[idx] : ' ');
            for (var i = 8; i >= 0; i--)
            {
                rem += b71[i] * 42;
                b71[i] = (byte)rem;
                rem >>= 8;
            }
        }
        var p = new byte[10];
        var carry = 0;
        for (var i = 8; i >= 0; i--)
        {
            p[i] = (byte)((b71[i] << 1) | (carry >> 7));
            carry = b71[i] & 0x80;
        }
        return p;
    }

    // ------------------------------------------------------------------ Nachricht entpacken

    /// <summary>77 Bit → Text; null bei Nachrichtentypen, die (noch) nicht unterstützt werden.</summary>
    internal static string? Unpack(byte[] p, FtxCallHash? table = null)
    {
        var i3 = (p[9] >> 3) & 7;
        switch (i3)
        {
            case 0:
                var n3 = ((p[8] << 2) & 4) | ((p[9] >> 6) & 3);
                return n3 switch { 0 => UnpackFree(p), 5 => UnpackTelemetry(p), _ => null };
            case 1:
            case 2:
                return UnpackStandard(p, table);
            case 4:
                return UnpackNonStandard(p, table);
            default:
                return null;
        }
    }

    private static byte[] Telemetry(byte[] p)
    {
        var b71 = new byte[9];
        var carry = 0;
        for (var i = 0; i < 9; i++)
        {
            b71[i] = (byte)((carry << 7) | (p[i] >> 1));
            carry = p[i] & 1;
        }
        return b71;
    }

    private static string UnpackFree(byte[] p)
    {
        var b71 = Telemetry(p);
        var c = new char[13];
        for (var idx = 12; idx >= 0; idx--)
        {
            var rem = 0;
            for (var i = 0; i < 9; i++)
            {
                rem = (rem << 8) | b71[i];
                b71[i] = (byte)(rem / 42);
                rem %= 42;
            }
            c[idx] = Full[rem];
        }
        return new string(c).Trim();
    }

    private static string UnpackTelemetry(byte[] p) => Convert.ToHexString(Telemetry(p));

    private static string? Unpack28(uint n28, int ip, int i3, FtxCallHash? table)
    {
        if (n28 < Ntokens)
        {
            if (n28 == 0) return "DE";
            if (n28 == 1) return "QRZ";
            if (n28 == 2) return "CQ";
            if (n28 <= 1002) return "CQ " + (n28 - 3).ToString("000", CultureInfo.InvariantCulture);
            if (n28 <= 532443)
            {
                var n = n28 - 1003;
                var a = new char[4];
                for (var i = 3; i >= 0; i--) { a[i] = LettersSpace[(int)(n % 27)]; n /= 27; }
                return "CQ " + new string(a).TrimStart();
            }
            return null;
        }
        n28 -= Ntokens;
        if (n28 < Max22) return table?.Lookup(22, n28) is { } known ? "<" + known + ">" : "<...>";
        var v = n28 - Max22;
        var c = new char[6];
        c[5] = LettersSpace[(int)(v % 27)]; v /= 27;
        c[4] = LettersSpace[(int)(v % 27)]; v /= 27;
        c[3] = LettersSpace[(int)(v % 27)]; v /= 27;
        c[2] = Numeric[(int)(v % 10)]; v /= 10;
        c[1] = Alnum[(int)(v % 36)]; v /= 36;
        if (v >= 37) return null;
        c[0] = AlnumSpace[(int)v];
        var raw = new string(c);
        string call;
        if (raw.StartsWith("3D0", StringComparison.Ordinal) && raw[3] != ' ') call = "3DA0" + raw[3..].Trim();
        else if (raw[0] == 'Q' && char.IsAsciiLetter(raw[1])) call = "3X" + raw[1..].Trim();
        else call = raw.Trim();
        if (call.Length < 3) return null;
        if (ip != 0)
        {
            if (i3 == 1) call += "/R";
            else if (i3 == 2) call += "/P";
            else return null;
        }
        HashCall(call, table);
        return call;
    }

    private static string? UnpackGrid(int igrid4, int ir)
    {
        if (igrid4 <= MaxGrid4)
        {
            var n = igrid4;
            var d3 = (char)('0' + n % 10); n /= 10;
            var d2 = (char)('0' + n % 10); n /= 10;
            var d1 = (char)('A' + n % 18); n /= 18;
            var d0 = (char)('A' + n % 18);
            return (ir > 0 ? "R " : "") + new string([d0, d1, d2, d3]);
        }
        var irpt = igrid4 - MaxGrid4;
        return irpt switch
        {
            1 => "",
            2 => "RRR",
            3 => "RR73",
            4 => "73",
            _ => (ir > 0 ? "R" : "") + (irpt - 35).ToString("+00;-00;+00", CultureInfo.InvariantCulture)
        };
    }

    private static string? UnpackStandard(byte[] p, FtxCallHash? table)
    {
        uint n29a = ((uint)p[0] << 21) | ((uint)p[1] << 13) | ((uint)p[2] << 5) | ((uint)p[3] >> 3);
        uint n29b = (((uint)p[3] & 7) << 26) | ((uint)p[4] << 18) | ((uint)p[5] << 10) | ((uint)p[6] << 2) | ((uint)p[7] >> 6);
        var ir = (p[7] & 0x20) >> 5;
        var igrid4 = ((p[7] & 0x1F) << 10) | (p[8] << 2) | (p[9] >> 6);
        var i3 = (p[9] >> 3) & 7;
        var to = Unpack28(n29a >> 1, (int)(n29a & 1), i3, table);
        var de = Unpack28(n29b >> 1, (int)(n29b & 1), i3, table);
        var extra = UnpackGrid(igrid4, ir);
        if (to is null || de is null || extra is null) return null;
        return extra.Length > 0 ? $"{to} {de} {extra}" : $"{to} {de}";
    }

    private static string? UnpackNonStandard(byte[] p, FtxCallHash? table)
    {
        var n12 = (uint)((p[0] << 4) | (p[1] >> 4));
        ulong n58 = ((ulong)(p[1] & 0x0F) << 54) | ((ulong)p[2] << 46) | ((ulong)p[3] << 38) | ((ulong)p[4] << 30)
                    | ((ulong)p[5] << 22) | ((ulong)p[6] << 14) | ((ulong)p[7] << 6) | ((ulong)p[8] >> 2);
        var flip = (p[8] >> 1) & 1;
        var nrpt = ((p[8] & 1) << 1) | (p[9] >> 7);
        var icq = (p[9] >> 6) & 1;
        var c = new char[11];
        for (var i = 10; i >= 0; i--) { c[i] = AlnumSpaceSlash[(int)(n58 % 38)]; n58 /= 38; }
        var decoded = new string(c).Trim();
        if (decoded.Length < 3) return null;
        HashCall(decoded, table);
        var hashed = table?.Lookup(12, n12) is { } known ? "<" + known + ">" : "<...>";
        var call1 = flip != 0 ? decoded : hashed;
        var call2 = flip != 0 ? hashed : decoded;
        if (icq != 0) return "CQ " + call2;
        var extra = nrpt switch { 1 => " RRR", 2 => " RR73", 3 => " 73", _ => "" };
        return $"{call1} {call2}{extra}";
    }
}
