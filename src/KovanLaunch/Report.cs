using System.Text;
using System.Text.Json;

namespace KovanLaunch;

/// <summary>
/// <c>KovanLaunch node report-agent | report-agent-session | release-agent</c>: an agent's own report of its state,
/// its resume command, or that it quit (docs/add-kovan-support.md). Sent to the running Kovan named by
/// <c>KOVAN_ENDPOINT</c>; the node is <c>KOVAN_NODE_ID</c> (or the first argument), otherwise Kovan finds it from
/// this process's parents.
/// </summary>
internal static class Report
{
    private const int TimeoutMs = 2000;

    private const string Usage = """
        Usage:
          KovanLaunch node report-agent [<node>] --source <id> --agent <name> --state idle|working|blocked
                                        [--message <text>] [--seq <n>] [--session-id <id>] [-- <resume command>...]
          KovanLaunch node report-agent-session [<node>] --source <id> [--agent <name>] [--seq <n>]
                                        [--session-id <id>] -- <resume command>...
          KovanLaunch node release-agent [<node>] --source <id> [--agent <name>] [--seq <n>]

        Works only in a Kovan terminal (KOVAN_ENV=1). See docs/add-kovan-support.md.
        Exit codes: 0 applied or ignored as older, 1 refused (reason on stderr), 2 usage, 3 not in Kovan or Kovan unreachable.
        """;

    public static int Run(string[] args)
    {
        if (args.Length < 2 || args[1] is "-h" or "--help")
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        var kind = args[1] switch
        {
            "report-agent" => "state",
            "report-agent-session" => "session",
            "release-agent" => "release",
            _ => null,
        };
        if (kind == null)
        {
            Console.Error.WriteLine($"Unknown command: node {args[1]}\n\n{Usage}");
            return 2;
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        string? node = null;
        List<string>? resume = null;
        for (var i = 2; i < args.Length; i++)
        {
            var a = args[i];
            if (a == "--")
            {
                resume = args[(i + 1)..].ToList();
                break;
            }
            if (a.StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length) options[a[2..]] = args[++i];
            else if (!a.StartsWith('-') && node == null && i == 2) node = a;
            else
            {
                Console.Error.WriteLine($"Unexpected argument: {a}\n\n{Usage}");
                return 2;
            }
        }
        if (!options.TryGetValue("source", out var source) || (kind == "state" && !options.ContainsKey("state")) || (kind == "session" && resume is not { Count: > 0 }))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        long? seq = null;
        if (options.TryGetValue("seq", out var seqText))
        {
            if (!long.TryParse(seqText, out var n))
            {
                Console.Error.WriteLine("--seq must be a whole number");
                return 2;
            }
            seq = n;
        }

        if (Environment.GetEnvironmentVariable("KOVAN_ENV") != "1" || Environment.GetEnvironmentVariable("KOVAN_ENDPOINT") is not { Length: > 0 } endpointFile)
        {
            Console.Error.WriteLine("Not running in a Kovan terminal (KOVAN_ENV isn't set).");
            return 3;
        }
        node ??= Environment.GetEnvironmentVariable("KOVAN_NODE_ID") is { Length: > 0 } id ? id : null;

        var body = Json(kind, source, options, seq, resume, node);
        var answer = Post(endpointFile, body);
        if (answer == null)
        {
            Console.Error.WriteLine("Kovan didn't answer (closed, or busy).");
            return 3;
        }
        if (answer.Value.Ok) return 0;
        if (answer.Value.Result == "busy")
        {
            Console.Error.WriteLine("Kovan is busy and didn't take the report in time.");
            return 3;
        }
        Console.Error.WriteLine($"Kovan refused the report: {answer.Value.Result}");
        return 1;
    }

    private static byte[] Json(string kind, string source, Dictionary<string, string> options, long? seq, List<string>? resume, string? node)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("kind", kind);
            w.WriteString("source", source);
            foreach (var (option, field) in new[] { ("agent", "agent"), ("state", "state"), ("message", "message"), ("session-id", "session_id") })
                if (options.TryGetValue(option, out var v)) w.WriteString(field, v);
            if (seq is { } n) w.WriteNumber("seq", n);
            if (resume is { Count: > 0 })
            {
                w.WriteStartArray("resume_argv");
                foreach (var a in resume) w.WriteStringValue(a);
                w.WriteEndArray();
            }
            if (node != null) w.WriteString("node", node);
            w.WriteNumber("pid", Environment.ProcessId);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>Kovan's answer; <c>null</c> if it couldn't be reached.</summary>
    private static (bool Ok, string Result)? Post(string endpointFile, byte[] body)
    {
        try
        {
            if (!File.Exists(endpointFile)) return null;
            var lines = File.ReadAllLines(endpointFile);
            if (lines.Length < 2 || !Uri.TryCreate(lines[0], UriKind.Absolute, out var url) || !url.IsLoopback) return null;
            using var client = new System.Net.Sockets.TcpClient { SendTimeout = TimeoutMs, ReceiveTimeout = TimeoutMs };
            if (!client.ConnectAsync(url.Host, url.Port).Wait(TimeoutMs)) return null;
            using var stream = client.GetStream();
            var head = $"POST {url.PathAndQuery} HTTP/1.1\r\nHost: {url.Authority}\r\nX-Kovan-Token: {lines[1].Trim()}\r\n"
                + $"Content-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            stream.Write(Encoding.ASCII.GetBytes(head));
            stream.Write(body);
            using var response = new MemoryStream();
            stream.CopyTo(response);
            var text = Encoding.UTF8.GetString(response.ToArray());
            var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (split < 0) return null;
            using var doc = JsonDocument.Parse(text[(split + 4)..]);
            var root = doc.RootElement;
            return (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True,
                root.TryGetProperty("result", out var r) ? r.GetString() ?? "" : "");
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or JsonException or AggregateException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
