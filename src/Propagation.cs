using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>
    /// Grobe Schätzung der Empfangsqualität auf Kurzwelle (0 = kaum möglich … 4 = gut).
    /// Einfaches Modell: kritische Frequenz der F2-Schicht aus Sonnenfluss (SFI) und Sonnenstand über der
    /// Streckenmitte, MUF über die Sprungdistanz, untere Grenze (LUF) durch Dämpfung am Tag, Abzug bei hohem K-Index
    /// und vielen Sprüngen. Ersetzt keine echte Ausbreitungsvorhersage, zeigt aber, ob ein Band gerade „trägt“.
    /// Sonnendaten: NOAA SWPC (öffentlich, ohne Anmeldung), stündlich, sonst Vorgabewerte.
    /// </summary>
    public static class Propagation
    {
        public static double Sfi = 120, Kp = 2;
        public static bool HasLiveData;
        public static DateTime LastFetchUtc = DateTime.MinValue;
        public static event Action Updated;

        /// <summary>Sonnenfluss und K-Index holen (höchstens einmal pro Stunde). Fehler: Vorgabewerte bleiben.</summary>
        public static async Task RefreshAsync()
        {
            if (DateTime.UtcNow - LastFetchUtc < TimeSpan.FromHours(1)) return;
            LastFetchUtc = DateTime.UtcNow;
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("FT991A-Manager/" + AppInfo.Version);
                    string flux = await http.GetStringAsync("https://services.swpc.noaa.gov/products/summary/10cm-flux.json");
                    var m = Regex.Match(flux, "\"Flux\"\\s*:\\s*\"?([0-9.]+)", RegexOptions.IgnoreCase);
                    double v;
                    if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 50 && v < 400) Sfi = v;
                    string kp = await http.GetStringAsync("https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json");
                    // letzte Zeile: ["2026-12-13 15:00:00.000", "2.33", …]
                    var rows = Regex.Matches(kp, "\\[\\s*\"[0-9-]+ [0-9:.]+\"\\s*,\\s*\"?([0-9.]+)");
                    if (rows.Count > 0 && double.TryParse(rows[rows.Count - 1].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 9) Kp = v;
                    HasLiveData = true;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException) { }
            var h = Updated; if (h != null) h();
        }

        /// <summary>Kosinus des Sonnenzenitwinkels an einem Ort (negativ = Nacht).</summary>
        public static double SunCos(double lat, double lon, DateTime utc)
        {
            double doy = utc.DayOfYear;
            double decl = -23.44 * Math.Cos(2 * Math.PI / 365 * (doy + 10)) * Math.PI / 180;
            double hourAngle = ((utc.Hour + utc.Minute / 60.0 - 12) * 15 + lon) * Math.PI / 180;
            double phi = lat * Math.PI / 180;
            return Math.Sin(phi) * Math.Sin(decl) + Math.Cos(phi) * Math.Cos(decl) * Math.Cos(hourAngle);
        }

        /// <summary>Mittelpunkt einer Großkreisstrecke.</summary>
        public static void Midpoint(double lat1, double lon1, double lat2, double lon2, out double lat, out double lon)
        {
            double r = Math.PI / 180;
            double x = Math.Cos(lat1 * r) * Math.Cos(lon1 * r) + Math.Cos(lat2 * r) * Math.Cos(lon2 * r);
            double y = Math.Cos(lat1 * r) * Math.Sin(lon1 * r) + Math.Cos(lat2 * r) * Math.Sin(lon2 * r);
            double z = Math.Sin(lat1 * r) + Math.Sin(lat2 * r);
            lat = Math.Atan2(z, Math.Sqrt(x * x + y * y)) / r;
            lon = Math.Atan2(y, x) / r;
        }

        /// <summary>Geschätzte MUF (MHz) für eine Strecke zur angegebenen Zeit.</summary>
        public static double Muf(double km, double midLat, double midLon, DateTime utc, double sfi, double kp)
        {
            double c = Math.Max(0, SunCos(midLat, midLon, utc));
            double night = 2.0 + 0.012 * sfi;
            double day = (3.0 + 0.04 * sfi) * (0.4 + 0.6 * Math.Sqrt(c));
            double fo = Math.Max(night, c > 0 ? day : night);
            fo *= 1 - 0.05 * Math.Max(0, kp - 3);
            if (km < 150) return fo * 1.05; // Steilstrahlung (NVIS)
            double hop = Math.Min(km, 3500);
            double m = Math.Min(3.8, Math.Sqrt(1 + Math.Pow(hop / 640.0, 2)));
            return fo * m;
        }

        /// <summary>Geschätzte untere Grenzfrequenz (MHz): am Tag dämpft die D-Schicht die tiefen Frequenzen.</summary>
        public static double Luf(double km, double midLat, double midLon, DateTime utc, double sfi)
        {
            double c = Math.Max(0, SunCos(midLat, midLon, utc));
            if (km < 150) return 1.0;
            double path = 0.6 + 0.4 * Math.Min(1, km / 2000);
            return 1.0 + 9 * Math.Pow(c, 0.75) * Math.Pow(sfi / 150, 0.3) * path;
        }

        /// <summary>Empfangsqualität 0–4 für die Frequenz fMHz von (txLat, txLon) nach (rxLat, rxLon); kilowatt &gt; 0 hebt die Wertung bei starken Sendern.</summary>
        public static int Score(double fMHz, double rxLat, double rxLon, double txLat, double txLon, DateTime utc, double kilowatt = 0)
        {
            double km, deg;
            ShortwaveInfo.DistanceBearing(rxLat, rxLon, txLat, txLon, out km, out deg);
            if (km < 60) return fMHz < 10 ? 4 : 3; // Bodenwelle
            double mlat, mlon;
            Midpoint(rxLat, rxLon, txLat, txLon, out mlat, out mlon);
            double muf = Muf(km, mlat, mlon, utc, Sfi, Kp), luf = Luf(km, mlat, mlon, utc, Sfi);
            int score;
            if (fMHz > muf * 1.1 || fMHz < luf * 0.7) score = 0;
            else if (fMHz > muf * 0.95 || fMHz < luf) score = 1;
            else if (fMHz > muf * 0.85 || fMHz < luf * 1.3) score = 2;
            else score = 4;
            int hops = (int)Math.Ceiling(km / 3500);
            if (score >= 2 && hops > 2) score--;
            if (score >= 2 && hops > 4) score--;
            if (Kp >= 5 && score > 1) score--;
            if (kilowatt >= 250 && score >= 1 && score < 4) score++;
            return score;
        }

        /// <summary>Leistung aus EiBi-Text wie „500 kW“ oder „0,1 kW“; 0 wenn unbekannt.</summary>
        public static double Kilowatt(string power)
        {
            var m = Regex.Match(power ?? "", @"([0-9]+(?:[.,][0-9]+)?)\s*kW", RegexOptions.IgnoreCase);
            double v;
            return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        /// <summary>Grobe Schätzung für 2 m und 70 cm bei Normalbedingungen (Troposphäre, ohne Gelände): nach Entfernung.</summary>
        public static int VhfScore(double km)
        {
            return km < 100 ? 4 : km < 200 ? 3 : km < 350 ? 2 : km < 600 ? 1 : 0;
        }

        public static string ScoreText(int score)
        {
            switch (score)
            {
                case 4: return L.T("gut");
                case 3: return L.T("ordentlich");
                case 2: return L.T("mäßig");
                case 1: return L.T("schwach");
                case 0: return L.T("kaum möglich");
                default: return L.T("unbekannt");
            }
        }

        /// <summary>Kleine Balkengrafik (4 Balken, aufsteigend); Farbe nach Wertung, -1 = grau.</summary>
        public static void Draw(System.Drawing.Graphics g, System.Drawing.Rectangle cell, int score, System.Drawing.Color off)
        {
            var color = score >= 4 ? System.Drawing.Color.FromArgb(76, 190, 90)
                : score == 3 ? System.Drawing.Color.FromArgb(150, 200, 70)
                : score == 2 ? System.Drawing.Color.FromArgb(239, 170, 40)
                : score == 1 ? System.Drawing.Color.FromArgb(226, 90, 70)
                : off;
            int bw = 5, gap = 2, maxH = Math.Min(14, cell.Height - 6);
            int x = cell.X, bottom = cell.Y + (cell.Height + maxH) / 2;
            for (int i = 0; i < 4; i++)
            {
                int h = maxH * (i + 1) / 4;
                bool lit = score > i || (score == 0 && i == 0);
                var c = lit ? (score == 0 ? System.Drawing.Color.FromArgb(160, 70, 70) : color) : System.Drawing.Color.FromArgb(70, off);
                using (var b = new System.Drawing.SolidBrush(c)) g.FillRectangle(b, x + i * (bw + gap), bottom - h, bw, h);
            }
        }
    }
}
