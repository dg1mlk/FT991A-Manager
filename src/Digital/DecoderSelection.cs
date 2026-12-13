#nullable enable

namespace Ft991aBackup.Digital;

internal sealed record DecoderSelection(string Mode, int RttyBaudX100 = 0, int RttyShiftHz = 0, int AudioCenterHz = 0)
{
    internal static DecoderSelection FromPreset(DigitalPreset preset)
        => new(preset.Mode, preset.RttyBaudX100, preset.RttyShiftHz, preset.AudioCenterHz);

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
            _ => DecodeMode.SpectrumOnly
        };
        int shift = RttyShiftHz > 0 ? RttyShiftHz : 170;
        double mark = AudioCenterHz > 0 ? AudioCenterHz + shift / 2.0 : 2125;
        double baud = RttyBaudX100 > 0 ? RttyBaudX100 / 100.0 : 45.45;
        return new DecoderSettings(decoder, rate, AudioCenterHz > 0 ? AudioCenterHz : 600, 20, .08,
            mark, shift, baud, false, AudioCenterHz > 0 ? AudioCenterHz : 1900, 120, 576,
            WsprCenterFrequency: AudioCenterHz > 0 ? AudioCenterHz : 1500, CwAutoTune: decoder == DecodeMode.CW);
    }
}
