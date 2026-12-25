using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;

namespace Ft991aBackup
{
    public enum RigProtocol { YaesuCat, IcomCiv, KenwoodCat }

    /// <summary>
    /// Gerätetyp: alles, was vom Funkgerät abhängt. Das übrige Programm spricht intern die CAT-Befehle des FT-991A
    /// („Zwischensprache“: FA, MD0, IF, SM0, AG0 …); ein Profil liefert den Übertragungsweg, der diese Befehle
    /// beim FT-991A unverändert durchreicht und bei Icom in CI-V übersetzt (CivCatBridge).
    /// Gerätebefehle laufen weiterhin nur über den LiveController bzw. RigControl.
    /// </summary>
    public abstract class RigProfile
    {
        /// <summary>Kennung in settings.txt, z. B. "FT-991A".</summary>
        public abstract string Id { get; }
        /// <summary>Anzeigename.</summary>
        public virtual string Name { get { return Id; } }
        public abstract RigProtocol Protocol { get; }

        /// <summary>Empfangsbereich des Geräts.</summary>
        public abstract bool InRxRange(long hz);
        /// <summary>Meldung, wenn eine Frequenz außerhalb liegt (mit Leerzeichen am Ende, danach folgt die Frequenz).</summary>
        public abstract string OutOfRangeText { get; }

        /// <summary>Funktionen der Empfängerleiste / des Live-Reiters (Befehle in der Zwischensprache).</summary>
        public abstract List<LiveFunc> LiveFuncs { get; }
        /// <summary>Bandbreitenstufen (Befehl SH0 der Zwischensprache).</summary>
        public abstract IFilterTable Filters { get; }

        /// <summary>Baudraten zur Auswahl und für die automatische Erkennung.</summary>
        public abstract string[] Bauds { get; }
        public abstract ICatTransport OpenSerial(string port, int baud, StopBits stop);
        public abstract ICatTransport CreateSimulation();
        /// <summary>Beim Start den „Enhanced COM Port“ (Silicon Labs, FT-991A) bevorzugen.</summary>
        public virtual bool PrefersEnhancedPort { get { return false; } }

        /// <summary>Betriebsart (interner Modecode) an das Gerät anpassen; '\0' = Betriebsart nicht ändern.</summary>
        public virtual char MapMode(char code) { return code; }

        /// <summary>Geräte-ID aus „ID;“ (ohne ID und ;) passt zu diesem Gerät.</summary>
        public abstract bool IsExpectedId(string id);
        /// <summary>Protokollzeile nach dem Verbinden.</summary>
        public abstract string ConnectedLog(string id);
        /// <summary>Kurztext für die Verbindungsanzeige (ohne Port).</summary>
        public abstract string ConnectedText(string id);
        /// <summary>Text in der Verbindungsanzeige im Live-Betrieb (danach folgen Port und Baudrate).</summary>
        public abstract string LiveText { get; }
        /// <summary>Fehlermeldung, wenn das Gerät nicht antwortet.</summary>
        public abstract string NoAnswerText { get; }

        // ---- Pegelanzeige in dBm: Näherungswerte, Standard = FT-991A
        /// <summary>Vorverstärkung in dB je Stellung (PA0 der Zwischensprache: 1 = AMP1, 2 = AMP2).</summary>
        public virtual int AmpGainDb(int amp) { return amp == 1 ? 10 : amp == 2 ? 20 : 0; }
        /// <summary>Dämpfung des eingeschalteten Abschwächers in dB.</summary>
        public virtual int AttDb(long hz) { return 12; }
        /// <summary>Kürzel des Vorverstärkers in der Anzeige.</summary>
        public virtual string AmpMark(int amp) { return amp == 1 ? "AMP1" : amp == 2 ? "AMP2" : ""; }

        // ---- Gerät ein/aus
        /// <summary>Befehl zum Ein- bzw. Ausschalten, wie er im Protokoll steht.</summary>
        public virtual string PowerCommandText(bool on) { return on ? "PS1;" : "PS0;"; }
        /// <summary>
        /// Der USB-COM-Port kann beim Aus- oder Einschalten verschwinden und wiederkommen: Der Live-Betrieb öffnet ihn dann neu,
        /// statt zu enden.
        /// </summary>
        public virtual bool PortMayVanish { get { return false; } }

        /// <summary>Menü- und Speichersicherung vorhanden (Reiter Speicher/Menüs, Lesen/Schreiben).</summary>
        public abstract bool SupportsBackup { get; }
        /// <summary>
        /// Sicherung als Datei für Geräte außer dem FT-991A (der FT-991A sichert in Ft991a, mit den Tabellen „Speicher“/„Menüs“).
        /// transport = Übertragungsweg der laufenden Sitzung; null = nicht möglich.
        /// </summary>
        public virtual IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel) { return null; }
        /// <summary>Platzhalter: Bandscope-Daten vom Gerät (Icom: CI-V 27). Noch nicht umgesetzt.</summary>
        public virtual IRigScope Scope { get { return null; } }

        public override string ToString() { return Name; }
    }

    /// <summary>Platzhalter für die Sicherung je Gerät (Menüs/Einstellungen und Speicherkanäle).</summary>
    public interface IRigBackup
    {
        BackupData Backup(bool menus, bool memories, Action<int, int> progress);
        RestoreResult RestoreMenus(BackupData data, ISet<string> skip, Action<int, int> progress);
        RestoreResult RestoreMemories(BackupData data, Action<int, int> progress);
    }

    /// <summary>Platzhalter für Bandscope-Daten vom Gerät (Icom CI-V 27 00: Wellenform, 27 10/11: Scope ein/Daten ausgeben).</summary>
    public interface IRigScope
    {
        /// <summary>Eine Zeile Scope-Daten: Startfrequenz, Endfrequenz, Pegel je Punkt (0–160 beim IC-7300).</summary>
        event Action<long, long, byte[]> Line;
        bool Start();
        void Stop();
    }

    /// <summary>Bandbreitenstufen eines Geräts (Zwischensprache: SH0nn).</summary>
    public interface IFilterTable
    {
        /// <summary>Gruppe mit einstellbarer Bandbreite ("SSB", "CW", "DATA", …) oder null (z. B. AM/FM).</summary>
        string Group(char mode);
        /// <summary>Hz für Stufe index; -1 = gibt es nicht.</summary>
        int Hz(char mode, bool narrow, int index);
        /// <summary>Einstellbare Stufen, aufsteigend nach Breite.</summary>
        int[] Steps(char mode, bool narrow);
        /// <summary>Breite hängt vom Schmalfilter (NAR) ab (FT-991A); sonst wird narrow nicht beachtet.</summary>
        bool UsesNarrow { get; }
        /// <summary>Stufe 00 = Grundeinstellung der Betriebsart (FT-991A); sonst ist 00 eine echte Stufe.</summary>
        bool HasDefault { get; }
    }

    /// <summary>Geräteauswahl. Standard FT-991A; gewählt wird in der Verbindungsleiste, wirksam nach Neustart.</summary>
    public static class RigProfiles
    {
        public static readonly RigProfile Ft991a = new Ft991aProfile();
        public static readonly IcomProfile Ic7300 = new IcomProfile("IC-7300", 0x94);
        public static readonly IcomProfile Ic705 = new IcomProfile("IC-705", 0xA4);
        public static readonly IcomProfile Ic7110 = new IcomProfile("IC-7110", 0xBA);
        public static readonly KenwoodProfile Ts590s = new KenwoodProfile();
        public static readonly RigProfile[] All = { Ft991a, Ic7300, Ic705, Ic7110, Ts590s };

        /// <summary>Aktives Gerät (für den Selbsttest immer FT-991A).</summary>
        public static RigProfile Current = Ft991a;
        /// <summary>In den Einstellungen gewähltes Gerät (gilt nach dem nächsten Start).</summary>
        public static RigProfile Selected = Ft991a;

        /// <summary>
        /// Sichtbarer Text mit Gerätenamen: beim FT-991A unverändert, sonst „FT-991A“ durch den Namen des Geräts ersetzt
        /// (nach der Übersetzung, damit alle Sprachen gleich behandelt werden).
        /// </summary>
        public static string Brand(string text)
        {
            if (text == null || Current == Ft991a) return text;
            return text.Replace("FT-991A", Current.Name);
        }

        public static RigProfile ById(string id)
        {
            return All.FirstOrDefault(p => string.Equals(p.Id, (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Aus settings.txt: Zeile 11 = Gerät (fehlt sie: FT-991A), Zeile 12 = CI-V-Adresse hex (leer = Standard des Geräts).
        /// Ältere Dateien ohne diese Zeilen bleiben gültig.
        /// </summary>
        public static void Load(string[] lines)
        {
            var p = lines != null && lines.Length >= 11 ? ById(lines[10]) : null;
            Current = Selected = p ?? Ft991a;
            int adr = lines != null && lines.Length >= 12 ? ParseAddress(lines[11]) : -1;
            var icom = Current as IcomProfile;
            if (icom != null && adr > 0) icom.Address = (byte)adr;
        }

        /// <summary>Werte für die angehängten Zeilen in settings.txt (Gerät, CI-V-Adresse).</summary>
        public static string[] SettingsLines()
        {
            var icom = Selected as IcomProfile;
            return new[] { Selected.Id, icom != null && icom.Address != icom.DefaultAddress ? icom.Address.ToString("X2") : "" };
        }

        /// <summary>„94“, „94h“, „0x94“ → 0x94; -1 = ungültig (CI-V-Adressen 01–DF).</summary>
        public static int ParseAddress(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return -1;
            string s = text.Trim().ToUpperInvariant();
            if (s.StartsWith("0X")) s = s.Substring(2);
            if (s.EndsWith("H")) s = s.Substring(0, s.Length - 1);
            int v;
            if (s.Length < 1 || s.Length > 2 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return -1;
            return v >= 0x01 && v <= 0xDF && v != CivFrame.Controller ? v : -1;
        }
    }

    /// <summary>Yaesu FT-991A: alle Befehle unverändert wie bisher (CAT, SerialCatTransport, SimulatedRadio).</summary>
    public sealed class Ft991aProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400" };
        private static readonly Ft991aFilters filters = new Ft991aFilters();

        public override string Id { get { return "FT-991A"; } }
        public override RigProtocol Protocol { get { return RigProtocol.YaesuCat; } }

        /// <summary>Empfangsbereiche des FT-991A: 30 kHz–56 MHz, 118–164 MHz, 420–470 MHz.</summary>
        public override bool InRxRange(long hz)
        {
            return (hz >= 30000 && hz <= 56000000) || (hz >= 118000000 && hz <= 164000000) || (hz >= 420000000 && hz <= 470000000);
        }

        public override string OutOfRangeText { get { return L.T("Frequenz außerhalb des Bereichs des FT-991A: "); } }
        public override List<LiveFunc> LiveFuncs { get { return Ft991aBackup.LiveFuncs.Ft991a; } }
        public override IFilterTable Filters { get { return filters; } }
        public override string[] Bauds { get { return bauds; } }
        public override bool PrefersEnhancedPort { get { return true; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop) { return new SerialCatTransport(port, baud, stop); }
        public override ICatTransport CreateSimulation() { return new SimulatedRadio(); }

        public override bool IsExpectedId(string id) { return id == Ft991aBackup.Ft991a.Ft991aId; }
        public override string ConnectedLog(string id)
        {
            return L.T("Verbunden, Geräte-ID ") + id + (id == Ft991aBackup.Ft991a.Ft991aId ? L.T(" (FT-991A)") : L.T(" – ACHTUNG: kein FT-991A (erwartet 0670)"));
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.T("FT-991A verbunden") : L.T("Gerät-ID ") + id; }
        public override string LiveText { get { return L.T("FT-991A live  ·  "); } }
        public override string NoAnswerText
        {
            get { return L.T("Keine Antwort vom Funkgerät. COM-Port (\"Enhanced COM Port\"), Baudrate (Menü 031 CAT RATE) und USB-Kabel prüfen."); }
        }
        public override bool SupportsBackup { get { return true; } }
    }

    /// <summary>
    /// Icom IC-7300 / IC-705 / IC-7110 über CI-V (nur USB). Befehle nach den CI-V Reference Guides der Geräte; was am Gerät
    /// noch nicht geprüft ist, steht in CivCatBridge mit „// ungeprüft am Gerät“.
    /// </summary>
    public sealed class IcomProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400", "57600", "115200" };
        private readonly string id;
        private List<LiveFunc> funcs;

        public readonly byte DefaultAddress;
        /// <summary>CI-V-Adresse des Geräts (IC-7300: 94h, IC-705: A4h, IC-7110: BAh; am Gerät einstellbar).</summary>
        public byte Address;

        public IcomProfile(string id, byte defaultAddress)
        {
            this.id = id;
            DefaultAddress = Address = defaultAddress;
        }

        public bool IsIc705 { get { return id == "IC-705"; } }
        public bool IsIc7110 { get { return id == "IC-7110"; } }
        /// <summary>Speicher in Gruppen (Adresse 4 Byte: Gruppe + Kanal), Namen mit 16 Zeichen: IC-705 und IC-7110.</summary>
        public bool HasMemoryGroups { get { return IsIc705 || IsIc7110; } }
        /// <summary>Höchste Sendeleistung (IC-7300 und IC-7110: 100 W, IC-705: 10 W) – für die Leistung in Watt (14 0A, 15 11).</summary>
        public double MaxPowerWatts { get { return IsIc705 ? 10 : 100; } }
        /// <summary>
        /// Höchste Sendeleistung auf der Frequenz: IC-7110 KW/50 MHz 100 W, 70/144/430 MHz 50 W; sonst wie MaxPowerWatts.
        /// 14 0A und 15 11 sind Prozent der Höchstleistung des Bands. // ungeprüft am Gerät (IC-7110)
        /// </summary>
        public double MaxPowerWattsAt(long hz) { return IsIc7110 && hz >= 60000000 ? 50 : MaxPowerWatts; }
        /// <summary>
        /// Wert für „Abschwächer ein“ (11 xx): 20 dB; IC-7110 auf VHF/UHF nur 10 dB (CI-V Reference Guide: 10 = VHF/UHF, 20 = KW/50/70 MHz).
        /// </summary>
        public byte AttenuatorOn(long hz) { return IsIc7110 && hz >= 100000000 ? (byte)0x10 : (byte)0x20; }
        /// <summary>
        /// P.AMP1 ≈ 12 dB, P.AMP2 ≈ 20 dB: Angaben aus den Handbüchern von IC-7610/IC-7850; für IC-7300, IC-705 und IC-7110
        /// nennt Icom keine Werte. // ungeprüft am Gerät
        /// </summary>
        public override int AmpGainDb(int amp) { return amp == 1 ? 12 : amp == 2 ? 20 : 0; }
        /// <summary>Dämpfung = Wert des CI-V-Befehls 11 (BCD): 20 dB, IC-7110 auf VHF/UHF 10 dB.</summary>
        public override int AttDb(long hz) { return Bcd.FromBcd(new[] { AttenuatorOn(hz) }, 0, 1); }
        public override string PowerCommandText(bool on) { return on ? "CI-V 18 01" : "CI-V 18 00"; }
        public override bool PortMayVanish { get { return true; } }

        public override string Id { get { return id; } }
        public override RigProtocol Protocol { get { return RigProtocol.IcomCiv; } }

        /// <summary>
        /// Empfangsbereich: IC-7300 0,03–74,8 MHz; IC-705 und IC-7110 0,03–199,999999 MHz und 400–470 MHz.
        /// // ungeprüft am Gerät (Werte aus den technischen Daten, Länderversionen können abweichen)
        /// </summary>
        public override bool InRxRange(long hz)
        {
            if (IsIc705 || IsIc7110) return (hz >= 30000 && hz <= 199999999) || (hz >= 400000000 && hz <= 470000000);
            return hz >= 30000 && hz <= 74800000;
        }

        public override string OutOfRangeText { get { return L.F("Frequenz außerhalb des Bereichs des {0}: ", Name); } }
        public override List<LiveFunc> LiveFuncs { get { return funcs ?? (funcs = IcomLiveFuncs.Create((int)MaxPowerWatts)); } }
        public override IFilterTable Filters { get { return IcomFilters.Instance; } }
        public override string[] Bauds { get { return bauds; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop)
        {
            return new CivCatBridge(new SerialCivPort(port, baud, stop), this);
        }

        public override ICatTransport CreateSimulation() { return new CivCatBridge(new SimulatedCivRadio(Address, HasMemoryGroups ? 4 : 2, IsIc7110), this); }

        /// <summary>FM-N/AM-N gibt es als eigene Betriebsart nicht (Filter FIL1–3), C4FM gar nicht.</summary>
        public override char MapMode(char code)
        {
            if (code == 'B') return '4';
            if (code == 'D') return '5';
            if (code == 'E') return '\0';
            return code;
        }

        /// <summary>Die Brücke meldet als ID die CI-V-Adresse aus 19 00 (hex).</summary>
        public override bool IsExpectedId(string id) { return id == Address.ToString("X2"); }
        public override string ConnectedLog(string id)
        {
            return IsExpectedId(id) ? L.F("Verbunden über CI-V, Adresse {0}h ({1})", id, Name)
                                    : L.F("Verbunden über CI-V, Adresse {0}h – ACHTUNG: erwartet {1}h ({2})", id, Address.ToString("X2"), Name);
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.F("{0} verbunden", Name) : L.F("CI-V-Adresse {0}h", id); }
        public override string LiveText { get { return Name + " live  ·  "; } }
        public override string NoAnswerText
        {
            get { return L.F("Keine Antwort vom Funkgerät. COM-Port, Baudrate (CI-V USB Baud Rate), CI-V-Adresse ({0}h) und USB-Kabel prüfen.", Address.ToString("X2")); }
        }
        /// <summary>Sicherung als Datei über IcomBackup (1A 00/1A 05); die Tabellen „Speicher“/„Menüs“ bleiben FT-991A.</summary>
        public override bool SupportsBackup { get { return true; } }
        public override IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel)
        {
            var b = transport as CivCatBridge;
            return b != null ? new IcomBackup(b, this, log, cancel) : null;
        }
    }

    /// <summary>Bandbreiten des FT-991A (SH0nn laut CAT Operation Reference Manual) – unverändert aus FilterWidth übernommen.</summary>
    public sealed class Ft991aFilters : IFilterTable
    {
        // Index → Hz, 0 = nicht vorhanden; Index 0 = Grundeinstellung
        private static readonly int[] SsbNarrow = { 1500, 200, 400, 600, 850, 1100, 1350, 1500, 1650, 1800 };
        private static readonly int[] SsbWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200 };
        private static readonly int[] CwNarrow = { 500, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] CwWide = { 2400, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        private static readonly int[] DataNarrow = { 300, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500 };
        private static readonly int[] DataWide = { 500, 0, 0, 0, 0, 0, 0, 0, 0, 0, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };

        public bool UsesNarrow { get { return true; } }
        public bool HasDefault { get { return true; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': return "SSB";
                case '3': case '7': return "CW";
                case '6': case '9': case '8': case 'C': return "DATA";
                default: return null;
            }
        }

        private int[] Table(char mode, bool narrow)
        {
            switch (Group(mode))
            {
                case "SSB": return narrow ? SsbNarrow : SsbWide;
                case "CW": return narrow ? CwNarrow : CwWide;
                case "DATA": return narrow ? DataNarrow : DataWide;
                default: return null;
            }
        }

        public int Hz(char mode, bool narrow, int index)
        {
            var t = Table(mode, narrow);
            return t != null && index >= 0 && index < t.Length && t[index] > 0 ? t[index] : -1;
        }

        public int[] Steps(char mode, bool narrow)
        {
            var t = Table(mode, narrow);
            if (t == null) return new int[0];
            return Enumerable.Range(1, t.Length - 1).Where(i => t[i] > 0).OrderBy(i => t[i]).ToArray();
        }
    }

    /// <summary>
    /// ZF-Filterbreite Icom (CI-V 1A 03): SSB/CW/Daten 00–40 = 50–500 Hz in 50-Hz-Schritten, dann 600–3600 Hz in 100-Hz-Schritten;
    /// RTTY 00–31 = 50–2700 Hz; AM 00–49 = 200 Hz–10 kHz in 200-Hz-Schritten. FM: fest (FIL1–3 über die Funktion „FIL“).
    /// // ungeprüft am Gerät
    /// </summary>
    public sealed class IcomFilters : IFilterTable
    {
        public static readonly IcomFilters Instance = new IcomFilters();

        public bool UsesNarrow { get { return false; } }
        public bool HasDefault { get { return false; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': case '8': case 'C': return "SSB";
                case '3': case '7': return "CW";
                case '6': case '9': return "RTTY";
                case '5': return "AM";
                default: return null;
            }
        }

        public static int MaxIndex(string group) { return group == "RTTY" ? 31 : group == "AM" ? 49 : group != null ? 40 : -1; }

        public int Hz(char mode, bool narrow, int index)
        {
            string g = Group(mode);
            int max = MaxIndex(g);
            if (index < 0 || index > max) return -1;
            if (g == "AM") return (index + 1) * 200;
            return index <= 9 ? (index + 1) * 50 : 600 + (index - 10) * 100;
        }

        public int[] Steps(char mode, bool narrow)
        {
            int max = MaxIndex(Group(mode));
            return max < 0 ? new int[0] : Enumerable.Range(0, max + 1).ToArray();
        }
    }

    /// <summary>Funktionen der Empfängerleiste für Icom (Zwischensprache; Übersetzung in CivCatBridge).</summary>
    public static class IcomLiveFuncs
    {
        private static string Pct(int v) { return (int)Math.Round(v * 100.0 / 255) + " %"; }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = 0, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        private static string[][] OnOff(string off, string on) { return new[] { new[] { off, "OFF" }, new[] { on, "ON" } }; }

        public static List<LiveFunc> Create(int maxWatts)
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm, tx = LiveFuncs.GSend;
            return new List<LiveFunc>
            {
                new LiveFunc { Group = tx, Key = "PWR", Label = "RF PWR", Hint = L.T("Sendeleistung"), ReadCmd = "PC", Prefix = "PC", Kind = LiveKind.Level,
                    Min = 1, Max = maxWatts, Digits = 3, Format = v => v + " W", SimDefault = (maxWatts / 2).ToString("000", CultureInfo.InvariantCulture) },
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 255, 3, Pct, 80),
                Level(rx, "RFG", "RF GAIN", "HF-Verstärkung", "RG0", 255, 3, Pct, 255),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", new[] { new[] { "1", "FAST" }, new[] { "2", "MID" }, new[] { "3", "SLOW" } }, "2"),
                Choice(rx, "DNR", "NR", "Rauschminderung", "NR0", OnOff("0", "1"), "0"),
                Level(rx, "DNRL", "NR-Stufe", "Stufe der Rauschminderung", "RL0", 255, 3, Pct, 128),
                Choice(rx, "DNF", "ANF", "Auto-Notch", "BC0", OnOff("0", "1"), "0"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", OnOff("0", "1"), "0"),
                Level(rx, "NBL", "NB-Stufe", "Stufe des Störaustasters", "NL0", 255, 3, Pct, 128),
                Choice(rx, "NOTCH", "NOTCH", "manueller Notch", "BP00", OnOff("000", "001"), "000"),
                Choice(rx, "FIL", "FIL", "Filter 1–3 der Betriebsart", "FL0", new[] { new[] { "1", "FIL1" }, new[] { "2", "FIL2" }, new[] { "3", "FIL3" } }, "1"),
                new LiveFunc { Group = rx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                    Min = 0, Max = 49, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "34" },
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "IF SHIFT", Hint = L.T("Filter verschieben (PBT)"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 25, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                Choice(rx, "AMP", "P.AMP", "Vorverstärker", "PA0", new[] { new[] { "0", "OFF" }, new[] { "1", "AMP1" }, new[] { "2", "AMP2" } }, "1"),
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", OnOff("0", "1"), "0"),
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 255, 3, Pct, 0),
                new LiveFunc { Group = fm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – im Programm gesperrt"), Kind = LiveKind.Fixed },
            };
        }
    }
    /// <summary>
    /// Kenwood TS-590S über CAT (USB oder COM). Befehle nach der „PC Control Command Reference for the TS-590S“ (2010);
    /// was am Gerät noch nicht geprüft ist, steht in KenwoodCatBridge/KenwoodBackup mit „// ungeprüft am Gerät“.
    /// Nicht für den TS-590SG (andere ID 023 und andere Menünummern).
    /// </summary>
    public sealed class KenwoodProfile : RigProfile
    {
        private static readonly string[] bauds = { "4800", "9600", "19200", "38400", "57600", "115200" };
        private List<LiveFunc> funcs;

        /// <summary>Geräte-ID aus „ID;“: 021 = TS-590S.</summary>
        public const string Ts590sId = "021";
        /// <summary>Höchste Sendeleistung 100 W (AM 25 W).</summary>
        public double MaxPowerWatts { get { return 100; } }

        /// <summary>Vorverstärker ein: rund 12 dB. // ungeprüft am Gerät (Kenwood nennt keinen Wert in der Befehlsreferenz)</summary>
        public override int AmpGainDb(int amp) { return amp == 1 ? 12 : 0; }
        /// <summary>Abschwächer 12 dB (Werkszustand laut In-Depth Manual; per Steckbrücke auf 20 dB änderbar).</summary>
        public override int AttDb(long hz) { return 12; }
        public override string AmpMark(int amp) { return amp == 1 ? "PRE" : ""; }
        public override bool PortMayVanish { get { return true; } }

        public override string Id { get { return "TS-590S"; } }
        public override RigProtocol Protocol { get { return RigProtocol.KenwoodCat; } }

        /// <summary>Empfangsbereich 0,13–30 MHz und 50–54 MHz. // ungeprüft am Gerät (Länderversionen können abweichen)</summary>
        public override bool InRxRange(long hz)
        {
            return (hz >= 130000 && hz <= 30000000) || (hz >= 50000000 && hz <= 54000000);
        }

        public override string OutOfRangeText { get { return L.F("Frequenz außerhalb des Bereichs des {0}: ", Name); } }
        public override List<LiveFunc> LiveFuncs { get { return funcs ?? (funcs = KenwoodLiveFuncs.Create()); } }
        public override IFilterTable Filters { get { return KenwoodFilters.Instance; } }
        public override string[] Bauds { get { return bauds; } }

        public override ICatTransport OpenSerial(string port, int baud, StopBits stop)
        {
            return new KenwoodCatBridge(new SerialKenwoodPort(port, baud, stop), this);
        }

        public override ICatTransport CreateSimulation() { return new KenwoodCatBridge(new SimulatedKenwoodRadio(), this); }

        /// <summary>FM-N und AM-N gibt es nicht als Betriebsart, C4FM gar nicht.</summary>
        public override char MapMode(char code)
        {
            if (code == 'B') return '4';
            if (code == 'D') return '5';
            if (code == 'E') return '\0';
            return code;
        }

        public override bool IsExpectedId(string id) { return id == Ts590sId; }
        public override string ConnectedLog(string id)
        {
            return IsExpectedId(id) ? L.F("Verbunden, Geräte-ID {0} ({1})", id, Name)
                                    : L.F("Verbunden, Geräte-ID {0} – ACHTUNG: kein {1} (erwartet {2})", id, Name, Ts590sId);
        }
        public override string ConnectedText(string id) { return IsExpectedId(id) ? L.F("{0} verbunden", Name) : L.T("Gerät-ID ") + id; }
        public override string LiveText { get { return Name + " live  ·  "; } }
        public override string NoAnswerText
        {
            get { return L.T("Keine Antwort vom Funkgerät. COM-Port, Baudrate (Menü 061 COM bzw. 062 USB) und Kabel prüfen."); }
        }
        /// <summary>Sicherung als Datei über KenwoodBackup (MR/MW, EX); die Tabellen „Speicher“/„Menüs“ bleiben FT-991A.</summary>
        public override bool SupportsBackup { get { return true; } }
        public override IRigBackup CreateBackup(ICatTransport transport, Action<string> log, Func<bool> cancel)
        {
            var b = transport as KenwoodCatBridge;
            return b != null ? new KenwoodBackup(b, this, log, cancel) : null;
        }
    }

    /// <summary>
    /// Bandbreiten TS-590S (Befehlsreferenz SH/SL, FW). Index der Zwischensprache (SH0nn):
    /// SSB/FM/FM-DATA: Hochpass-Grenze SH 00–13 = 1000–5000 Hz; SSB-DATA: Breite SH 00–13 = 50–2500 Hz;
    /// AM: SH 00–03 = 2500–5000 Hz; CW: DSP-Bandbreite FW 50–2500 Hz (14 Stufen); FSK: FW 250/500/1000/1500 Hz.
    /// </summary>
    public sealed class KenwoodFilters : IFilterTable
    {
        public static readonly KenwoodFilters Instance = new KenwoodFilters();

        private static readonly int[] SsbHigh = { 1000, 1200, 1400, 1600, 1800, 2000, 2200, 2400, 2600, 2800, 3000, 3400, 4000, 5000 };
        private static readonly int[] DataWidth = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 };
        private static readonly int[] AmHigh = { 2500, 3000, 4000, 5000 };
        private static readonly int[] CwFw = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 };
        private static readonly int[] FskFw = { 250, 500, 1000, 1500 };
        private static readonly int[] SsbLow = { 0, 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 1000 };
        private static readonly int[] AmLow = { 0, 100, 200, 300 };
        private static readonly int[] DataShift = { 1000, 1100, 1200, 1300, 1400, 1500, 1600, 1700, 1800, 1900, 2000, 2100, 2210 };

        /// <summary>Bezug für „Filter verschieben“: SSB-DATA Mitte 1500 Hz, CW 800 Hz (Mithörton ab Werk). // ungeprüft am Gerät</summary>
        public const int DataShiftCenter = 1500, CwShiftCenter = 800;

        public bool UsesNarrow { get { return false; } }
        public bool HasDefault { get { return false; } }

        public string Group(char mode)
        {
            switch (mode)
            {
                case '1': case '2': case '4': case 'A': case 'B': return "SSB";
                case '8': case 'C': return "DATA";
                case '5': case 'D': return "AM";
                case '3': case '7': return "CW";
                case '6': case '9': return "FSK";
                default: return null;
            }
        }

        private int[] Table(char mode)
        {
            switch (Group(mode))
            {
                case "SSB": return SsbHigh;
                case "DATA": return DataWidth;
                case "AM": return AmHigh;
                case "CW": return CwFw;
                case "FSK": return FskFw;
                default: return null;
            }
        }

        public int Hz(char mode, bool narrow, int index)
        {
            var t = Table(mode);
            return t != null && index >= 0 && index < t.Length ? t[index] : -1;
        }

        public int[] Steps(char mode, bool narrow)
        {
            var t = Table(mode);
            return t == null ? new int[0] : Enumerable.Range(0, t.Length).ToArray();
        }

        /// <summary>Index zu einer Bandbreite in Hz (FW-Antwort); nicht in der Tabelle: nächstkleinere Stufe.</summary>
        public int IndexOfHz(char mode, int hz)
        {
            var t = Table(mode);
            if (t == null || hz < 0) return -1;
            int idx = 0;
            for (int i = 0; i < t.Length; i++) if (t[i] <= hz) idx = i;
            return idx;
        }

        /// <summary>Untere Grenzfrequenz SL in Hz; -1 = gibt es in dieser Betriebsart nicht.</summary>
        public static int LowCutHz(char mode, int index)
        {
            string g = Instance.Group(mode);
            var t = g == "SSB" ? SsbLow : g == "AM" ? AmLow : null;
            return t != null && index >= 0 && index < t.Length ? t[index] : -1;
        }

        public static int LowCutMax(char mode) { string g = Instance.Group(mode); return g == "SSB" ? SsbLow.Length - 1 : g == "AM" ? AmLow.Length - 1 : -1; }

        public static int DataShiftHz(int index) { return index >= 0 && index < DataShift.Length ? DataShift[index] : -1; }

        /// <summary>Nächste Stufe zur gewünschten Mitte (SSB-DATA).</summary>
        public static int DataShiftIndex(int hz)
        {
            int best = 0;
            for (int i = 1; i < DataShift.Length; i++) if (Math.Abs(DataShift[i] - hz) < Math.Abs(DataShift[best] - hz)) best = i;
            return best;
        }
    }

    /// <summary>Funktionen der Empfängerleiste für den TS-590S (Zwischensprache; Übersetzung in KenwoodCatBridge).</summary>
    public static class KenwoodLiveFuncs
    {
        private static string Pct(int v) { return (int)Math.Round(v * 100.0 / 255) + " %"; }

        private static LiveFunc Level(string group, string key, string label, string hint, string cmd, int min, int max, int digits, Func<int, string> fmt, int sim)
        {
            return new LiveFunc
            {
                Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Level,
                Min = min, Max = max, Digits = digits, Format = fmt, SimDefault = sim.ToString(new string('0', digits), CultureInfo.InvariantCulture)
            };
        }

        private static LiveFunc Choice(string group, string key, string label, string hint, string cmd, string[][] opts, string sim)
        {
            return new LiveFunc { Group = group, Key = key, Label = L.T(label), Hint = L.T(hint), ReadCmd = cmd, Prefix = cmd, Kind = LiveKind.Choice, Options = opts, SimDefault = sim };
        }

        private static string[][] Opts(params string[] pairs)
        {
            var r = new string[pairs.Length / 2][];
            for (int i = 0; i < r.Length; i++) r[i] = new[] { pairs[2 * i], pairs[2 * i + 1] };
            return r;
        }

        /// <summary>Text der unteren Grenzfrequenz in der aktuellen Betriebsart.</summary>
        private static string LowCutText(int index)
        {
            int hz = KenwoodFilters.LowCutHz(FilterWidth.Mode, index);
            return hz >= 0 ? hz + " Hz" : index.ToString(CultureInfo.InvariantCulture);
        }

        public static List<LiveFunc> Create()
        {
            string rx = LiveFuncs.GRx, fm = LiveFuncs.GFm, tx = LiveFuncs.GSend;
            return new List<LiveFunc>
            {
                Level(tx, "PWR", "RF PWR", "Sendeleistung", "PC", 5, 100, 3, v => v + " W", 50),
                Level(rx, "AF", "AF GAIN", "Lautstärke", "AG0", 0, 255, 3, Pct, 80),
                Level(rx, "RFG", "RF GAIN", "HF-Verstärkung", "RG0", 0, 255, 3, Pct, 255),
                Choice(rx, "AGC", "AGC", "Regelzeit", "GT0", Opts("0", "OFF", "1", "SLOW", "2", "FAST"), "2"),
                Choice(rx, "DNR", "NR", "Rauschminderung", "NR0", Opts("0", "OFF", "1", "NR1", "2", "NR2"), "0"),
                Level(rx, "DNRL", "NR-Stufe", "Stufe der Rauschminderung", "RL0", 0, 10, 2, null, 5),
                Choice(rx, "DNF", "BC", "Beat Cancel (Störträger unterdrücken)", "BC0", Opts("0", "OFF", "1", "BC1", "2", "BC2"), "0"),
                Choice(rx, "NB", "NB", "Störaustaster", "NB0", Opts("0", "OFF", "1", "NB1", "2", "NB2"), "0"),
                Level(rx, "NBL", "NB-Stufe", "Stufe des Störaustasters", "NL0", 1, 10, 3, null, 5),
                Choice(rx, "NOTCH", "NOTCH", "Notch-Filter", "NT0", Opts("0", "OFF", "1", "AUTO", "2", "MAN"), "0"),
                Level(rx, "NOTCHF", "NOTCH F", "Frequenz des manuellen Notch", "BP0", 0, 127, 3, null, 64),
                Choice(rx, "FIL", "FIL", "ZF-Filter A/B", "FL0", Opts("1", "A", "2", "B"), "1"),
                new LiveFunc { Group = rx, Key = "WIDTH", Label = "WIDTH", Hint = L.T("Bandbreite"), ReadCmd = "SH0", Prefix = "SH0", Kind = LiveKind.Level,
                    Min = 0, Max = 13, Digits = 2, Format = FilterWidth.Text, Clamp = FilterWidth.Clamp, SimDefault = "07" },
                Level(rx, "LOCUT", "LO CUT", "Untere Grenzfrequenz (SSB/AM/FM)", "SL0", 0, 11, 2, LowCutText, 3),
                new LiveFunc { Group = rx, Key = "SHIFT", Label = "SHIFT", Hint = L.T("Filter verschieben (CW, SSB-DATA)"), ReadCmd = "IS0", Prefix = "IS0", Kind = LiveKind.Level,
                    Min = -1200, Max = 1200, Digits = 4, Step = 50, Signed = true, Format = v => (v > 0 ? "+" : "") + v + " Hz", SimDefault = "+0000" },
                Choice(rx, "AMP", "P.AMP", "Vorverstärker", "PA0", Opts("0", "OFF", "1", "ON"), "0"),
                Choice(rx, "ATT", "ATT", "Abschwächer", "RA0", Opts("0", "OFF", "1", "ON"), "0"),
                Level(fm, "SQL", "SQL", "Rauschsperre", "SQ0", 0, 255, 3, Pct, 0),
                new LiveFunc { Group = fm, Key = "MOX", Label = "MOX", Hint = L.T("Senden – im Programm gesperrt"), Kind = LiveKind.Fixed },
            };
        }
    }
}
