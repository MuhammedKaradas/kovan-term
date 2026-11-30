using System.IO;

namespace KovanTerm.Services;

/// <summary>
/// The environment terminals inherit from Kovan, set once at startup before any terminal starts.
/// <para>
/// If Kovan was started from inside a Claude Code session, that session's markers would leak into every agent: Claude
/// then thinks it's nested, skips saving its transcript (so it can't be resumed), and could even talk to the outer
/// session's messaging socket. They're removed, and so is <c>KOVAN_NODE_ID</c> from a Kovan terminal Kovan was started
/// in. User settings such as <c>CLAUDE_CODE_GIT_BASH_PATH</c> or <c>ANTHROPIC_*</c> are kept.
/// </para>
/// <para>
/// The agent reporting variables (docs/add-kovan-support.md) are added: <c>KOVAN_ENV</c>, <c>KOVAN_BIN_PATH</c> and
/// <c>KOVAN_ENDPOINT</c>, also forwarded into WSL (<c>WSLENV</c>) together with <c>KOVAN_NODE_ID</c>, which WSL nodes set.
/// </para>
/// </summary>
public static class AgentEnvironment
{
    public const string EnvVar = "KOVAN_ENV";
    public const string BinPathVar = "KOVAN_BIN_PATH";
    public const string EndpointVar = "KOVAN_ENDPOINT";
    public const string NodeIdVar = "KOVAN_NODE_ID";

    public static IReadOnlyList<string> SessionMarkers { get; } =
    [
        "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_CHILD_SESSION",
        "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN",
        "CLAUDE_CODE_EXECPATH", "CLAUDE_PID", "CLAUDE_EFFORT", "AI_AGENT", NodeIdVar,
    ];

    public static void RemoveSessionMarkers()
    {
        foreach (var name in SessionMarkers)
            Environment.SetEnvironmentVariable(name, null);
    }

    /// <summary>Sets the reporting variables for every terminal started from now on.</summary>
    public static void SetReportingVariables(string binPath, string endpointFile)
    {
        Environment.SetEnvironmentVariable(EnvVar, "1");
        Environment.SetEnvironmentVariable(BinPathVar, binPath);
        Environment.SetEnvironmentVariable(EndpointVar, endpointFile);
        Environment.SetEnvironmentVariable("WSLENV", WithWslForwarding(Environment.GetEnvironmentVariable("WSLENV")));
    }

    /// <summary>
    /// <paramref name="wslenv"/> plus Kovan's variables: paths translated (<c>/p</c>) so <c>$KOVAN_BIN_PATH</c> runs from
    /// Linux and the endpoint is a Windows path again when that program reads it.
    /// </summary>
    public static string WithWslForwarding(string? wslenv)
    {
        string[] ours = [EnvVar, BinPathVar + "/p", EndpointVar + "/p", NodeIdVar];
        var kept = (wslenv ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Where(e => !ours.Any(o => e.Split('/')[0] == o.Split('/')[0]));
        return string.Join(':', kept.Concat(ours));
    }
}
