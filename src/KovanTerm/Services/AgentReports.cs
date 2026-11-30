using System.Text.Json;
using System.Text.RegularExpressions;
using KovanTerm.Models;

namespace KovanTerm.Services;

public enum AgentReportKind { State, Session, Release }

/// <summary>
/// A report from an agent's own integration through <c>KovanLaunch node …</c> (docs/add-kovan-support.md):
/// its state, the command that resumes its conversation, or that it quit.
/// </summary>
/// <param name="Source">Identifies the integration (stable, unique); the node's reports are ordered per source.</param>
/// <param name="Agent">The name users see.</param>
/// <param name="Seq">Must grow with every report from <paramref name="Source"/>; older ones are ignored.</param>
/// <param name="ResumeArgv">The command that reopens the conversation, run in the node's folder after a restart.</param>
/// <param name="NodeId">The node, when the reporter knows it (<c>KOVAN_NODE_ID</c>).</param>
/// <param name="ProcessId">The reporting process, to find its node when it doesn't know it.</param>
public sealed record AgentReport(AgentReportKind Kind, string Source, string? Agent = null, string? State = null, string? Message = null,
    long? Seq = null, string? SessionId = null, IReadOnlyList<string>? ResumeArgv = null, Guid? NodeId = null, int? ProcessId = null)
{
    /// <summary>The report in a request body; <c>null</c> if it isn't one.</summary>
    public static AgentReport? Parse(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            AgentReportKind? kind = Str(root, "kind") switch
            {
                "state" => AgentReportKind.State,
                "session" => AgentReportKind.Session,
                "release" => AgentReportKind.Release,
                _ => null,
            };
            if (kind is not { } k || Str(root, "source") is not { } source) return null;
            List<string>? argv = null;
            if (root.TryGetProperty("resume_argv", out var a))
            {
                if (a.ValueKind != JsonValueKind.Array) return null;
                argv = [];
                foreach (var item in a.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) return null;
                    argv.Add(item.GetString()!);
                }
            }
            return new AgentReport(k, source, Str(root, "agent"), Str(root, "state"), Str(root, "message"),
                root.TryGetProperty("seq", out var seq) && seq.TryGetInt64(out var n) ? n : null,
                Str(root, "session_id"), argv,
                Guid.TryParse(Str(root, "node"), out var node) ? node : null,
                root.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out var p) ? p : null);
        }
        catch (JsonException)
        {
            return null;
        }

        static string? Str(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}

/// <summary>What happened to a report; the wire name is in <see cref="AgentReportOutcomes.Code"/>.</summary>
public enum AgentReportOutcome
{
    Applied,
    /// <summary>Not newer than the last report accepted from its source: ignored, which isn't an error.</summary>
    Stale,
    Invalid,
    InvalidResumeArgv,
    /// <summary>A resume command or release from a source that doesn't hold the node.</summary>
    ResumeNotAccepted,
    UnknownNode,
    /// <summary>The node runs an agent Kovan follows itself (Claude Code's hooks, Codex…): another program can't take it.</summary>
    NodeHasAgent,
    /// <summary>Kovan didn't get to the report in time (its UI thread was busy); it may or may not have been applied.</summary>
    Busy,
}

public static class AgentReportOutcomes
{
    public static string Code(this AgentReportOutcome o) => o switch
    {
        AgentReportOutcome.Applied => "applied",
        AgentReportOutcome.Stale => "ignored",
        AgentReportOutcome.Invalid => "invalid_report",
        AgentReportOutcome.InvalidResumeArgv => "invalid_resume_argv",
        AgentReportOutcome.ResumeNotAccepted => "resume_not_accepted",
        AgentReportOutcome.NodeHasAgent => "node_has_agent",
        AgentReportOutcome.Busy => "busy",
        _ => "unknown_node",
    };

    /// <summary>Applied and ignored reports are fine for the reporter; the rest are its mistakes.</summary>
    public static bool IsOk(this AgentReportOutcome o) => o is AgentReportOutcome.Applied or AgentReportOutcome.Stale;
}

/// <summary>The command that reopens a reported agent's conversation (saved with the node).</summary>
public sealed record ReportedResume(string Source, string Agent, string? SessionId, IReadOnlyList<string> Argv);

/// <summary>
/// The agent integration that holds one node: the last state it reported, its resume command, and the last sequence
/// number accepted from each source. Pure, so it's unit tested; the node turns <see cref="Status"/> into what it shows.
/// </summary>
public sealed partial class ReportedAgent
{
    public const int MaxArguments = 64;
    public const int MaxArgvLength = 8 * 1024;
    private const int MaxNameLength = 64;
    private const int MaxMessageLength = 200;

    private readonly Dictionary<string, long> _lastSeq = new(StringComparer.Ordinal);

    /// <summary>The source holding the node; <c>null</c> when no integration does.</summary>
    public string? Source { get; private set; }
    public string? Agent { get; private set; }
    /// <summary>The last reported state; <c>null</c> when no integration holds the node.</summary>
    public AgentStatus? Status { get; private set; }
    public ReportedResume? Resume { get; private set; }

    public AgentReportOutcome Apply(AgentReport r)
    {
        if (!ValidName(r.Source) || r.Source.StartsWith("kovan:", StringComparison.OrdinalIgnoreCase)) return AgentReportOutcome.Invalid;
        if (r.Agent != null && !ValidLabel(r.Agent)) return AgentReportOutcome.Invalid;
        if (r.Message is { Length: > MaxMessageLength }) return AgentReportOutcome.Invalid;
        if (r.SessionId is { } sid && (sid.Length > 256 || sid.Any(char.IsControl))) return AgentReportOutcome.Invalid;
        AgentStatus? state = null;
        if (r.Kind == AgentReportKind.State && (state = StatusOf(r.State, r.Message)) == null) return AgentReportOutcome.Invalid;
        if (r.Kind == AgentReportKind.Session && r.ResumeArgv == null) return AgentReportOutcome.Invalid;
        if (r.ResumeArgv is { } argv && !ValidResumeArgv(argv)) return AgentReportOutcome.InvalidResumeArgv;
        // A new agent may take the node with a state report; the rest only work for the one holding it
        if (r.Kind != AgentReportKind.State && Source != r.Source) return AgentReportOutcome.ResumeNotAccepted;
        if (r.Seq is { } seq)
        {
            if (_lastSeq.TryGetValue(r.Source, out var last) && seq <= last) return AgentReportOutcome.Stale;
            _lastSeq[r.Source] = seq;
        }

        if (r.Kind == AgentReportKind.Release)
        {
            Release();
            return AgentReportOutcome.Applied;
        }
        if (Source != r.Source) Resume = null;
        Source = r.Source;
        Agent = r.Agent ?? Agent ?? r.Source;
        if (state != null) Status = state;
        if (r.ResumeArgv is { } resume) Resume = new ReportedResume(r.Source, Agent, r.SessionId ?? Resume?.SessionId, resume);
        return AgentReportOutcome.Applied;
    }

    /// <summary>The agent quit (or its process ended): the node is a plain terminal again.</summary>
    public void Release()
    {
        Source = null;
        Agent = null;
        Status = null;
        Resume = null;
    }

    private static AgentStatus? StatusOf(string? state, string? message) => state switch
    {
        "idle" => AgentStatus.Idle,
        "working" => new(NodeStatus.Working, message),
        "blocked" => new(NodeStatus.Waiting, message),
        _ => null,
    };

    /// <summary>
    /// A resume command Kovan can run safely after a restart: a plain command name on PATH first (no path, so a report
    /// can't point it at a file), no apostrophes, quotes (PowerShell also takes the typographic ones, U+2018–U+201F, as
    /// quotes), <c>%</c> or control characters (it's typed into PowerShell or cmd), at most <see cref="MaxArguments"/> arguments and <see cref="MaxArgvLength"/> characters.
    /// </summary>
    public static bool ValidResumeArgv(IReadOnlyList<string> argv) =>
        argv.Count is > 0 and <= MaxArguments
        && argv.Sum(a => a.Length + 1) <= MaxArgvLength
        && CommandName().IsMatch(argv[0])
        && argv.All(a => !a.Any(c => c is '\'' or '"' or '%' or '`' or (>= '\u2018' and <= '\u201F') || char.IsControl(c)));

    private static bool ValidName(string s) => s.Length is > 0 and <= MaxNameLength && SourceName().IsMatch(s);
    private static bool ValidLabel(string s) => s.Length is > 0 and <= MaxNameLength && !s.Any(char.IsControl);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+-]*$")] private static partial Regex CommandName();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:-]*$")] private static partial Regex SourceName();
}
