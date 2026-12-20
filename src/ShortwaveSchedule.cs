using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ft991aBackup
{
    /// <summary>Eine Rundfunksendung aus dem EiBi-Sendeplan.</summary>
    public sealed class Broadcast
    {
        public double Khz;
        public int StartMin, EndMin;          // Minuten UTC, EndMin 1440 = 24:00
        public string Days = "", Itu = "", Station = "", Languages = "", Target = "", Site = "";
        /// <summary>Sendung enthält diese Sprache (EiBi-Code, z. B. „D“); null = jede.</summary>
        public bool HasLanguage(string code) { return code == null || Languages.Split(',').Any(x => x.Trim() == code); }
        public int Persistence;
        public string StartDate = "", StopDate = ""; // ddmm, nur bei befristeten Sendungen

        public long Hz { get { return (long)Math.Round(Khz * 1000); } }
        public string Key { get { return Khz.ToString(CultureInfo.InvariantCulture) + "|" + StartMin + "|" + Station; } }

        public string TimeText
        {
            get { return Hhmm(StartMin) + "–" + Hhmm(EndMin); }
        }

        public static string Hhmm(int min) { return (min / 60).ToString("00") + ":" + (min % 60).ToString("00"); }

        /// <summary>Rundfunkband (Meterband) zur Frequenz, leer außerhalb der Rundfunkbänder.</summary>
        public string Band { get { return ShortwaveSchedule.BandOf(Khz); } }

        /// <summary>Läuft die Sendung zum angegebenen Zeitpunkt (UTC)?</summary>
        public bool OnAir(DateTime utc)
        {
            int now = utc.Hour * 60 + utc.Minute;
            bool inTime;
            DateTime day = utc.Date;
            if (AroundTheClock) inTime = true;
            else if (StartMin < EndMin) inTime = now >= StartMin && now < EndMin;
            else
            {
                // über Mitternacht: nach Mitternacht zählt der Sendetag vom Vortag
                inTime = now >= StartMin || now < EndMin;
                if (now < EndMin) day = day.AddDays(-1);
            }
            return inTime && ActiveInSeason(utc) && DayMatches(day) && DateMatches(utc.Date);
        }

        /// <summary>Sendung läuft rund um die Uhr (0000–2400)?</summary>
        public bool AroundTheClock { get { return StartMin == EndMin || (StartMin == 0 && EndMin >= 1440); } }

        /// <summary>Minuten bis zum Ende der laufenden Sendung (aufgerundet); null, wenn sie nicht läuft oder rund um die Uhr sendet.</summary>
        public int? MinutesLeft(DateTime utc)
        {
            if (AroundTheClock || !OnAir(utc)) return null;
            int now = utc.Hour * 60 + utc.Minute;
            DateTime end = utc.Date.AddMinutes(EndMin);
            if (StartMin > EndMin && now >= StartMin) end = end.AddDays(1); // über Mitternacht
            return (int)Math.Ceiling((end - utc).TotalMinutes);
        }

        /// <summary>Minuten bis zum nächsten Beginn (aufgerundet, höchstens 8 Tage voraus); null, wenn keiner absehbar ist.</summary>
        public int? MinutesUntilStart(DateTime utc)
        {
            if (AroundTheClock) return null;
            for (int d = 0; d <= 8; d++)
            {
                DateTime start = utc.Date.AddDays(d).AddMinutes(StartMin);
                if (start > utc && OnAir(start)) return (int)Math.Ceiling((start - utc).TotalMinutes);
            }
            return null;
        }

        /// <summary>Persistenz 4 = nur im Winter, 5 = nur im Sommer aktiv.</summary>
        public bool ActiveInSeason(DateTime utc)
        {
            bool summer = ShortwaveSchedule.SeasonFor(utc)[0] == 'a';
            return !(Persistence == 4 && summer) && !(Persistence == 5 && !summer);
        }

        /// <summary>Befristete Sendung (Persistenz 6) schon vorbei?</summary>
        public bool Expired(DateTime utc)
        {
            if (Persistence != 6) return false;
            int stop = DayOfYear(StopDate, utc.Year), start = DayOfYear(StartDate, utc.Year);
            if (stop < 0) return false;
            int doy = utc.DayOfYear;
            return start >= 0 && start <= stop ? doy > stop : false;
        }

        /// <summary>Gilt die Tagesangabe für den Sendetag? Unbekannte Angaben (irr, alt, test …) gelten als „möglich“.</summary>
        public bool DayMatches(DateTime day)
        {
            string d = Days.Trim();
            if (d.Length == 0) return true;
            int dow = ((int)day.DayOfWeek + 6) % 7 + 1; // 1 = Montag … 7 = Sonntag
            if (Regex.IsMatch(d, "^[1-7]+$")) return d.IndexOf((char)('0' + dow)) >= 0;
            // „24Dec“ – einzelnes Datum
            var m = Regex.Match(d, "^(\\d{1,2})(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)$");
            if (m.Success) return day.Day == int.Parse(m.Groups[1].Value) && day.Month == MonthIndex(m.Groups[2].Value);
            // „1.Su“ – n-ter Wochentag im Monat
            m = Regex.Match(d, "^([1-5])\\.(Mo|Tu|We|Th|Fr|Sa|Su)$");
            if (m.Success) return dow == DayIndex(m.Groups[2].Value) && (day.Day - 1) / 7 + 1 == int.Parse(m.Groups[1].Value);
            // „Mo-Fr“, „SaSu“, „MoWeFr“
            m = Regex.Match(d, "^(Mo|Tu|We|Th|Fr|Sa|Su)-(Mo|Tu|We|Th|Fr|Sa|Su)$");
            if (m.Success)
            {
                int a = DayIndex(m.Groups[1].Value), b = DayIndex(m.Groups[2].Value);
                return a <= b ? dow >= a && dow <= b : dow >= a || dow <= b;
            }
            if (Regex.IsMatch(d, "^((Mo|Tu|We|Th|Fr|Sa|Su))+$"))
            {
                for (int i = 0; i + 1 < d.Length; i += 2) if (DayIndex(d.Substring(i, 2)) == dow) return true;
                return false;
            }
            return true;
        }

        private bool DateMatches(DateTime day)
        {
            int start = DayOfYear(StartDate, day.Year), stop = DayOfYear(StopDate, day.Year);
            if (Persistence != 6 || start < 0 || stop < 0) return true;
            int doy = day.DayOfYear;
            return start <= stop ? doy >= start && doy <= stop : doy >= start || doy <= stop; // Saison über Jahreswechsel
        }

        private static int DayOfYear(string ddmm, int year)
        {
            if (ddmm == null || !Regex.IsMatch(ddmm, "^\\d{4}$")) return -1;
            int dd = int.Parse(ddmm.Substring(0, 2)), mm = int.Parse(ddmm.Substring(2, 2));
            if (mm < 1 || mm > 12 || dd < 1 || dd > DateTime.DaysInMonth(year, mm)) return -1;
            return new DateTime(year, mm, dd).DayOfYear;
        }

        private static int DayIndex(string s) { return Array.IndexOf(new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" }, s) + 1; }
        private static int MonthIndex(string s) { return Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, s) + 1; }
    }

    /// <summary>
    /// Deutschsprachige Kurzwellensendungen aus dem EiBi-Sendeplan (eibispace.de, frei nutzbar mit Quellenangabe).
    /// Im Programm liegt ein Stand bei; „Aktualisieren“ lädt den Plan der laufenden Saison und speichert die
    /// deutschsprachigen Einträge in %APPDATA%\FT991A-Backup\kw-hoerplan.csv.
    /// </summary>
    public static class ShortwaveSchedule
    {
        public const double MinKhz = 2300, MaxKhz = 30000; // Kurzwelle (ab 120-m-Band)
        private const int MaxDownload = 8 * 1024 * 1024;

        private static readonly (string Name, double From, double To)[] Bands =
        {
            ("120 m", 2300, 2495), ("90 m", 3200, 3400), ("75 m", 3900, 4000), ("60 m", 4750, 5060),
            ("49 m", 5900, 6200), ("41 m", 7200, 7450), ("31 m", 9400, 9900), ("25 m", 11600, 12100),
            ("22 m", 13570, 13870), ("19 m", 15100, 15800), ("16 m", 17480, 17900), ("15 m", 18900, 19020),
            ("13 m", 21450, 21850), ("11 m", 25670, 26100)
        };

        public static string[] BandNames { get { return Bands.Select(b => b.Name).ToArray(); } }

        public static string BandOf(double khz)
        {
            foreach (var b in Bands) if (khz >= b.From && khz <= b.To) return b.Name;
            return "";
        }

        /// <summary>EiBi-Saison: A = Sommer (Ende März bis Ende Oktober), B = Winter. Beispiel: Dezember 2026 → „b26“, Februar 2027 → „b26“.</summary>
        public static string SeasonFor(DateTime utc)
        {
            bool summer = utc > LastSunday(utc.Year, 3).AddHours(1) && utc < LastSunday(utc.Year, 10).AddHours(1);
            int year = utc.Year;
            if (!summer && utc.Month <= 3) year--;
            return (summer ? "a" : "b") + (year % 100).ToString("00");
        }

        private static DateTime LastSunday(int year, int month)
        {
            var d = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(-1);
            return d;
        }

        public static string DownloadUrl(string season) { return "http://www.eibispace.de/dx/sked-" + season + ".csv"; }

        public static string CacheFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup", "kw-hoerplan.csv"); }
        }

        /// <summary>Sprachauswahl im KW-Hörplan: EiBi-Sprachcode und deutscher Name (Anzeige über L.T).</summary>
        public static readonly string[][] LanguageChoices =
        {
            new[] { "D", "Deutsch" }, new[] { "E", "Englisch" }, new[] { "F", "Französisch" }, new[] { "S", "Spanisch" }, new[] { "I", "Italienisch" },
            new[] { "P", "Portugiesisch" }, new[] { "NL", "Niederländisch" }, new[] { "R", "Russisch" }, new[] { "UI", "Ukrainisch" },
            new[] { "RO", "Rumänisch" }, new[] { "TU", "Türkisch" }, new[] { "A", "Arabisch" }, new[] { "FS", "Persisch" },
            new[] { "M", "Chinesisch" }, new[] { "J", "Japanisch" }, new[] { "K", "Koreanisch" }, new[] { "VN", "Vietnamesisch" },
            new[] { "HI", "Hindi" }, new[] { "IN", "Indonesisch" }, new[] { "HA", "Hausa" }, new[] { "AM", "Amharisch" }
        };

        /// <summary>Standardsprache passend zur Oberfläche (de→D, en→E, fr→F, es→S, it→I).</summary>
        public static string DefaultLanguage()
        {
            switch (L.Code) { case "en": return "E"; case "fr": return "F"; case "es": return "S"; case "it": return "I"; default: return "D"; }
        }

        /// <summary>Kennzeichen in der Kopfzeile: Datei enthält alle Sprachen (ältere Stände nur deutsch).</summary>
        public const string AllLanguagesMark = "alle Sprachen";

        /// <summary>Kurzwellen-Einträge aller Sprachen aus einer EiBi-CSV (Spalten durch „;“ getrennt); ohne reine Zeitzeichen/CW/RTTY („-TS“, „-CW“ …).</summary>
        /// <remarks>DRM-Sendungen (Programmname endet auf „DIGITAL“) werden nicht angezeigt – das FT-991A kann DRM nicht dekodieren.
        /// Mit <paramref name="withDrm"/> = true bleiben sie erhalten (zum Speichern der unveränderten Rohdaten).</remarks>
        public static List<Broadcast> Parse(IEnumerable<string> lines, bool withDrm = false)
        {
            var list = new List<Broadcast>();
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("kHz", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("#")) continue;
                var c = raw.Split(';');
                if (c.Length < 9) continue;
                double khz;
                if (!double.TryParse(c[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out khz) || khz < MinKhz || khz > MaxKhz) continue;
                var langs = c[5].Split(',').Select(x => x.Trim()).ToArray();
                if (!langs.Any(x => x.Length > 0 && x[0] != '-')) continue;
                var tm = Regex.Match(c[1].Trim(), "^(\\d{2})(\\d{2})-(\\d{2})(\\d{2})$");
                if (!tm.Success) continue;
                int s = int.Parse(tm.Groups[1].Value) * 60 + int.Parse(tm.Groups[2].Value);
                int e = int.Parse(tm.Groups[3].Value) * 60 + int.Parse(tm.Groups[4].Value);
                if (s > 1440 || e > 1440) continue;
                int p; int.TryParse(c[8].Trim(), out p);
                if (p == 8 || p >= 90) continue; // inaktiv bzw. Versorgungsfunk
                if (!withDrm && IsDrm(c[4])) continue;
                list.Add(new Broadcast
                {
                    Khz = khz, StartMin = s, EndMin = e,
                    Days = Clean(c[2], 12), Itu = Clean(c[3], 6), Station = Clean(c[4], 60), Languages = Clean(c[5], 20),
                    Target = Clean(c[6], 12), Site = Clean(c[7], 20), Persistence = p,
                    StartDate = c.Length > 9 ? Clean(c[9], 4) : "", StopDate = c.Length > 10 ? Clean(c[10], 4) : ""
                });
            }
            return list.OrderBy(b => b.StartMin).ThenBy(b => b.Khz).ToList();
        }

        /// <summary>DRM-Ausstrahlung? EiBi kennzeichnet sie mit „DIGITAL“ am Ende des Programmnamens, teils ohne Leerzeichen („China Radio Int.DIGITAL“).</summary>
        public static bool IsDrm(string station)
        {
            string s = Clean(station, 200);
            return s.EndsWith("DIGITAL", StringComparison.Ordinal);
        }

        private static string Clean(string s, int max)
        {
            s = Regex.Replace(s ?? "", "[\\x00-\\x1F]", "").Trim();
            int br = s.IndexOf('['); // „[0826]“ = zuletzt gehört – nicht anzeigen
            if (br >= 0) s = s.Substring(0, br).Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        /// <summary>Plan laden: gespeicherter Stand aus dem Internet, sonst der im Programm enthaltene.</summary>
        public static List<Broadcast> Load(out string source)
        {
            try
            {
                if (File.Exists(CacheFile))
                {
                    var lines = File.ReadAllLines(CacheFile, Encoding.UTF8);
                    // älterer Stand nur mit deutschen Sendungen -> mitgelieferten Plan nehmen, bis neu geladen ist
                    if (!(lines.FirstOrDefault() ?? "").Contains(AllLanguagesMark)) throw new InvalidDataException();
                    var list = Parse(lines);
                    if (list.Count > 0) { source = SourceText(lines); return list; }
                }
            }
            catch { }
            var builtIn = BuiltIn();
            source = SourceText(builtIn);
            return Parse(builtIn);
        }

        public static string[] BuiltIn()
        {
            using (var s = typeof(ShortwaveSchedule).Assembly.GetManifestResourceStream("Ft991aBackup.kw-hoerplan.csv"))
            {
                if (s == null) return new string[0];
                using (var r = new StreamReader(s, Encoding.UTF8))
                    return r.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            }
        }

        /// <summary>Kopfzeile „# EiBi b26, geladen 2026-12-13“ → „EiBi B26, Stand 13.12.2026“.</summary>
        private static string SourceText(string[] lines)
        {
            var head = lines.FirstOrDefault(l => l.StartsWith("# EiBi ")) ?? "";
            var m = Regex.Match(head, "^# EiBi ([ab]\\d\\d), geladen (\\d{4})-(\\d{2})-(\\d{2})");
            return m.Success ? "EiBi " + m.Groups[1].Value.ToUpperInvariant() + ", " + L.T("Stand") + " " + m.Groups[4].Value + "." + m.Groups[3].Value + "." + m.Groups[2].Value : "EiBi";
        }

        /// <summary>Plan der laufenden Saison laden und die Kurzwellen-Einträge speichern. Liefert die Anzahl.</summary>
        public static async Task<int> DownloadAsync()
        {
            string season = SeasonFor(DateTime.UtcNow);
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxDownload })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("FT991A-Manager/" + AppInfo.Version);
                var resp = await http.GetAsync(DownloadUrl(season)).ConfigureAwait(false);
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    // neue Saison noch nicht veröffentlicht -> vorherige
                    season = PreviousSeason(season);
                    resp = await http.GetAsync(DownloadUrl(season)).ConfigureAwait(false);
                }
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                var text = Encoding.Latin1.GetString(bytes); // EiBi-Dateien sind ISO-8859-1
                var all = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                if (all.Length == 0 || !all[0].StartsWith("kHz", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("Unerwartetes Dateiformat"));
                var german = all.Where(l => Parse(new[] { l }, true).Count > 0).ToList(); // Rohdaten samt DRM speichern, ausgeblendet wird beim Lesen
                if (german.Count == 0) throw new InvalidDataException(L.T("Keine Sendungen gefunden"));
                german.Insert(0, "# EiBi " + season + ", geladen " + DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " – Quelle: www.eibispace.de – " + AllLanguagesMark);
                Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                File.WriteAllLines(CacheFile, german, new UTF8Encoding(false));
                await ShortwaveInfo.DownloadAsync(http).ConfigureAwait(false); // Standorte und Ländernamen (Fehler egal)
                return german.Count - 1;
            }
        }

        public static string PreviousSeason(string season)
        {
            int yy = int.Parse(season.Substring(1));
            return season[0] == 'b' ? "a" + yy.ToString("00") : "b" + ((yy + 99) % 100).ToString("00");
        }

        /// <summary>Gespeicherter Stand älter als eine Woche oder aus einer anderen Saison?</summary>
        public static bool CacheOutdated()
        {
            try
            {
                if (!File.Exists(CacheFile)) return true;
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile)).TotalDays > 7) return true;
                var head = File.ReadLines(CacheFile).FirstOrDefault() ?? "";
                if (!head.Contains(AllLanguagesMark)) return true;
                string season = SeasonFor(DateTime.UtcNow);
                return !head.StartsWith("# EiBi " + season) && !head.StartsWith("# EiBi " + PreviousSeason(season));
            }
            catch { return true; }
        }
    }
}
