using System.Text;

namespace KovanTerm.Services.Mesh;

/// <summary>
/// The recent output of one terminal, for the mesh's <c>node_read</c> and <c>node_wait_output</c>: the raw text the
/// program printed (with escape sequences), the last <see cref="Capacity"/> characters of it. Appending is a copy into
/// a buffer on the terminal's reader thread; escape sequences are only taken out when an agent reads it.
/// <see cref="Position"/> counts every character ever appended, so a reader can ask for "what came after this".
/// Thread-safe.
/// </summary>
public sealed class NodeOutput(int capacity = NodeOutput.DefaultCapacity)
{
    /// <summary>About 300 lines of a busy build log, 64 KB of memory per terminal.</summary>
    public const int DefaultCapacity = 32 * 1024;

    private readonly object _lock = new();
    private readonly StringBuilder _text = new();
    private long _position;
    private TaskCompletionSource? _next;

    public int Capacity { get; } = capacity;

    /// <summary>How many characters were ever appended.</summary>
    public long Position
    {
        get { lock (_lock) return _position; }
    }

    public void Append(string chunk)
    {
        if (chunk.Length == 0) return;
        TaskCompletionSource? next;
        lock (_lock)
        {
            _text.Append(chunk);
            _position += chunk.Length;
            if (_text.Length > Capacity) _text.Remove(0, _text.Length - Capacity);
            next = _next;
            _next = null;
        }
        next?.TrySetResult();
    }

    /// <summary>The raw text appended after <paramref name="position"/> (as much of it as is still kept).</summary>
    public string RawSince(long position)
    {
        lock (_lock)
        {
            var start = _position - _text.Length;
            var from = (int)Math.Clamp(position - start, 0, _text.Length);
            return _text.ToString(from, _text.Length - from);
        }
    }

    /// <summary>Completes when more output is appended (or <paramref name="ct"/> is cancelled). Holds no thread.</summary>
    public Task WhenMoreAsync(CancellationToken ct)
    {
        Task task;
        lock (_lock)
            task = (_next ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        return task.WaitAsync(ct);
    }

    /// <summary>The last <paramref name="count"/> lines of plain text (escape sequences taken out).</summary>
    public IReadOnlyList<string> Tail(int count) => TailOf(ToLines(RawSince(0)), count);

    public static IReadOnlyList<string> TailOf(IReadOnlyList<string> lines, int count)
    {
        // Trailing empty lines (an empty prompt line, the screen's blank bottom) say nothing
        var end = lines.Count;
        while (end > 0 && lines[end - 1].Trim().Length == 0) end--;
        var start = Math.Max(0, end - count);
        return lines.Skip(start).Take(end - start).ToList();
    }

    /// <summary>
    /// Terminal output as plain lines: escape sequences (colors, cursor moves, titles) are taken out, a cursor move to a
    /// position starts a new line (a repaint of the screen is drawn that way), and a carriage return inside a line keeps
    /// only what was written after it (a progress bar's last state).
    /// </summary>
    public static IReadOnlyList<string> ToLines(string raw)
    {
        var plain = StripEscapes(raw);
        var lines = new List<string>();
        foreach (var line in plain.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            var cr = l.LastIndexOf('\r');
            if (cr >= 0) l = l[(cr + 1)..];
            lines.Add(l.TrimEnd());
        }
        return lines;
    }

    public static string StripEscapes(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c == '\x1b' && i + 1 < raw.Length)
            {
                var kind = raw[i + 1];
                if (kind == '[')
                {
                    // CSI: parameters, then a final byte in @..~
                    var j = i + 2;
                    while (j < raw.Length && raw[j] is < '@' or > '~') j++;
                    if (j < raw.Length && raw[j] is 'H' or 'f' && sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                    i = j + 1;
                    continue;
                }
                if (kind is ']' or 'P' or '_' or '^' or 'X')
                {
                    // OSC, DCS, APC, PM, SOS: up to BEL or ESC \
                    var j = i + 2;
                    while (j < raw.Length && raw[j] != '\a' && !(raw[j] == '\x1b' && j + 1 < raw.Length && raw[j + 1] == '\\')) j++;
                    i = j < raw.Length && raw[j] == '\x1b' ? j + 2 : j + 1;
                    continue;
                }
                // Two-character sequences (ESC 7, ESC =, ESC ( B takes one more)
                i += kind is '(' or ')' or '*' or '+' ? 3 : 2;
                continue;
            }
            if (c == '\b')
            {
                if (sb.Length > 0 && sb[^1] != '\n') sb.Length--;
            }
            else if (c is '\n' or '\r' or '\t' || c >= ' ') sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
