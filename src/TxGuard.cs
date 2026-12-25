using System;
using System.Collections.Generic;
using System.Globalization;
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
                return restoreDenied != null && restoreDenied.Contains(item) ? "mem" : null;   // USB SEND/Keying, CI-V … nie (auch nicht mit Rufzeichen)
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
                case 0x18: return len == 2 && (sub == 0x00 || sub == 0x01) ? null : "unbekannt"; // Gerät aus/ein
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

        // ------------------------------------------------------------ Kenwood (TS-590S)

        /// <summary>
        /// Sendesperre für Kenwood-Befehle (ein oder mehrere Befehle mit ';'): true, wenn alle zum Gerät dürfen.
        /// Verworfen werden (1) alles, was Senden auslöst: TX (auch „TX;“ allein = Senden!), KY (CW-Text), PB1–5
        /// (Sprach-/CW-Speicher senden), AC mit Tuner-Start, VX1 (VOX bzw. Break-in); (2) Speicher-/Menü-Schreibbefehle:
        /// MW und EX setzen nur während einer Wiederherstellung, QI/QD/SV/SS/SU/AS/SR (Speichern, Löschen, Reset) nie;
        /// (3) alles, was nicht ausdrücklich freigegeben ist.
        /// </summary>
        public static bool AllowKenwood(string commands)
        {
            if (string.IsNullOrEmpty(commands)) return false;
            foreach (var part in commands.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string why = KenwoodBlockReason(part);
                if (why == null || (why == "tx" && TxEnabled)) continue; // Senden mit Rufzeichen freigegeben
                BlockedCount++;
                var h = Blocked;
                if (h != null)
                {
                    if (why == "tx") h(L.F("Sendebefehl {0} gesperrt – das Programm schaltet das Gerät nicht auf Senden.", part + ";"));
                    else if (why == "mem") h(L.F("Schreibbefehl {0} gesperrt – das Programm schreibt keine Speicher oder Menüs.", part + ";"));
                    else h(L.F("Befehl {0} gesperrt (nicht freigegeben).", part + ";"));
                }
                return false;
            }
            return true;
        }

        private static readonly Regex KenwoodAllowed = new Regex(
            @"^(ID|FV|AI0?|IF|FA(\d{11})?|FB|FR[012]?|FT|MD[1-79]?|DA[01]?|SM0?|RM[123]?|AG0(\d{3})?|RG(\d{3})?|SQ0(\d{3})?|PC(\d{3})?" +
            @"|GC[0-3]?|GT(\d{2})?|NB[0-2]?|NL(\d{3})?|NR[0-2]?|RL(\d{2})?|BC[0-2]?|NT([0-2][01])?|BP(\d{3})?|RA(0[01])?|PA[01]?|FL[12]?" +
            @"|FW(\d{4})?|SH(\d{2})?|SL(\d{2})?|IS( \d{4})?|MC([0-9 ]\d{2})?|MR[01][0-9 ]\d{2}|PS[01]?|RX|PB0?|VX0?|KY|AC|EX\d{3}0000)$",
            RegexOptions.CultureInvariant);

        /// <summary>null = erlaubt; "tx" = Sendebefehl; "mem" = Schreibbefehl; "unbekannt" = nicht freigegeben. Befehl ohne ';'.</summary>
        public static string KenwoodBlockReason(string c)
        {
            if (string.IsNullOrEmpty(c) || c.Length < 2) return "unbekannt";
            string cmd = c.Substring(0, 2).ToUpperInvariant();
            c = cmd + c.Substring(2);

            // (1) Senden
            if (cmd == "TX") return "tx";                                         // TX; TX0; TX1; TX2; – jede Form schaltet auf Senden
            if (cmd == "KY") return c == "KY" ? null : "tx";                      // CW-Text senden (KY; = Puffer lesen)
            if (cmd == "PB") return c == "PB" || c == "PB0" ? null : "tx";        // Sprach-/CW-Speicher senden; PB0 = Stopp
            if (cmd == "AC") return c == "AC" ? null : c.Length >= 5 && c[4] == '1' ? "tx" : "unbekannt"; // AC111 = Tuner-Abstimmung (sendet)
            if (cmd == "VX") return c == "VX" || c == "VX0" ? null : "tx";        // VOX bzw. Break-in (CW) ein

            // (2) Speicher und Menüs schreiben
            if (cmd == "MW") return restoreDepth > 0 && c.Length == 49 ? null : "mem"; // Speicherkanal schreiben: nur beim Wiederherstellen
            if (cmd == "QI" || cmd == "QD" || cmd == "SV" || cmd == "SS" || cmd == "SU" || cmd == "AS" || cmd == "SR") return "mem";
            if (cmd == "EX" && c.Length > 9)                                      // Menü setzen: EXnnn0000<Wert>
            {
                int item;
                if (!int.TryParse(c.Substring(2, 3), NumberStyles.None, CultureInfo.InvariantCulture, out item) || c.Substring(5, 4) != "0000") return "unbekannt";
                if (restoreDepth == 0) return "mem";
                return restoreDenied != null && restoreDenied.Contains(item) ? "mem" : null; // COM/USB-Geschwindigkeit, DATA VOX … nie (auch nicht mit Rufzeichen)
            }

            // (3) Freigabeliste – nur was Live-Betrieb und Sicherung brauchen
            return KenwoodAllowed.IsMatch(c) ? null : "unbekannt";
        }

        private static int restoreDepth;
        private static ISet<int> restoreDenied;

        /// <summary>
        /// Während der Wiederherstellung (Sicherung zurückspielen) Speicherinhalte (CI-V 1A 00, Kenwood MW) und Menüeinstellungen
        /// (CI-V 1A 05, Kenwood EX) zulassen –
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
