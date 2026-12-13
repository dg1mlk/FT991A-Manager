using System;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Zentrale Sendesperre: Jeder CAT-Befehl läuft hier durch, bevor er zum Gerät geht (echte Schnittstelle und Simulation).
    /// Befehle, die auf Senden schalten (TX1, TX2, MX1), werden verworfen. Zurück auf Empfang (TX0, MX0) und Abfragen (TX;, MX;) gehen immer.
    /// Senden ist im Programm noch gesperrt; die Freigabe kommt erst mit dem Sendeweg (Konzept: Rufzeichen, Freigabe je Sitzung,
    /// Bandplan, Leistungsgrenze, Höchstdauer) und nur nach ausdrücklicher Freigabe durch DG1MLK.
    /// </summary>
    public static class TxGuard
    {
        private static readonly Regex KeyDown = new Regex(@"^(TX[12]|MX1)$", RegexOptions.CultureInvariant);

        /// <summary>Wird gemeldet, wenn ein Sendebefehl verworfen wurde (Text für das Protokoll).</summary>
        public static event Action<string> Blocked;

        /// <summary>Zahl der verworfenen Sendebefehle seit Programmstart (für den Selbsttest).</summary>
        public static int BlockedCount { get; private set; }

        /// <summary>Liefert den Befehl ohne Sendeanteile zurück (leer, wenn nichts übrig bleibt).</summary>
        public static string Filter(string command)
        {
            if (string.IsNullOrEmpty(command) || command.IndexOf("TX", StringComparison.Ordinal) < 0 && command.IndexOf("MX", StringComparison.Ordinal) < 0)
                return command;
            var parts = command.Split(';');
            var kept = new System.Text.StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                if (KeyDown.IsMatch(p))
                {
                    BlockedCount++;
                    var h = Blocked; if (h != null) h(L.F("Sendebefehl {0} gesperrt – das Programm schaltet das Gerät nicht auf Senden.", p));
                    continue;
                }
                kept.Append(parts[i]).Append(';');
            }
            return kept.ToString();
        }
    }
}
