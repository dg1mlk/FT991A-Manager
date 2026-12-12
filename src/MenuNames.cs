using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Bezeichnungen und Wertebereiche der FT-991A-Menüpunkte (aus dem CAT-Handbuch, siehe MenuData).
    /// Über die Datei "menu_names.txt" neben der EXE (Zeilen "NNN=Bezeichnung") lassen sich Namen überschreiben.
    /// </summary>
    public static class MenuNames
    {
        private static Dictionary<string, string> names;
        private static Dictionary<string, string> ranges;
        private static Dictionary<string, Dictionary<int, string>> options;

        public static string FileName
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "menu_names.txt"); }
        }

        public static string Get(string number)
        {
            if (names == null) Load();
            string n;
            return names.TryGetValue(number, out n) ? n : "";
        }

        /// <summary>Wertebereich / Auswahlmöglichkeiten laut Handbuch.</summary>
        public static string Range(string number)
        {
            if (names == null) Load();
            string r;
            return ranges.TryGetValue(number, out r) ? r : "";
        }

        /// <summary>Klartext zu einem Wert, wenn der Menüpunkt feste Auswahlmöglichkeiten hat (z. B. "2" → "ELEKEY-A").</summary>
        public static string Meaning(string number, string value)
        {
            if (names == null) Load();
            Dictionary<int, string> opts;
            int v;
            if (options.TryGetValue(number, out opts) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                string text;
                if (opts.TryGetValue(v, out text)) return text;
            }
            return "";
        }

        public static void Load()
        {
            var n = new Dictionary<string, string>();
            var r = new Dictionary<string, string>();
            var o = new Dictionary<string, Dictionary<int, string>>();
            foreach (var item in MenuData.Items)
            {
                n[item[0]] = item[1];
                r[item[0]] = item[2];
                // Auswahlmöglichkeiten "0: OFF   1: BUG   2: ELEKEY-A" einsammeln (nur bei reinen Auswahllisten)
                var ms = Regex.Matches(item[2], @"(?:^|\s{2,})(\d{1,2})\s?:\s*(.+?)(?=\s{2,}\d{1,2}\s?:|$)");
                if (ms.Count >= 2 && item[2].IndexOf('~') < 0)
                {
                    var d = new Dictionary<int, string>();
                    foreach (Match m in ms) d[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value.Trim();
                    o[item[0]] = d;
                }
            }
            try
            {
                if (File.Exists(FileName))
                    foreach (var line in File.ReadAllLines(FileName, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq == 3 && !line.StartsWith("#")) n[line.Substring(0, 3)] = line.Substring(4).Trim();
                    }
            }
            catch { }
            names = n; ranges = r; options = o;
        }
    }
}
