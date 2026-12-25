using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Ft991aBackup
{
    /// <summary>
    /// Zentrale Sendesperre: Jeder CAT-Befehl läuft hier durch, bevor er zum Gerät geht (echte Schnittstelle und Simulation).
    /// Befehle, die auf Senden schalten (TX1, TX2, MX1), werden verworfen, solange kein gültiges Rufzeichen eingegeben ist.
    /// Zurück auf Empfang (TX0, MX0) und Abfragen (TX;, MX;) gehen immer.
    /// Entscheidung DG1MLK (2026-12-13): Die Sendesperre ist aufgehoben, sobald ein gültiges Rufzeichen eingegeben ist
    /// (Eingabe im Reiter DX-Cluster, SetCallsign). Speicher-Schreibbefehle beim Abstimmen bleiben immer gesperrt.
    /// </summary>
    public static class TxGuard
    {
        private static readonly Regex KeyDown = new Regex(@"^(TX[12]|MX1)$", RegexOptions.CultureInvariant);

        /// <summary>Wird gemeldet, wenn ein Sendebefehl verworfen wurde (Text für das Protokoll).</summary>
        public static event Action<string> Blocked;

        /// <summary>Zahl der verworfenen Sendebefehle seit Programmstart (für den Selbsttest).</summary>
        public static int BlockedCount { get; private set; }

        /// <summary>Rufzeichen, das die Sendesperre aufhebt; leer = Senden gesperrt.</summary>
        public static string Callsign { get; private set; } = "";
        /// <summary>Senden erlaubt (gültiges Rufzeichen eingegeben).</summary>
        public static bool TxEnabled { get { return Callsign.Length > 0; } }
        /// <summary>Freigabe geändert (true = Senden erlaubt, Rufzeichen).</summary>
        public static event Action<bool, string> TxEnabledChanged;

        private static readonly Regex TxCall = new Regex(@"^(?=[A-Z0-9]*[A-Z])[A-Z0-9]{1,3}[0-9][A-Z0-9]{0,3}[A-Z](/[A-Z0-9]{1,4})?$", RegexOptions.CultureInvariant);

        /// <summary>Rufzeichen für die Sendefreigabe: Präfix, Ziffer, Suffix mit Buchstaben am Ende, optional /P usw. (ohne SSID -n).</summary>
        public static bool IsValidTxCall(string call)
        {
            return TxCall.IsMatch(NormalizeCall(call));
        }

        private static string NormalizeCall(string call)
        {
            string c = (call ?? "").Trim().ToUpperInvariant();
            int dash = c.IndexOf('-');
            return dash > 0 ? c.Substring(0, dash) : c; // Cluster-SSID (-2) gehört nicht zum Rufzeichen
        }

        /// <summary>Rufzeichen setzen: gültig = Senden freigegeben, sonst gesperrt.</summary>
        public static void SetCallsign(string call)
        {
            string c = IsValidTxCall(call) ? NormalizeCall(call) : "";
            if (c == Callsign) return;
            Callsign = c;
            var h = TxEnabledChanged; if (h != null) h(TxEnabled, c);
        }

        /// <summary>Liefert den Befehl ohne Sendeanteile zurück (leer, wenn nichts übrig bleibt). Mit Rufzeichen unverändert.</summary>
        public static string Filter(string command)
        {
            if (TxEnabled) return command;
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

        // ------------------------------------------------------------ CI-V (Icom IC-7300, IC-705, IC-7110)

        /// <summary>
        /// Sendesperre für CI-V: true, wenn der Rahmen zum Gerät darf. Verworfen werden
        /// (1) alles, was Senden auslöst: 1C 00 01 (TX ein), 1C 01 02 (Tuner-Abstimmung, sendet einen Träger),
        ///     17 (CW-Text senden), 28 (Sprachspeicher senden; nur 28 00 00 = Stopp geht durch), 16 46 01 (VOX ein);
        /// (2) Speicher-/Menü-Schreibbefehle: 09 (VFO → Speicher), 0B (Speicher löschen), Schreiben mit 1A 00/1A 01/1A 02/1A 05;
        /// (3) jeder Befehl, der nicht ausdrücklich freigegeben ist (Liste unten) – unbekannte Befehle gehen nie raus.
        /// Ein Vorsatz 29 (bei anderen Icom-Geräten: Befehl für Haupt-/Neben-Empfänger; IC-7300/IC-705/IC-7110 kennen ihn laut
        /// Reference Guide nicht) wird vorsorglich ausgepackt und der innere Befehl ebenso geprüft.
        /// </summary>
        public static bool AllowCiv(byte[] frame)
        {
            var f = CivFrame.Parse(frame);
            string why = f == null ? "ungültig" : CivBlockReason(f.Payload);
            if (why == null || (why == "tx" && TxEnabled)) return true; // Senden mit Rufzeichen freigegeben
            BlockedCount++;
            string hex = CivFrame.Hex(frame);
            var h = Blocked;
            if (h != null)
            {
                if (why == "tx") h(L.F("CI-V-Sendebefehl {0} gesperrt – das Programm schaltet das Gerät nicht auf Senden.", hex));
                else if (why == "mem") h(L.F("CI-V-Schreibbefehl {0} gesperrt – das Programm schreibt keine Speicher oder Menüs.", hex));
                else h(L.F("CI-V-Befehl {0} gesperrt (nicht freigegeben).", hex));
            }
            return false;
        }

        /// <summary>null = erlaubt; "tx" = Sendebefehl; "mem" = Schreibbefehl; "unbekannt" = nicht freigegeben.</summary>
        public static string CivBlockReason(byte[] p)
        {
            if (p == null || p.Length == 0) return "unbekannt";
            byte cmd = p[0];
            int sub = p.Length > 1 ? p[1] : -1;
            int len = p.Length;
            // 29 00/01 <Befehl …> (andere Icom-Geräte) – vorsorglich den inneren Befehl prüfen
            if (cmd == 0x29) return len >= 3 && (sub == 0x00 || sub == 0x01) ? CivBlockReason(Sub(p, 2)) : "unbekannt";

            // (1) Senden
            if (cmd == 0x1C && sub == 0x00 && len >= 3 && p[2] != 0x00) return "tx";        // 1C 00 01 = TX
            if (cmd == 0x1C && sub == 0x01 && len >= 3 && p[2] == 0x02) return "tx";        // 1C 01 02 = Tuner abstimmen (sendet)
            if (cmd == 0x1C && sub != 0x00 && sub != 0x01) return "tx";                      // übrige 1C-Befehle (z. B. Sendefrequenz-Monitor) nicht freigegeben
            if (cmd == 0x17) return "tx";                                                    // CW-Text senden
            if (cmd == 0x28) return len == 3 && sub == 0x00 && p[2] == 0x00 ? null : "tx";   // Sprachspeicher senden; 28 00 00 = Stopp
            if (cmd == 0x16 && sub == 0x46 && len >= 3 && p[2] != 0x00) return "tx";        // VOX ein: Audio vom PC würde senden
            if (cmd == 0x16 && sub == 0x47 && len >= 3 && p[2] != 0x00) return "tx";        // Break-in ein: CW-Tastung sendet ohne PTT

            // (2) Speicher und Menüs schreiben: nie beim Abstimmen; 1A 00 und 1A 05 nur während einer Wiederherstellung (BeginCivRestore)
            if (cmd == 0x09 || cmd == 0x0B) return "mem";                                    // VFO → Speicher, Speicher löschen: nie
            if (cmd == 0x1A && sub == 0x00 && len == 5) return "mem";                         // IC-7300: 1A 00 cccc FF = Kanal löschen: nie
            if (cmd == 0x1A && sub == 0x00 && len > 6)                                       // Speicherinhalt setzen (lesen: 1A 00 + 2 bzw. 4 Byte Adresse)
                return restoreDepth > 0 && !(len == 7 && p[6] == 0xFF) ? null : "mem";       // IC-705/IC-7110: 1A 00 gggg cccc FF = löschen: nie
            if (cmd == 0x1A && (sub == 0x01 || sub == 0x02) && len > 4) return "mem";         // Bandstapel-/Keyer-Inhalt setzen
            if (cmd == 0x1A && sub == 0x05 && len > 4)                                        // Menüeinstellung setzen
            {
                int item = Bcd.FromBcd(p, 2, 2);
                if (restoreDepth == 0) return "mem";
                return restoreDenied != null && restoreDenied.Contains(item) ? "tx" : null;    // USB SEND/Keying, CI-V … nie
            }

            // (3) Freigabeliste – nur was der Live-Betrieb braucht
            switch (cmd)
            {
                case 0x03: case 0x04: return len == 1 ? null : "unbekannt";       // Frequenz/Mode lesen
                case 0x05: return len == 6 ? null : "unbekannt";                  // Frequenz setzen (5 Byte BCD)
                case 0x06: return len == 2 || len == 3 ? null : "unbekannt";      // Mode (+ Filter) setzen
                case 0x07: return len <= 2 ? null : "unbekannt";                  // VFO-Betrieb wählen (kein Speichern)
                case 0x08: return len <= 3 ? null : "unbekannt";                  // Speicherkanal aufrufen (kein Speichern)
                case 0x11: return len <= 2 ? null : "unbekannt";                  // Abschwächer
                case 0x14: return sub >= 0x01 && sub <= 0x12 && (len == 2 || len == 4) ? null : "unbekannt"; // Pegel lesen/setzen
                case 0x15: return len == 2 ? null : "unbekannt";                  // Messwerte nur lesen
                case 0x16: return len == 2 || len == 3 ? null : "unbekannt";      // Funktionen ein/aus
                case 0x19: return sub == 0x00 && len == 2 ? null : "unbekannt";   // Geräte-ID lesen
                case 0x1A:
                    if (sub == 0x03) return len <= 3 ? null : "unbekannt";       // ZF-Filterbreite
                    if (sub == 0x06) return len == 2 || len == 4 ? null : "unbekannt"; // Datenmodus
                    if (sub == 0x00) return len == 4 || len == 6 || restoreDepth > 0 ? null : "unbekannt"; // Speicher lesen (2 bzw. 4 Byte Adresse)
                    if (sub == 0x01 || sub == 0x02 || sub == 0x05) return null; // nur lesen (Länge oben geprüft)
                    return "unbekannt";
                case 0x1C: return len <= 3 ? null : "unbekannt";                  // 1C 00 lesen/00, 1C 01 Tuner aus/ein/lesen
                default: return "unbekannt";
            }
        }

        private static int restoreDepth;
        private static ISet<int> restoreDenied;

        /// <summary>
        /// Während der Wiederherstellung (Sicherung zurückspielen) Speicherinhalte (1A 00) und Menüeinstellungen (1A 05) zulassen –
        /// außer den Menünummern in denied (Verbindung und Sendetastung). Sendebefehle bleiben immer gesperrt.
        /// </summary>
        public static IDisposable BeginCivRestore(ISet<int> denied)
        {
            restoreDenied = denied;
            restoreDepth++;
            return new RestoreScope();
        }

        private sealed class RestoreScope : IDisposable
        {
            private bool done;
            public void Dispose()
            {
                if (done) return;
                done = true;
                if (--restoreDepth <= 0) { restoreDepth = 0; restoreDenied = null; }
            }
        }

        private static byte[] Sub(byte[] p, int from)
        {
            var r = new byte[p.Length - from];
            Array.Copy(p, from, r, 0, r.Length);
            return r;
        }
    }
}
