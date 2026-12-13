#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Ft991aBackup.Digital;

/// <summary>Shares one receive-only waveIn stream per input device.</summary>
internal sealed class SharedAudioInput
{
    private static readonly SharedAudioInput Instance = new(CaptureDevice);
    private readonly object gate = new();
    private readonly Dictionary<uint, Capture> captures = [];
    private readonly Action<AudioInputDevice, CancellationToken, Action<int>, Action<short[]>> captureAudio;

    internal SharedAudioInput(Action<AudioInputDevice, CancellationToken, Action<int>, Action<short[]>> captureAudio)
    {
        this.captureAudio = captureAudio;
    }

    /// <summary>Calls both callbacks on the calling thread. Sample blocks are read-only.</summary>
    internal static void Read(AudioInputDevice device, CancellationToken token, Action<int> onStarted, Action<short[]> onSamples)
        => Instance.ReadFromDevice(device, token, onStarted, onSamples);

    internal void ReadFromDevice(AudioInputDevice device, CancellationToken token, Action<int> onStarted, Action<short[]> onSamples)
    {
        try
        {
            var (capture, blocks) = Subscribe(device, token);
            try
            {
                onStarted(capture.SampleRate.Task.WaitAsync(token).GetAwaiter().GetResult());
                while (blocks.Reader.WaitToReadAsync(token).AsTask().GetAwaiter().GetResult())
                {
                    token.ThrowIfCancellationRequested();
                    if (blocks.Reader.TryRead(out var samples)) onSamples(samples);
                }
            }
            finally
            {
                lock (gate)
                {
                    if (capture.Readers.Remove(blocks) && capture.Readers.Count == 0) capture.Stop.Cancel();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private (Capture, Channel<short[]>) Subscribe(AudioInputDevice device, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Task closing;
            lock (gate)
            {
                if (!captures.TryGetValue(device.Id, out var capture))
                {
                    capture = new Capture();
                    captures.Add(device.Id, capture);
                    var newCapture = capture;
                    _ = Task.Factory.StartNew(() => Run(device, newCapture), CancellationToken.None,
                        TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }

                if (!capture.Stop.IsCancellationRequested)
                {
                    var blocks = Channel.CreateBounded<short[]>(64);
                    capture.Readers.Add(blocks);
                    return (capture, blocks);
                }

                // Do not reopen an input until the previous waveIn handle has closed.
                closing = capture.Closed.Task;
            }
            closing.WaitAsync(token).GetAwaiter().GetResult();
        }
    }

    private void Run(AudioInputDevice device, Capture capture)
    {
        Exception? failure = null;
        try
        {
            capture.Stop.Token.ThrowIfCancellationRequested();
            captureAudio(device, capture.Stop.Token, rate => capture.SampleRate.TrySetResult(rate), samples =>
            {
                // A slow consumer must not stall waveIn or the other consumers.
                lock (gate)
                {
                    foreach (var blocks in capture.Readers)
                    {
                        if (!blocks.Writer.TryWrite(samples))
                            blocks.Writer.TryComplete(new InvalidOperationException(L.T("Audioeingang wurde unterbrochen")));
                    }
                }
            });
        }
        catch (OperationCanceledException) when (capture.Stop.IsCancellationRequested) { }
        catch (Exception ex) { failure = ex; }
        finally
        {
            lock (gate)
            {
                if (failure is not null) capture.SampleRate.TrySetException(failure);
                else capture.SampleRate.TrySetCanceled();
                foreach (var blocks in capture.Readers) blocks.Writer.TryComplete(failure);
                capture.Readers.Clear();
                captures.Remove(device.Id);
                capture.Stop.Dispose();
                capture.Closed.SetResult();
            }
        }
    }

    private static void CaptureDevice(AudioInputDevice device, CancellationToken token, Action<int> onStarted, Action<short[]> onSamples)
    {
        using var audio = new DigitalAudioInput();
        onStarted(audio.Start(device.Id));
        audio.Read(token, onSamples);
    }

    private sealed class Capture
    {
        internal readonly CancellationTokenSource Stop = new();
        internal readonly TaskCompletionSource<int> SampleRate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<Channel<short[]>> Readers = [];
    }
}
