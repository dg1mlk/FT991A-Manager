#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>
    /// Oberflächensprache. Schlüssel ist der deutsche Text; die Übersetzungen stehen in src\Lang\strings.txt
    /// (Spalten de ¦ en ¦ fr ¦ es ¦ it, Schreibweise wie im C#-Quelltext; als Ressource eingebettet). Fehlt eine Übersetzung, bleibt der deutsche Text.
    /// </summary>
    public static class L
    {
        public static readonly string[] Codes = { "de", "en", "fr", "es", "it" };
        public static readonly string[] Names = { "Deutsch", "English", "Français", "Español", "Italiano" };

        private static Dictionary<string, string[]>? table;
        private static int index;

        /// <summary>Aktuelle Sprache (de, en, fr, es, it).</summary>
        public static string Code { get { return Codes[index]; } }
        public static string Name { get { return Names[index]; } }

        private static string SettingsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FT991A-Backup", "language.txt"); }
        }

        /// <summary>Gespeicherte Sprache laden, sonst die Windows-Sprache (Englisch, wenn nicht unterstützt).</summary>
        public static void Init()
        {
            string? code = null;
            try { if (File.Exists(SettingsFile)) code = File.ReadAllText(SettingsFile).Trim(); } catch { }
            string? env = Environment.GetEnvironmentVariable("FT991A_LANG"); // für Screenshots/Tests
            if (!string.IsNullOrEmpty(env)) code = env;
            if (string.IsNullOrEmpty(code)) code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            Set(code!);
        }

        /// <summary>Sprache für diesen Programmlauf setzen (ohne zu speichern).</summary>
        public static void Set(string code)
        {
            int i = Array.IndexOf(Codes, (code ?? "").ToLowerInvariant());
            index = i >= 0 ? i : 1;
        }

        /// <summary>Sprache dauerhaft speichern (wirksam nach Neustart).</summary>
        public static void Save(string code)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                File.WriteAllText(SettingsFile, code);
            }
            catch { }
        }

        /// <summary>Text übersetzen (Schlüssel = deutscher Text).</summary>
        public static string T(string de)
        {
            if (index == 0 || string.IsNullOrEmpty(de)) return de;
            var t = Table();
            string[]? row;
            if (t.TryGetValue(de, out row) && index < row.Length && row[index].Length > 0) return row[index];
            return de;
        }

        /// <summary>Text mit Platzhaltern {0}, {1} … übersetzen und füllen.</summary>
        public static string F(string de, params object?[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, T(de), args);
        }

        /// <summary>Alle Schlüssel (für den Selbsttest).</summary>
        public static IReadOnlyDictionary<string, string[]> All { get { return Table(); } }

        private static Dictionary<string, string[]> Table()
        {
            if (table != null) return table;
            var t = new Dictionary<string, string[]>(StringComparer.Ordinal);
            try
            {
                using (var s = typeof(L).Assembly.GetManifestResourceStream("Ft991aBackup.strings.txt"))
                    if (s != null)
                        using (var r = new StreamReader(s, Encoding.UTF8))
                        {
                            string? line;
                            while ((line = r.ReadLine()) != null)
                            {
                                if (line.Length == 0 || line[0] == '#') continue;
                                var cols = line.Split('¦');
                                for (int i = 0; i < cols.Length; i++) cols[i] = Unescape(cols[i]);
                                // Leerzeichen am Anfang/Ende des Schlüssels gelten auch für die Übersetzungen
                                string key = cols[0], lead = key.Substring(0, key.Length - key.TrimStart(' ').Length), trail = key.Substring(key.TrimEnd(' ').Length);
                                for (int i = 1; i < cols.Length; i++)
                                    if (cols[i].Length > 0) cols[i] = lead + cols[i].Trim(' ') + trail;
                                if (cols[0].Length > 0) t[cols[0]] = cols;
                            }
                        }
            }
            catch { }
            table = t;
            return t;
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            // wie im C#-Quelltext: \n, \t, \", \\
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
