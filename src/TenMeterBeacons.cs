using System;

namespace Ft991aBackup
{
    /// <summary>Dauerbake auf 10 m (eigene Frequenz, sendet ohne Zeitplan).</summary>
    public sealed class TenMeterBeacon
    {
        public double Khz;
        public string Call, Locator, Place, Country, Mode, Power;
        public TenMeterBeacon(double khz, string call, string locator, string place, string country, string mode, string power)
        { Khz = khz; Call = call; Locator = locator; Place = place; Country = country; Mode = mode; Power = power; }
        public long Hz { get { return (long)Math.Round(Khz * 1000); } }
    }

    /// <summary>
    /// Auswahl aktiver 10-m-Baken (28,188–28,300 MHz) für Mitteleuropa und einige weltweit.
    /// Quelle: RSGB's Worldwide List of HF Beacons, Stand 25.10.2026 (G0KYA), nur als aktiv geführte Baken.
    /// Leistung in Watt laut Liste; Locator teils nur 4-stellig.
    /// </summary>
    public static class TenMeterBeacons
    {
        public static readonly TenMeterBeacon[] All =
        {
            new TenMeterBeacon(28188.0, "OE3XAC", "JN78SB", "Kaiserkogel", "Österreich", "CW", "20"),
            new TenMeterBeacon(28193.0, "SQ4HWI", "KO13ND", "Białystok", "Polen", "CW", "0,2"),
            new TenMeterBeacon(28193.1, "LU2DT", "GF12", "Mar del Plata", "Argentinien", "CW + PSK", "5"),
            new TenMeterBeacon(28193.9, "IW4EIR", "JN54AS", "Fidenza", "Italien", "CW", "1,5"),
            new TenMeterBeacon(28205.0, "DL0IGI", "JN57MT", "Hohenpeißenberg", "Deutschland", "CW", ""),
            new TenMeterBeacon(28207.0, "ON0RY", "JO20CK", "Binche", "Belgien", "CW", "5"),
            new TenMeterBeacon(28214.0, "LA9TEN", "JP50EV", "Snertingdal", "Norwegen", "CW", "10"),
            new TenMeterBeacon(28215.0, "SR5TDM", "KO01KX", "Warschau", "Polen", "CW", "4"),
            new TenMeterBeacon(28218.0, "IQ5MS", "JN54AB", "Marina di Massa", "Italien", "CW", "3"),
            new TenMeterBeacon(28218.6, "5B4CY", "KM64KU", "Mandria", "Zypern", "FSK", "15"),
            new TenMeterBeacon(28220.5, "YM7KK", "KN90IV", "Giresun", "Türkei", "CW", "4"),
            new TenMeterBeacon(28221.2, "YB9BWN", "OJ13FK", "Denpasar", "Indonesien", "CW", "6"),
            new TenMeterBeacon(28221.9, "W1DLO", "FN65JE", "Calais, Maine", "USA", "CW", "10"),
            new TenMeterBeacon(28222.0, "F5SN/B", "JN27RB", "Dole", "Frankreich", "CW", "3"),
            new TenMeterBeacon(28225.0, "HA5BHA", "JN97KO", "Budapest", "Ungarn", "CW", "1"),
            new TenMeterBeacon(28226.0, "ED1YCA", "IN73AL", "Asturien", "Spanien", "CW", "15"),
            new TenMeterBeacon(28227.7, "IW3FZQ", "JN55VF", "Monselice", "Italien", "CW", "5"),
            new TenMeterBeacon(28229.0, "ZL2MHF", "RE78NU", "Wellington", "Neuseeland", "FSK", "10"),
            new TenMeterBeacon(28230.0, "OH5TEN", "KP30HV", "Kouvola", "Finnland", "CW", "4"),
            new TenMeterBeacon(28231.0, "F5ZEH", "IN88VA", "Paimpont", "Frankreich", "CW", "0,5–50"),
            new TenMeterBeacon(28235.0, "OY6BEC", "IP62", "Färöer", "Färöer", "CW", "20"),
            new TenMeterBeacon(28237.6, "LA5TEN", "JO59JP", "Oslo", "Norwegen", "CW", "15"),
            new TenMeterBeacon(28240.0, "I0KNQ", "JN61FU", "Rom", "Italien", "CW", "5"),
            new TenMeterBeacon(28240.6, "YO2X", "KN05PS", "Timișoara (09–15 UTC)", "Rumänien", "CW", "2"),
            new TenMeterBeacon(28241.5, "F5ZUU", "JN24IL", "Malataverne", "Frankreich", "CW", "5"),
            new TenMeterBeacon(28242.7, "F5ZWE", "JN03SL", "Foix", "Frankreich", "CW", "10"),
            new TenMeterBeacon(28245.0, "DB0TEN", "JO42TW", "Bomlitz", "Deutschland", "CW", "2"),
            new TenMeterBeacon(28251.1, "ED4YAK", "IN80FK", "Henares", "Spanien", "CW", "5"),
            new TenMeterBeacon(28252.0, "GB3NSJ", "IO90TT", "Worthing", "England", "CW", "2,5"),
            new TenMeterBeacon(28256.0, "C30P", "JN02SM", "Andorra", "Andorra", "CW", "10"),
            new TenMeterBeacon(28257.5, "DK0TEN", "JN47NT", "Überlingen", "Deutschland", "CW", "10"),
            new TenMeterBeacon(28260.0, "GB3MAT", "IO82VP", "Walsall", "England", "CW", "5"),
            new TenMeterBeacon(28260.0, "HS0ZEA", "OK05QO", "Chaiyaphum", "Thailand", "CW", "25"),
            new TenMeterBeacon(28262.0, "VK2RSY", "QF56MH", "Sydney", "Australien", "CW", "25"),
            new TenMeterBeacon(28265.0, "DB0ANN", "JN59PL", "Moritzberg", "Deutschland", "CW", "1"),
            new TenMeterBeacon(28267.6, "OH9TEN", "KP36OI", "Pirttikoski", "Finnland", "CW", "20"),
            new TenMeterBeacon(28268.3, "VK8VF", "PH57KP", "Darwin", "Australien", "CW", "25"),
            new TenMeterBeacon(28271.0, "OZ7IGY", "JO55WM", "Jystrup", "Dänemark", "CW + PI4", "10"),
            new TenMeterBeacon(28273.0, "DB0BER", "JO62QL", "Berlin", "Deutschland", "CW", "5"),
            new TenMeterBeacon(28277.6, "DM0AAB", "JO54GH", "Kiel", "Deutschland", "FSK", "12"),
            new TenMeterBeacon(28279.0, "DB0UM", "JO73CE", "Schwedt", "Deutschland", "CW", "2"),
            new TenMeterBeacon(28280.0, "K5AB", "EM01", "Goldthwaite, Texas", "USA", "CW", "20"),
            new TenMeterBeacon(28285.0, "VP8ADE", "FC52WK", "Adelaide Island", "Antarktis", "CW", "10"),
            new TenMeterBeacon(28287.0, "GB3XMB", "IO83SV", "Waddington", "England", "FSK", "10"),
            new TenMeterBeacon(28290.0, "SK5AE", "JO89KK", "Stockholm", "Schweden", "CW", "100"),
            new TenMeterBeacon(28292.5, "SK0CT", "JO89XK", "Sollentuna", "Schweden", "CW", "10"),
            new TenMeterBeacon(28298.1, "SK7GH", "JO77BF", "Bor", "Schweden", "CW", "5"),
        };
    }
}
