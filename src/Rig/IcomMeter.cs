using System;

namespace Ft991aBackup
{
    /// <summary>
    /// Icom-Messwerte (CI-V 15 xx, 0000–0255) in die Skala umrechnen, mit der das Programm arbeitet (FT-991A-Rohwerte, MeterCal).
    /// Eckwerte laut IC-7300 Full Manual / IC-705 CI-V Reference Guide:
    /// S-Meter 0000 = S0, 0120 = S9, 0241 = S9+60 dB; Po 0143 = 50 %, 0213 = 100 %; SWR 0048 = 1,5, 0080 = 2,0, 0120 = 3,0; ALC 0120 = Maximum.
    /// </summary>
    public static class IcomMeter
    {
        private static double Lin(double raw, double[,] t)
        {
            int n = t.GetLength(0);
            if (raw <= t[0, 0]) return t[0, 1];
            for (int i = 1; i < n; i++)
                if (raw <= t[i, 0]) return t[i - 1, 1] + (t[i, 1] - t[i - 1, 1]) * (raw - t[i - 1, 0]) / (t[i, 0] - t[i - 1, 0]);
            // über dem letzten Eckwert mit der Steigung des letzten Abschnitts weiter
            return t[n - 1, 1] + (t[n - 1, 1] - t[n - 2, 1]) * (raw - t[n - 1, 0]) / (t[n - 1, 0] - t[n - 2, 0]);
        }

        private static readonly double[,] S = { { 0, -54 }, { 120, 0 }, { 241, 60 } };
        private static readonly double[,] Po = { { 0, 0 }, { 143, 50 }, { 213, 100 } };
        private static readonly double[,] Swr = { { 0, 1.0 }, { 48, 1.5 }, { 80, 2.0 }, { 120, 3.0 } };

        /// <summary>dB relativ zu S9.</summary>
        public static double SDb(int raw) { return Math.Min(60, Lin(raw, S)); }
        /// <summary>Sendeleistung in Prozent der Höchstleistung.</summary>
        public static double PoPercent(int raw) { return Math.Max(0, Lin(raw, Po)); }
        public static double SwrValue(int raw) { return Lin(raw, Swr); }

        /// <summary>S-Meter: Icom-Rohwert → Rohwert der Programmskala (S9 = 130).</summary>
        public static int SRaw(int raw) { return MeterCal.RawFromSDb(SDb(raw)); }
        /// <summary>Po: Icom-Rohwert → Rohwert der Programmskala, über die Höchstleistung des Geräts in Watt.</summary>
        public static int PoRaw(int raw, double maxWatts) { return raw <= 0 ? 0 : MeterCal.RawFromWatts(PoPercent(raw) / 100.0 * maxWatts); }
        public static int SwrRaw(int raw) { return MeterCal.RawFromSwr(SwrValue(raw)); }
        /// <summary>ALC: Icom 0000–0120 = Bereich → 0–255. // ungeprüft am Gerät</summary>
        public static int AlcRaw(int raw) { return Math.Min(255, (int)Math.Round(raw * 255.0 / 120)); }
    }
}
