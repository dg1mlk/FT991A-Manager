// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
namespace Ft991aBackup.Digital;

// Streaming AFSK demodulator. Tone decisions are made several times per bit;
// each Baudot character is then synchronized from its own start transition.
internal sealed class RttyDecoder
{
    private readonly int _sampleRate;
    private readonly double _samplesPerBit;
    private readonly double _samplesPerDecision;
    private readonly double _markCoefficient;
    private readonly double _spaceCoefficient;
    private readonly bool _reverse;
    private readonly short[] _toneWindow;
    private readonly short[] _orderedWindow;
    private int _windowPosition;
    private int _windowCount;
    private long _sampleCount;
    private double _nextDecision;
    private double _smoothedDiscriminator;
    private bool _bit = true;
    private double _highSamples;
    private int _frameState;
    private double _nextBitCenter;
    private int _dataBit;
    private int _character;

    public event Action<int>? CodeDecoded;

    public RttyDecoder(int sampleRate, double mark, double shift, double baud, bool reverse)
    {
        _sampleRate = sampleRate;
        _samplesPerBit = sampleRate / Math.Max(1, baud);
        _samplesPerDecision = Math.Max(1, sampleRate / 1000.0);
        _markCoefficient = 2 * Math.Cos(2 * Math.PI * mark / sampleRate);
        _spaceCoefficient = 2 * Math.Cos(2 * Math.PI * (mark - shift) / sampleRate);
        _reverse = reverse;
        // A sub-bit window rejects the other tone without averaging across a
        // whole symbol, unlike the former arbitrary 20 ms Goertzel blocks.
        var windowLength = Math.Max(32, (int)Math.Round(_samplesPerBit * .45));
        _toneWindow = new short[windowLength];
        _orderedWindow = new short[windowLength];
        _nextDecision = windowLength;
    }

    public void Process(short[] samples)
    {
        foreach (var sample in samples)
        {
            _toneWindow[_windowPosition] = sample;
            _windowPosition = (_windowPosition + 1) % _toneWindow.Length;
            if (_windowCount < _toneWindow.Length) _windowCount++;
            _sampleCount++;
            if (_windowCount < _toneWindow.Length || _sampleCount < _nextDecision) continue;

            // _windowPosition is the oldest sample after the ring fills.
            var firstPart = _toneWindow.Length - _windowPosition;
            Array.Copy(_toneWindow, _windowPosition, _orderedWindow, 0, firstPart);
            if (_windowPosition > 0)
                Array.Copy(_toneWindow, 0, _orderedWindow, firstPart, _windowPosition);
            var mark = ToneLevel(_markCoefficient);
            var space = ToneLevel(_spaceCoefficient);
            var discriminator = (mark - space) / Math.Max(0.000001, mark + space);
            if (_reverse) discriminator = -discriminator;
            _smoothedDiscriminator += .38 * (discriminator - _smoothedDiscriminator);
            var bit = _bit;
            if (_smoothedDiscriminator >= .12) bit = true;
            else if (_smoothedDiscriminator <= -.12) bit = false;
            ProcessDecision(bit);
            _nextDecision += _samplesPerDecision;
        }
    }

    private void ProcessDecision(bool bit)
    {
        var priorHigh = _highSamples;
        _highSamples = bit ? priorHigh + _samplesPerDecision : 0;
        var fallingEdge = _bit && !bit && priorHigh >= _samplesPerBit * .45;
        _bit = bit;

        if (_frameState == 0 && fallingEdge)
        {
            // The centered tone window delays the observed edge by roughly
            // half its width. Correct that fixed delay before sampling centers.
            var start = _sampleCount - _toneWindow.Length / 2.0;
            _nextBitCenter = start + _samplesPerBit * .5;
            _frameState = 1;
        }
        if (_frameState == 0 || _sampleCount < _nextBitCenter) return;

        switch (_frameState)
        {
            case 1: // Confirm the start bit at its center.
                if (bit) { _frameState = 0; return; }
                _character = 0;
                _dataBit = 0;
                _frameState = 2;
                _nextBitCenter += _samplesPerBit;
                break;
            case 2: // Five ITA2 data bits, least significant bit first.
                if (bit) _character |= 1 << _dataBit;
                _dataBit++;
                _nextBitCenter += _samplesPerBit;
                if (_dataBit == 5) _frameState = 3;
                break;
            case 3: // Validate the stop bit; accept 1, 1.5 or 2-bit stops.
                if (bit) CodeDecoded?.Invoke(_character);
                _frameState = 0;
                break;
        }
    }

    private double ToneLevel(double coefficient)
    {
        double q1 = 0, q2 = 0;
        foreach (var value in _orderedWindow)
        {
            var q0 = value + coefficient * q1 - q2;
            q2 = q1;
            q1 = q0;
        }
        var power = q1 * q1 + q2 * q2 - coefficient * q1 * q2;
        return Math.Sqrt(Math.Max(0, power)) * 2 / _orderedWindow.Length / short.MaxValue;
    }
}
