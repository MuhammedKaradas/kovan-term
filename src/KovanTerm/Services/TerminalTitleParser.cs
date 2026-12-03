namespace KovanTerm.Services;

/// <summary>
/// Follows the window title a program sets (<c>ESC ] 0 ; title BEL</c> or <c>ESC ] 2 ; …</c>) in a terminal's output
/// stream, for screen rules (Claude Code shows a spinner there while it works). One instance per terminal: a title
/// split across output chunks is completed with the next chunk.
/// </summary>
public sealed class TerminalTitleParser
{
    private const string Osc = "\x1b]";
    // Longer than any real title; a runaway sequence isn't one
    private const int MaxTitleLength = 512;

    private string _carry = "";

    /// <summary>The latest title set in this chunk, or <c>null</c> if it sets none. One vectorized search when it has no OSC.</summary>
    public string? Feed(string chunk)
    {
        if (_carry.Length == 0 && !chunk.Contains(Osc, StringComparison.Ordinal) && !chunk.EndsWith('\x1b')) return null;
        var text = _carry + chunk;
        _carry = "";
        string? title = null;
        var pos = 0;
        while (true)
        {
            var start = text.IndexOf(Osc, pos, StringComparison.Ordinal);
            if (start < 0)
            {
                if (text.EndsWith('\x1b')) _carry = "\x1b";
                break;
            }
            var bodyStart = start + Osc.Length;
            // Need "0;" or "2;" after ESC ]; keep a sequence whose start is cut off
            if (text.Length - bodyStart < 2)
            {
                _carry = text[start..];
                break;
            }
            if (text[bodyStart] is not ('0' or '2') || text[bodyStart + 1] != ';')
            {
                pos = bodyStart;
                continue;
            }
            var end = text.IndexOfAny(['\x07', '\x1b'], bodyStart + 2);
            if (end < 0 || (text[end] == '\x1b' && end + 1 == text.Length))
            {
                if (text.Length - start <= MaxTitleLength) _carry = text[start..];
                break;
            }
            if (text[end] == '\x07' || text[end + 1] == '\\')
                title = Clean(text.AsSpan(bodyStart + 2, end - bodyStart - 2));
            pos = end + 1;
        }
        return title;
    }

    private static string Clean(ReadOnlySpan<char> raw)
    {
        var chars = new char[Math.Min(raw.Length, MaxTitleLength)];
        var n = 0;
        foreach (var c in raw[..chars.Length])
            if (!char.IsControl(c)) chars[n++] = c;
        return new string(chars, 0, n);
    }
}
