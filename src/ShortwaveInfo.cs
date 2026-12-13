using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>Sendestandort aus der EiBi-Liste (README.TXT, Abschnitt IV).</summary>
    public sealed class TxSite
    {
        public string Country = "", Code = "", Name = "";
        public double Lat, Lon;
        public bool HasPosition;
        /// <summary>Sendeleistung, falls EiBi sie beim Standort nennt (z. B. „500 kW“), sonst "".</summary>
        public string Power = "";
    }

    /// <summary>
    /// Klartexte zum KW-Hörplan aus der EiBi-Beschreibung (README.TXT): Sendestandorte mit Koordinaten,
    /// Ländernamen, Sprachen, Zielgebiete. Dazu Locator → Koordinaten, Entfernung und Richtung.
    /// </summary>
    public static class ShortwaveInfo
    {
        private static readonly Dictionary<string, string> Countries = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> Languages = new Dictionary<string, string>();
        private static readonly Dictionary<string, List<TxSite>> Sites = new Dictionary<string, List<TxSite>>();
        private static bool loaded;

        public const string ReadmeUrl = "http://www.eibispace.de/dx/README.TXT";
        public static string CacheFile { get { return Path.Combine(Path.GetDirectoryName(ShortwaveSchedule.CacheFile), "kw-eibi-info.txt"); } }

        // ------------------------------------------------------------ Laden

        public static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            string text = null;
            try { if (File.Exists(CacheFile)) text = File.ReadAllText(CacheFile, Encoding.UTF8); } catch { }
            if (text == null || !text.Contains("Transmitter site codes")) text = BuiltIn();
            Parse(text);
        }

        /// <summary>Nach dem Herunterladen neu einlesen.</summary>
        public static void Reload() { loaded = false; nameCache.Clear(); Countries.Clear(); Languages.Clear(); Sites.Clear(); EnsureLoaded(); }

        private static string BuiltIn()
        {
            using (var s = typeof(ShortwaveInfo).Assembly.GetManifestResourceStream("Ft991aBackup.kw-eibi-info.txt"))
            {
                if (s == null) return "";
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        /// <summary>README.TXT auswerten (Abschnitte I Sprachen, II Länder, IV Standorte).</summary>
        public static void Parse(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            int section = 0;
            string siteCountry = null;
            foreach (var raw in lines)
            {
                string line = raw.TrimEnd();
                var head = Regex.Match(line, @"^\s{3}(I|II|III|IV)\) ");
                if (head.Success && !line.Contains("Try to") && !line.Contains("Find a"))
                {
                    section = head.Groups[1].Value == "I" ? 1 : head.Groups[1].Value == "II" ? 2 : head.Groups[1].Value == "III" ? 3 : 4;
                    continue;
                }
                if (section == 1)
                {
                    var m = Regex.Match(line, @"^\s{3}(-?[A-Z][A-Za-z0-9-]*)\s{2,}([^:\[]+?)(?::|\s{2,}|\[|$)");
                    if (m.Success && !Languages.ContainsKey(m.Groups[1].Value)) Languages[m.Groups[1].Value] = m.Groups[2].Value.Trim();
                }
                else if (section == 2)
                {
                    var m = Regex.Match(line, @"^\s{3}([A-Z]{1,3})\s{2,}(\S.*)$");
                    if (m.Success) Countries[m.Groups[1].Value] = m.Groups[2].Value.Trim();
                }
                else if (section == 4)
                {
                    var c = Regex.Match(line, @"^\s{3}([A-Z]{1,3}):\s+(.*)$");
                    string entry;
                    if (c.Success) { siteCountry = c.Groups[1].Value; entry = c.Groups[2].Value; }
                    else if (siteCountry != null && Regex.IsMatch(line, @"^\s{8}\S")) entry = line.Trim();
                    else { if (line.Length > 0 && !char.IsWhiteSpace(line[0])) siteCountry = null; continue; }
                    AddSite(siteCountry, entry);
                }
            }
        }

        private static void AddSite(string country, string entry)
        {
            var site = new TxSite { Country = country };
            var code = Regex.Match(entry, @"^([A-Za-z0-9]{1,3})-(\S.*)$");
            if (code.Success) { site.Code = code.Groups[1].Value; entry = code.Groups[2].Value; }
            entry = Regex.Replace(entry, @"\s*except:?\s*$", "");
            var pos = Regex.Match(entry, @"(\d{1,2})([NS])(\d{2})(?:'(\d{2})"")?-(\d{1,3})([EW])(\d{2})(?:'(\d{2})"")?");
            if (pos.Success)
            {
                site.Lat = Deg(pos.Groups[1].Value, pos.Groups[3].Value, pos.Groups[4].Value) * (pos.Groups[2].Value == "S" ? -1 : 1);
                site.Lon = Deg(pos.Groups[5].Value, pos.Groups[7].Value, pos.Groups[8].Value) * (pos.Groups[6].Value == "W" ? -1 : 1);
                site.HasPosition = true;
                entry = entry.Substring(0, pos.Index) + entry.Substring(pos.Index + pos.Length);
            }
            var kw = Regex.Match(entry, @"(\d+(?:[.,]\d+)?)\s*kW", RegexOptions.IgnoreCase);
            if (kw.Success) site.Power = kw.Groups[1].Value.Replace('.', ',') + " kW";
            site.Name = Regex.Replace(entry, @"\s+", " ").Trim(' ', ',', ';');
            if (site.Name.Length == 0) return;
            List<TxSite> list;
            if (!Sites.TryGetValue(country, out list)) Sites[country] = list = new List<TxSite>();
            list.Add(site);
        }

        private static double Deg(string d, string m, string s)
        {
            return int.Parse(d) + int.Parse(m) / 60.0 + (s.Length > 0 ? int.Parse(s) / 3600.0 : 0);
        }

        // ------------------------------------------------------------ Abfragen

        /// <summary>
        /// Standort einer Sendung. Bemerkungsfeld: „k“ = Standort k im Land der Station, „/LTU-v“ = Standort v in Litauen,
        /// „/CYP“ = (Haupt-)Standort in Zypern, leer = Hauptstandort im Land der Station. null = unbekannt.
        /// </summary>
        public static TxSite SiteOf(Broadcast b)
        {
            EnsureLoaded();
            string country = b.Itu, code = (b.Site ?? "").Trim();
            var host = Regex.Match(code, @"^/([A-Z]{1,3})(?:-([A-Za-z0-9]{1,3}))?");
            if (host.Success) { country = host.Groups[1].Value; code = host.Groups[2].Value; }
            else if (!Regex.IsMatch(code, @"^[A-Za-z0-9]{1,3}$")) code = "";
            List<TxSite> list;
            if (string.IsNullOrEmpty(country) || !Sites.TryGetValue(country, out list)) return null;
            if (code.Length > 0) return list.FirstOrDefault(s => s.Code == code) ?? list.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase));
            var main = list.Where(s => s.Code.Length == 0).ToList();
            return main.Count >= 1 ? main[0] : list.Count == 1 ? list[0] : null;
        }

        /// <summary>Landesname zum ITU-Kürzel – in der Sprache der Oberfläche, wenn Windows ihn kennt, sonst englisch (EiBi).</summary>
        public static string CountryName(string itu)
        {
            if (string.IsNullOrEmpty(itu)) return "";
            string cached;
            if (nameCache.TryGetValue(itu, out cached)) return cached;
            EnsureLoaded();
            string name = LocalCountryName(itu);
            if (name == null && !Countries.TryGetValue(itu, out name)) name = itu;
            name = Regex.Replace(name, @"\s*\(.*?\)", "").Trim(); // Zusätze wie „(capital Brazzaville)“ weglassen
            nameCache[itu] = name;
            return name;
        }

        /// <summary>Sprachen in Klartext („D,E“ → „Deutsch, Englisch“).</summary>
        public static string LanguageNames(string codes)
        {
            EnsureLoaded();
            return string.Join(", ", (codes ?? "").Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).Select(c =>
            {
                var known = ShortwaveSchedule.LanguageChoices.FirstOrDefault(l => l[0] == c);
                if (known != null) return L.T(known[1]);
                string n; return Languages.TryGetValue(c, out n) ? n : c;
            }));
        }

        private static readonly Dictionary<string, string> TargetNames = new Dictionary<string, string>
        {
            { "Af", "Afrika" }, { "Am", "Amerika" }, { "As", "Asien" }, { "Car", "Karibik" }, { "Cau", "Kaukasus" }, { "CIS", "GUS-Staaten" },
            { "Eu", "Europa" }, { "FE", "Ferner Osten" }, { "Glo", "weltweit" }, { "In", "Indischer Subkontinent" }, { "LAm", "Lateinamerika" },
            { "ME", "Naher Osten" }, { "NAO", "Nordatlantik" }, { "Oc", "Ozeanien" }, { "SAO", "Südatlantik" }, { "SEA", "Südostasien" },
            { "SEE", "Südosteuropa" }, { "Sib", "Sibirien" }, { "Tib", "Tibet" }, { "WIO", "Westlicher Indischer Ozean" },
            { "NAm", "Nordamerika" }, { "SAm", "Südamerika" }, { "CAm", "Mittelamerika" }, { "ENA", "Östliches Nordamerika" },
            { "WNA", "Westliches Nordamerika" }, { "CNA", "Mittleres Nordamerika" },
            { "WEu", "Westeuropa" }, { "EEu", "Osteuropa" }, { "NEu", "Nordeuropa" }, { "SEu", "Südeuropa" }, { "CEu", "Mitteleuropa" },
            { "EAf", "Ostafrika" }, { "WAf", "Westafrika" }, { "NAf", "Nordafrika" }, { "SAf", "Südliches Afrika" }, { "CAf", "Zentralafrika" },
            { "CAs", "Zentralasien" }, { "SAs", "Südasien" }, { "NAs", "Nordasien" }, { "EAs", "Ostasien" }, { "WAs", "Westasien" },
            { "NIn", "Nordindien" }, { "SIn", "Südindien" }, { "WOc", "Westlicher Pazifik" }, { "EOc", "Östlicher Pazifik" }, { "NOc", "Nördlicher Pazifik" },
            { "NE", "Richtung Nordost" }, { "NW", "Richtung Nordwest" }, { "SE", "Richtung Südost" }, { "SW", "Richtung Südwest" }
        };

        /// <summary>Zielgebiet in Klartext („EEu“ → „Osteuropa“); Ländercodes werden zum Landesnamen.</summary>
        public static string TargetName(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            string n;
            if (TargetNames.TryGetValue(code, out n)) return L.T(n);
            EnsureLoaded();
            if (Countries.ContainsKey(code)) return CountryName(code);
            return code;
        }

        // ------------------------------------------------------------ Landesnamen über Windows (ISO), ITU-Kürzel abbilden

        private static readonly Dictionary<string, string> ItuToIso3 = new Dictionary<string, string>
        {
            { "D", "DEU" }, { "F", "FRA" }, { "G", "GBR" }, { "I", "ITA" }, { "J", "JPN" }, { "E", "ESP" }, { "B", "BRA" }, { "S", "SWE" },
            { "KRE", "PRK" }, { "HOL", "NLD" }, { "SUI", "CHE" }, { "INS", "IDN" }, { "MLA", "MYS" }, { "UAE", "ARE" }, { "OMA", "OMN" },
            { "BUL", "BGR" }, { "HNG", "HUN" }, { "POR", "PRT" }, { "CTR", "CRI" }, { "NIG", "NGA" }, { "NGR", "NER" }, { "AFS", "ZAF" },
            { "AGL", "AGO" }, { "MYA", "MMR" }, { "VTN", "VNM" }, { "PRU", "PER" }, { "MRC", "MAR" }, { "ALG", "DZA" }, { "ARS", "SAU" },
            { "CLN", "LKA" }, { "BOT", "BWA" }, { "RRW", "RWA" }, { "CME", "CMR" }, { "CTI", "CIV" }, { "SLM", "SLB" }, { "EQA", "ECU" },
            { "CLM", "COL" }, { "NCG", "NIC" }, { "PNR", "PAN" }, { "PTR", "PRI" }, { "CVA", "VAT" }, { "GRC", "GRC" }, { "BIH", "BIH" },
            { "MDA", "MDA" }, { "ROU", "ROU" }, { "TCH", "TCD" }, { "GNE", "GNQ" }, { "MAU", "MUS" }, { "SEY", "SYC" }, { "MDG", "MDG" },
            { "KOR", "KOR" }, { "LAO", "LAO" }, { "CBG", "KHM" }, { "BTN", "BTN" }, { "MLD", "MDV" }, { "KAZ", "KAZ" }, { "KGZ", "KGZ" }
        };
        private static Dictionary<string, string> iso3; // ISO-3 → Kulturname mit dieser Region (z. B. "zh-CN")

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetLocaleInfoEx(string localeName, uint lcType, StringBuilder data, int size);
        private const uint LOCALE_SLOCALIZEDCOUNTRYNAME = 0x00000006;
        private static readonly Dictionary<string, string> nameCache = new Dictionary<string, string>();

        private static string LocalCountryName(string itu)
        {
            try
            {
                if (iso3 == null)
                {
                    iso3 = new Dictionary<string, string>();
                    foreach (var c in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
                    {
                        try { var r = new RegionInfo(c.Name); if (!iso3.ContainsKey(r.ThreeLetterISORegionName)) iso3[r.ThreeLetterISORegionName] = c.Name; } catch { }
                    }
                }
                string key;
                if (!ItuToIso3.TryGetValue(itu, out key)) key = itu;
                string culture;
                if (!iso3.TryGetValue(key, out culture)) return null;
                // Windows liefert Ländernamen in seiner eigenen Anzeigesprache – nur nutzen, wenn sie zur Oberfläche passt
                if (CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == L.Code)
                {
                    var sb = new StringBuilder(128);
                    if (GetLocaleInfoEx(culture, LOCALE_SLOCALIZEDCOUNTRYNAME, sb, sb.Capacity) > 1) return sb.ToString();
                }
                return null; // englischer Name aus der EiBi-Liste
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ Locator, Entfernung, Richtung

        /// <summary>Maidenhead-Locator (4 oder 6 Zeichen) → Mittelpunkt des Feldes; false = ungültig.</summary>
        public static bool LocatorToLatLon(string loc, out double lat, out double lon)
        {
            lat = lon = 0;
            loc = (loc ?? "").Trim().ToUpperInvariant();
            if (!Regex.IsMatch(loc, "^[A-R]{2}[0-9]{2}([A-X]{2})?$")) return false;
            lon = (loc[0] - 'A') * 20 - 180 + (loc[2] - '0') * 2;
            lat = (loc[1] - 'A') * 10 - 90 + (loc[3] - '0');
            if (loc.Length == 6) { lon += (loc[4] - 'A') * (2.0 / 24) + 1.0 / 24; lat += (loc[5] - 'A') * (1.0 / 24) + 0.5 / 24; }
            else { lon += 1; lat += 0.5; }
            return true;
        }

        /// <summary>Großkreisentfernung (km) und Richtung (Grad, 0 = Nord) von a nach b.</summary>
        public static void DistanceBearing(double lat1, double lon1, double lat2, double lon2, out double km, out double deg)
        {
            double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
            double a = Math.Sin((p2 - p1) / 2) * Math.Sin((p2 - p1) / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
            km = 6371.0 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            deg = (Math.Atan2(Math.Sin(dl) * Math.Cos(p2), Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl)) * 180 / Math.PI + 360) % 360;
        }

        public static string LocatorFile { get { return Path.Combine(Path.GetDirectoryName(ShortwaveSchedule.CacheFile), "locator.txt"); } }

        /// <summary>Eigener Locator (nur lokal gespeichert, nichts vorbelegt).</summary>
        public static string MyLocator
        {
            get { try { return File.Exists(LocatorFile) ? File.ReadAllText(LocatorFile).Trim() : ""; } catch { return ""; } }
            set { try { Directory.CreateDirectory(Path.GetDirectoryName(LocatorFile)); File.WriteAllText(LocatorFile, (value ?? "").Trim().ToUpperInvariant()); } catch { } }
        }

        /// <summary>README.TXT von EiBi laden und speichern (Standorte, Länder). Fehler werden ignoriert – dann gilt der beiliegende Stand.</summary>
        public static async System.Threading.Tasks.Task DownloadAsync(System.Net.Http.HttpClient http)
        {
            try
            {
                var bytes = await http.GetByteArrayAsync(ReadmeUrl).ConfigureAwait(false);
                var text = Encoding.Latin1.GetString(bytes);
                if (!text.Contains("Transmitter site codes")) return;
                File.WriteAllText(CacheFile, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
                Reload();
            }
            catch { }
        }
    }
}
