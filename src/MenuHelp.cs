using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Kurze Erklärung je Menüpunkt (Tooltip im Reiter Menü), aus src\Data\menu-hilfe.txt.
    /// Texte gibt es auf Deutsch und Englisch; die übrigen Sprachen zeigen den englischen Text.
    /// </summary>
    public static class MenuHelp
    {
        private static Dictionary<string, string[]> table;

        /// <summary>Erklärung zum Menüpunkt (Nummer „001“ … „153“) in der eingestellten Sprache, umbrochen auf etwa 70 Zeichen; leer, wenn keine vorhanden.</summary>
        public static string Get(string number)
        {
            string[] row;
            if (number == null || !Table().TryGetValue(number, out row)) return "";
            return Wrap(L.Code == "de" ? row[0] : row[1], 70);
        }

        /// <summary>Roher Text einer Sprache (0 = Deutsch, 1 = Englisch), für den Selbsttest.</summary>
        public static string Raw(string number, int lang)
        {
            string[] row;
            return number != null && Table().TryGetValue(number, out row) && lang >= 0 && lang < row.Length ? row[lang] : "";
        }

        private static Dictionary<string, string[]> Table()
        {
            if (table != null) return table;
            var t = new Dictionary<string, string[]>(StringComparer.Ordinal);
            try
            {
                using (var s = typeof(MenuHelp).Assembly.GetManifestResourceStream("Ft991aBackup.menu-hilfe.txt"))
                    if (s != null)
                        using (var r = new StreamReader(s, Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                if (line.Length == 0 || line[0] == '#') continue;
                                var cols = line.Split('¦');
                                if (cols.Length < 3) continue;
                                t[cols[0].Trim()] = new[] { cols[1].Replace("\\n", "\n").Trim(), cols[2].Replace("\\n", "\n").Trim() };
                            }
                        }
            }
            catch { }
            table = t;
            return t;
        }

        /// <summary>Lange Zeilen an Leerzeichen umbrechen (Tooltips brechen nicht selbst um).</summary>
        private static string Wrap(string text, int width)
        {
            var sb = new StringBuilder();
            foreach (var para in text.Split('\n'))
            {
                if (sb.Length > 0) sb.Append('\n');
                int col = 0;
                foreach (var word in para.Split(' '))
                {
                    if (word.Length == 0) continue;
                    if (col > 0 && col + 1 + word.Length > width) { sb.Append('\n'); col = 0; }
                    else if (col > 0) { sb.Append(' '); col++; }
                    sb.Append(word); col += word.Length;
                }
            }
            return sb.ToString();
        }
    }
}
