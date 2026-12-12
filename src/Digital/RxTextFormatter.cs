// Übernommen aus Shortwave Decoder (DG1MLK), angepasst für FT-991A Manager
#nullable enable
using System;
using System.Text;

namespace Ft991aBackup.Digital;

// Decoder callbacks may split CR and LF across different audio blocks.
internal sealed class RxTextFormatter
{
    private bool _hasText;
    private bool _lineHasText;
    private bool _pendingLineBreak;
    private readonly StringBuilder _pendingWhitespace = new();

    public void Append(string text, StringBuilder output)
    {
        foreach (var character in text)
        {
            if (character is '\r' or '\n')
            {
                _pendingWhitespace.Clear();
                if (_lineHasText) _pendingLineBreak = true;
                _lineHasText = false;
            }
            else if (character is ' ' or '\t')
            {
                if (_lineHasText) _pendingWhitespace.Append(character);
            }
            else
            {
                if (_pendingLineBreak && _hasText) output.Append('\n');
                _pendingLineBreak = false;
                output.Append(_pendingWhitespace);
                _pendingWhitespace.Clear();
                output.Append(character);
                _hasText = true;
                _lineHasText = true;
            }
        }
    }

    public void Reset()
    {
        _hasText = false;
        _lineHasText = false;
        _pendingLineBreak = false;
        _pendingWhitespace.Clear();
    }
}
