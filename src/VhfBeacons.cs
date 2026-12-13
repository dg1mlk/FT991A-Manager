namespace Ft991aBackup
{
    /// <summary>
    /// Dauerbaken auf 2 m (Bakenbereich 144,400–144,491 MHz) und 70 cm (432,400–432,490 MHz) für Süddeutschland
    /// und die Nachbarländer, dazu einige starke Baken für Überreichweiten.
    /// Quellen: DL8WX VHF/UHF-Bakenliste (Stand 08.12.2026), DL0TUD-Empfangsberichte, ÖVSV-Datenbank, IARU-R1-C5.
    /// Nur Baken, die nicht als außer Betrieb geführt sind; Leistung in Watt laut Liste (ERP oder Senderleistung nicht angegeben).
    /// </summary>
    public static class VhfBeacons
    {
        public static readonly string Source = L.T("Daten: DL8WX-Bakenliste (Stand 08.12.2026), DL0TUD, ÖVSV");

        public static readonly TenMeterBeacon[] TwoMeter =
        {
            new TenMeterBeacon(144404.0, "DB0THE", "JO51EL", "Ohmgebirge", "Deutschland", "CW (FSK)", "8"),
            new TenMeterBeacon(144415.0, "IQ2MI", "JN35WW", "Monte Rosa", "Italien", "CW", "0,1"),
            new TenMeterBeacon(144419.0, "IQ2CY", "JN55AD", "Cremona", "Italien", "CW", "10"),
            new TenMeterBeacon(144422.0, "OM0MVB", "JN99EH", "Veľký Javorník", "Slowakei", "PI4 + CW", "5"),
            new TenMeterBeacon(144423.0, "PI7HVN", "JO22WW", "Heerenveen", "Niederlande", "PI4 + CW", "0,5"),
            new TenMeterBeacon(144426.0, "HB9F", "JN36RX", "Bern", "Schweiz", "CW", "6"),
            new TenMeterBeacon(144426.0, "IZ3LCJ", "JN65DU", "Treviso", "Italien", "CW", ""),
            new TenMeterBeacon(144428.0, "DO0JT", "JN67JT", "Wildberg bei Teisendorf", "Deutschland", "CW", "2"),
            new TenMeterBeacon(144429.0, "IQ3MF", "JN65RW", "Cormons", "Italien", "CW", "3"),
            new TenMeterBeacon(144430.0, "IW3RMR", "JN66OF", "Monte Bernadia", "Italien", "CW", ""),
            new TenMeterBeacon(144430.0, "GB3VHF", "JO01EH", "Fairseat, Kent", "England", "CW (FSK)", "30"),
            new TenMeterBeacon(144433.0, "IZ3DVW", "JN55VF", "Monselice", "Italien", "CW", "10"),
            new TenMeterBeacon(144435.0, "DB0LBV", "JO61EH", "Leipzig", "Deutschland", "CW", "0,4"),
            new TenMeterBeacon(144435.0, "IQ3VV", "JN65EA", "Vittorio Veneto", "Italien", "PI4 + CW", "4"),
            new TenMeterBeacon(144437.0, "IW3HVB", "JN65AW", "Monte Cesen", "Italien", "CW", "5"),
            new TenMeterBeacon(144440.0, "IQ3UD", "JN66OF", "Monte Bernadia", "Italien", "CW", "0,005"),
            new TenMeterBeacon(144444.0, "DB0FGB", "JO50WB", "Schneeberg, Fichtelgebirge", "Deutschland", "CW", "4"),
            new TenMeterBeacon(144446.0, "OK0EB", "JN78DU", "Budweis", "Tschechien", "CW", "0,06"),
            new TenMeterBeacon(144449.0, "HB9HB", "JN37QF", "Oberer Grenchenberg", "Schweiz", "CW (FSK)", "10"),
            new TenMeterBeacon(144450.0, "DM0HVL", "JO62KI", "Bliesendorf", "Deutschland", "CW", "5"),
            new TenMeterBeacon(144454.0, "OK0EWW", "JO80FF", "Zakletý", "Tschechien", "CW", "0,3"),
            new TenMeterBeacon(144454.0, "F5ZXV", "JN38CO", "Nancy", "Frankreich", "CW", "2,5"),
            new TenMeterBeacon(144455.0, "DB0MMO", "JN49RV", "Geiersberg, Spessart", "Deutschland", "PI4 + CW", "1,5"),
            new TenMeterBeacon(144460.0, "HG1BVA", "JN86CW", "Kővágóörs", "Ungarn", "PI4 + CW", "5"),
            new TenMeterBeacon(144467.0, "HB9AW", "JN47AB", "Willisau", "Schweiz", "CW", "0,023"),
            new TenMeterBeacon(144468.0, "F1ZAW", "JN37EE", "Beaune", "Frankreich", "CW", "10"),
            new TenMeterBeacon(144471.0, "OZ7IGY", "JO55WM", "Slettebjerg", "Dänemark", "PI4 + CW", "25"),
            new TenMeterBeacon(144475.0, "DB0HRF", "JO40FF", "Großer Feldberg, Taunus", "Deutschland", "PI4 + CW", "8"),
            new TenMeterBeacon(144479.0, "OE3XTR", "JN87AT", "Hohe Wand", "Österreich", "CW", "5"),
            new TenMeterBeacon(144480.0, "F6ZAQ", "JN09CM", "Le Havre", "Frankreich", "CW", "25"),
            new TenMeterBeacon(144482.0, "OK0EY", "JN89HC", "Rajhrad", "Tschechien", "CW", "10"),
            new TenMeterBeacon(144482.0, "OK0EL", "JO70SQ", "Benecko", "Tschechien", "CW", ""),
            new TenMeterBeacon(144492.0, "S55ZRS", "JN76MC", "Kum bei Trbovlje", "Slowenien", "CW", "1"),
        };

        public static readonly TenMeterBeacon[] SeventyCm =
        {
            new TenMeterBeacon(432400.0, "OE3XAC", "JN78SB", "Kaiserkogel", "Österreich", "CW", "2"),
            new TenMeterBeacon(432404.0, "DB0THE", "JO51EL", "Ohmgebirge", "Deutschland", "CW (FSK)", "0,015"),
            new TenMeterBeacon(432405.0, "SK1BL", "JO97CJ", "Gotland", "Schweden", "CW", "20"),
            new TenMeterBeacon(432410.0, "IW1AU", "JN35PA", "Giaveno, Turin", "Italien", "CW", "5"),
            new TenMeterBeacon(432412.0, "SK6UHF", "JO67EH", "Veddige", "Schweden", "CW", "20"),
            new TenMeterBeacon(432416.0, "PI7CIS", "JO22DC", "Delft", "Niederlande", "CW (FSK)", "75"),
            new TenMeterBeacon(432422.0, "OM0MUB", "JN99EH", "Veľký Javorník", "Slowakei", "PI4 + CW", "5"),
            new TenMeterBeacon(432425.0, "DB0MMO", "JN49RV", "Geiersberg, Spessart", "Deutschland", "PI4 + CW", "5"),
            new TenMeterBeacon(432428.0, "IZ2FLY", "JN55DO", "Gavardo", "Italien", "CW", "0,06"),
            new TenMeterBeacon(432430.0, "IZ3LCJ", "JN65DU", "Treviso", "Italien", "CW", ""),
            new TenMeterBeacon(432432.0, "HB9F", "JN36XN", "Jungfraujoch", "Schweiz", "CW", "15"),
            new TenMeterBeacon(432438.0, "IK3HHG", "JN65AW", "Monte Cesen", "Italien", "CW", "2"),
            new TenMeterBeacon(432444.0, "DB0FGB", "JO50WB", "Schneeberg, Fichtelgebirge", "Deutschland", "CW", "4"),
            new TenMeterBeacon(432445.0, "IW2HUZ", "JN45MU", "Como", "Italien", "CW", "3"),
            new TenMeterBeacon(432447.0, "DB0IH", "JN39HJ", "Rehlingen-Siersburg", "Deutschland", "PI4 + CW", "5"),
            new TenMeterBeacon(432447.0, "S55ZRS", "JN76MC", "Kum bei Trbovlje", "Slowenien", "CW", "1"),
            new TenMeterBeacon(432450.0, "DM0HVL", "JO62KI", "Bliesendorf", "Deutschland", "CW", "5"),
            new TenMeterBeacon(432454.0, "F6ZZY", "JN38BP", "Nancy", "Frankreich", "CW", "4"),
            new TenMeterBeacon(432455.0, "IZ3KLB", "JN55TT", "Bassano del Grappa", "Italien", "CW", ""),
            new TenMeterBeacon(432460.0, "DB0LB", "JN48OV", "Ludwigsburg", "Deutschland", "CW", "0,2"),
            new TenMeterBeacon(432460.0, "HG1BUA", "JN87FI", "Hormann", "Ungarn", "CW", "3"),
            new TenMeterBeacon(432467.0, "IZ3DVW", "JN55VF", "Monselice", "Italien", "CW", "3,5"),
            new TenMeterBeacon(432468.0, "OK0EA", "JO70UP", "Trutnov", "Tschechien", "CW (FSK)", "0,15"),
            new TenMeterBeacon(432471.0, "OZ7IGY", "JO55WM", "Slettebjerg", "Dänemark", "PI4 + CW", "40"),
            new TenMeterBeacon(432474.0, "DB0XY", "JO51EU", "Bocksberg, Harz", "Deutschland", "CW", ""),
            new TenMeterBeacon(432478.0, "OM0MUA", "JN88NE", "Bratislava", "Slowakei", "CW", "0,08"),
            new TenMeterBeacon(432480.0, "HB9G", "JN36BK", "La Dôle, Jura", "Schweiz", "CW", "1"),
            new TenMeterBeacon(432482.0, "OK0EY", "JN89HC", "Rajhrad", "Tschechien", "CW", "10"),
            new TenMeterBeacon(432483.0, "DB0INN", "JN67JT", "Wildberg bei Teisendorf", "Deutschland", "CW", "2"),
            new TenMeterBeacon(432488.0, "DB0AD", "JO40AQ", "Salzburger Kopf, Westerwald", "Deutschland", "CW", "15"),
            new TenMeterBeacon(432490.0, "GB3LEU", "IO92EQ", "Leicester", "England", "CW (FSK)", "20"),
        };
    }
}
