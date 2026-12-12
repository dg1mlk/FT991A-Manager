// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
namespace Ft991aBackup.Digital;

// Polarity is a property of the bit framing, not of the relative tone levels.
internal static class RttyPolarityDetector
{
    public static (bool? Reverse, int NormalFrames, int ReversedFrames) Detect(
        short[] audio, int sampleRate, double highTone, double shift, double baud)
    {
        var counts = new int[2];
        for (var index = 0; index < counts.Length; index++)
        {
            var decoder = new RttyDecoder(sampleRate, highTone, shift, baud, index == 1);
            decoder.CodeDecoded += _ => counts[index]++;
            decoder.Process(audio);
        }

        bool? reverse = null;
        if (counts[0] >= 4 && counts[0] >= counts[1] * 1.5 + 2) reverse = false;
        else if (counts[1] >= 4 && counts[1] >= counts[0] * 1.5 + 2) reverse = true;
        return (reverse, counts[0], counts[1]);
    }
}
