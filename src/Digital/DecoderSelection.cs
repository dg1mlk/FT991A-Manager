#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal sealed record DecoderSelection(string Mode, int RttyBaudX100 = 0, int RttyShiftHz = 0, int AudioCenterHz = 0,
    double? SelectedAudioHz = null)
{
    internal bool CanSelectAudio => Mode is "AUTO" or "CW" or "RTTY" or "PSK31";
    private int RttyShift => RttyShiftHz > 0 ? RttyShiftHz : 170;

    internal static DecoderSelection FromPreset(DigitalPreset preset)
        => new(preset.Mode, preset.RttyBaudX100, preset.RttyShiftHz, preset.AudioCenterHz);

    internal DecoderSelection SelectAudio(double frequency)
    {
        double halfShift = Mode == "RTTY" || (Mode == "AUTO" && RttyShiftHz > 0) ? RttyShift / 2.0 : 0;
        return this with { SelectedAudioHz = Math.Clamp(Math.Round(frequency), 20 + halfShift, DigitalSpectrum.MaxHz - halfShift) };
    }

    internal (double First, double Second) AudioMarkers()
    {
        if (SelectedAudioHz is not double frequency) return (0, 0);
        if (Mode != "RTTY" && (Mode != "AUTO" || RttyShiftHz <= 0)) return (frequency, 0);
        return (frequency + RttyShift / 2.0, frequency - RttyShift / 2.0);
    }

    internal DecoderSettings Settings(int rate)
    {
        var decoder = Mode switch
        {
            "AUTO" => DecodeMode.Auto,
            "CW" => DecodeMode.CW,
            "RTTY" => DecodeMode.RTTY,
            "FAX" => DecodeMode.FAX,
            "SSTV" => DecodeMode.SSTV,
            "WSPR" => DecodeMode.WSPR,
            "PSK31" => DecodeMode.PSK31,
            "FT8" => DecodeMode.FT8,
            "FT4" => DecodeMode.FT4,
            _ => DecodeMode.SpectrumOnly
        };
        double? center = SelectedAudioHz ?? (AudioCenterHz > 0 ? AudioCenterHz : null);
        double mark = center.HasValue ? center.Value + RttyShift / 2.0 : 2125;
        double baud = RttyBaudX100 > 0 ? RttyBaudX100 / 100.0 : 45.45;
        return new DecoderSettings(decoder, rate, center ?? 600, 20, .08,
            mark, RttyShift, baud, false, AudioCenterHz > 0 ? AudioCenterHz : 1900, 120, 576,
            WsprCenterFrequency: AudioCenterHz > 0 ? AudioCenterHz : 1500, CwAutoTune: decoder == DecodeMode.CW,
            PskCarrier: center ?? 1000);
    }
}
