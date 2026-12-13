// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ft991aBackup.Digital;

internal sealed record AudioInputDevice(uint Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed class DigitalAudioInput : IDisposable
{
    internal const int DefaultSampleRate = 44100;
    internal const int AlternateSampleRate = 48000;
    private const uint UnsupportedFormat = 32; // WAVERR_BADFORMAT
    private const int SamplesPerBuffer = 1024;
    private const uint CallbackEvent = 0x00050000;
    private const uint BufferDone = 1;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();

    private readonly AutoResetEvent signal = new(false);
    private readonly List<IntPtr> buffers = [];
    private IntPtr handle;
    private int nextBuffer;

    public static AudioInputDevice[] ListDevices()
    {
        var devices = new List<AudioInputDevice>();
        for (uint id = 0, count = waveInGetNumDevs(); id < count; id++)
        {
            if (waveInGetDevCapsW((nuint)id, out var caps, (uint)Marshal.SizeOf<WaveInCaps>()) == 0)
                devices.Add(new AudioInputDevice(id, caps.Name));
        }
        return devices.ToArray();
    }

    public int Start(uint device)
    {
        int sampleRate = DefaultSampleRate;
        uint result = Open(device, sampleRate);
        if (result == UnsupportedFormat)
        {
            sampleRate = AlternateSampleRate;
            result = Open(device, sampleRate);
        }
        Check(result, L.T("Audioeingang konnte nicht geöffnet werden"));
        for (int i = 0; i < 16; i++) AddBuffer();
        Check(waveInStart(handle), L.T("Audioaufnahme konnte nicht gestartet werden"));
        return sampleRate;
    }

    private uint Open(uint device, int sampleRate)
    {
        var format = new WaveFormat
        {
            Format = 1, Channels = 1, SamplesPerSecond = (uint)sampleRate,
            BytesPerSecond = (uint)sampleRate * sizeof(short), BlockAlign = sizeof(short), BitsPerSample = 16
        };
        uint result = waveInOpen(out var input, device, ref format, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
        if (result == 0) handle = input;
        return result;
    }

    private void AddBuffer()
    {
        var data = Marshal.AllocHGlobal(SamplesPerBuffer * sizeof(short));
        var pointer = Marshal.AllocHGlobal((int)HeaderSize);
        Marshal.StructureToPtr(new WaveHeader { Data = data, BufferLength = SamplesPerBuffer * sizeof(short) }, pointer, false);
        var result = waveInPrepareHeader(handle, pointer, HeaderSize);
        if (result != 0)
        {
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(pointer);
            Check(result, L.T("Audiopuffer konnte nicht vorbereitet werden"));
        }
        buffers.Add(pointer);
        Check(waveInAddBuffer(handle, pointer, HeaderSize), L.T("Audiopuffer konnte nicht eingereiht werden"));
    }

    public void Read(CancellationToken token, Action<short[]> onSamples)
    {
        WaitHandle[] wait = [token.WaitHandle, signal];
        while (!token.IsCancellationRequested)
        {
            var pointer = buffers[nextBuffer];
            var header = Marshal.PtrToStructure<WaveHeader>(pointer);
            if ((header.Flags & BufferDone) == 0)
            {
                if (WaitHandle.WaitAny(wait, 5000) == WaitHandle.WaitTimeout)
                    throw new InvalidOperationException("Der Audioeingang liefert keine Daten mehr.");
                continue;
            }

            var samples = new short[Math.Min(SamplesPerBuffer, (int)header.RecordedBytes / sizeof(short))];
            if (samples.Length > 0) Marshal.Copy(header.Data, samples, 0, samples.Length);
            Check(waveInAddBuffer(handle, pointer, HeaderSize), L.T("Audioeingang wurde unterbrochen"));
            nextBuffer = (nextBuffer + 1) % buffers.Count;
            if (samples.Length > 0) onSamples(samples);
        }
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero)
        {
            waveInReset(handle);
            foreach (var pointer in buffers) waveInUnprepareHeader(handle, pointer, HeaderSize);
            waveInClose(handle);
            handle = IntPtr.Zero;
        }
        foreach (var pointer in buffers)
        {
            Marshal.FreeHGlobal(Marshal.PtrToStructure<WaveHeader>(pointer).Data);
            Marshal.FreeHGlobal(pointer);
        }
        buffers.Clear();
        signal.Dispose();
    }

    private static void Check(uint result, string operation)
    {
        if (result != 0) throw new InvalidOperationException(L.F("{0} (Windows-Audiofehler {1}).", operation, result));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public ushort ManufacturerId, ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Format, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength, RecordedBytes;
        public nuint User;
        public uint Flags, Loops;
        public IntPtr Next;
        public nuint Reserved;
    }

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint waveInGetDevCapsW(nuint device, out WaveInCaps caps, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInOpen(out IntPtr handle, uint device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr handle);
}

