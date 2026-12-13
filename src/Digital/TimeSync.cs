// Zeitabgleich für WSPR, FT8 und FT4: Abfrage eines Zeitservers (SNTP) und programminterne Korrektur.
// Die Windows-Uhr wird nicht verstellt (dafür wären Administratorrechte nötig); die Decoder nutzen TimeSync.UtcNow.
#nullable enable
using System;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

internal static class TimeSync
{
    /// <summary>Zeitserver in dieser Reihenfolge: PTB Braunschweig, dann der weltweite Pool.</summary>
    internal static readonly string[] Servers = ["ptbtime1.ptb.de", "ptbtime2.ptb.de", "pool.ntp.org"];

    /// <summary>Ab dieser Abweichung (Sekunden) erscheint ein Hinweis.</summary>
    internal const double Tolerance = 0.5;

    private static long _correctionTicks;

    /// <summary>Programminterne Korrektur der PC-Uhr in Sekunden (0 = PC-Uhr unverändert).</summary>
    internal static double CorrectionSeconds => TimeSpan.FromTicks(Interlocked.Read(ref _correctionTicks)).TotalSeconds;

    /// <summary>Korrigierte UTC-Zeit für alle zeitkritischen Decoder.</summary>
    internal static DateTimeOffset UtcNow => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref _correctionTicks));

    internal static void SetCorrection(double seconds) => Interlocked.Exchange(ref _correctionTicks, TimeSpan.FromSeconds(seconds).Ticks);

    /// <summary>Letzte Messung: Zeitserver minus PC-Uhr in Sekunden (positiv = PC-Uhr geht nach).</summary>
    internal static double? LastOffset { get; private set; }
    internal static DateTime LastCheckUtc { get; private set; } = DateTime.MinValue;

    /// <summary>Abweichung der korrigierten Programmzeit von der Serverzeit; null ohne Messung.</summary>
    internal static double? RemainingError => LastOffset is { } offset ? offset - CorrectionSeconds : null;

    /// <summary>Fragt nacheinander die Zeitserver ab (je 2 s Zeitlimit). null, wenn keiner antwortet.</summary>
    internal static async Task<double?> MeasureAsync(CancellationToken cancel = default)
    {
        foreach (var server in Servers)
        {
            try
            {
                using var udp = new UdpClient();
                udp.Connect(server, 123);
                var request = new byte[48];
                request[0] = 0x1B; // LI 0, Version 3, Mode 3 (Client)
                var t1 = DateTime.UtcNow;
                await udp.SendAsync(request, cancel);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(2000);
                var reply = await udp.ReceiveAsync(timeout.Token);
                var t4 = DateTime.UtcNow;
                if (OffsetFromReply(reply.Buffer, t1, t4) is { } offset)
                {
                    LastOffset = offset;
                    LastCheckUtc = DateTime.UtcNow;
                    return offset;
                }
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
            {
                if (cancel.IsCancellationRequested) return null;
            }
        }
        return null;
    }

    /// <summary>SNTP-Auswertung: ((t2 − t1) + (t3 − t4)) / 2. null bei ungültiger Antwort.</summary>
    internal static double? OffsetFromReply(byte[] reply, DateTime t1, DateTime t4)
    {
        if (reply.Length < 48 || (reply[0] & 0x07) is not (4 or 5) || reply[1] == 0) return null; // Mode Server/Broadcast, Stratum > 0
        var t2 = NtpTime(reply, 32);
        var t3 = NtpTime(reply, 40);
        return ((t2 - t1).TotalSeconds + (t3 - t4).TotalSeconds) / 2;
    }

    private static DateTime NtpTime(byte[] b, int index)
    {
        ulong seconds = (uint)(b[index] << 24 | b[index + 1] << 16 | b[index + 2] << 8 | b[index + 3]);
        ulong fraction = (uint)(b[index + 4] << 24 | b[index + 5] << 16 | b[index + 6] << 8 | b[index + 7]);
        // NTP-Ära 1 beginnt 2036: kleine Sekundenwerte gehören dorthin
        if (seconds < 0x80000000) seconds += 0x100000000;
        return new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks((long)(seconds * TimeSpan.TicksPerSecond + fraction * TimeSpan.TicksPerSecond / 0x100000000));
    }

    /// <summary>Für den Selbsttest: NTP-Antwort mit Empfangs-/Sendezeit des Servers.</summary>
    internal static byte[] TestReply(DateTime serverTime)
    {
        var reply = new byte[48];
        reply[0] = 0x1C; // Mode 4 (Server)
        reply[1] = 1;
        var span = serverTime - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var seconds = (ulong)(span.Ticks / TimeSpan.TicksPerSecond) & 0xFFFFFFFF;
        var fraction = (ulong)(span.Ticks % TimeSpan.TicksPerSecond) * 0x100000000 / TimeSpan.TicksPerSecond;
        foreach (var index in new[] { 32, 40 })
            for (var i = 0; i < 4; i++)
            {
                reply[index + i] = (byte)(seconds >> (24 - 8 * i));
                reply[index + 4 + i] = (byte)(fraction >> (24 - 8 * i));
            }
        return reply;
    }
}
