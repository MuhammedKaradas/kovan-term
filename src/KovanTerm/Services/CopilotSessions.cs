namespace KovanTerm.Services;

/// <summary>
/// GitHub Copilot CLI conversations: <c>--session-id</c> starts a new one with that id or resumes it, so a node keeps
/// its conversation across restarts like Claude Code. Copilot reports its state itself over OSC 7501.
/// </summary>
public static class CopilotSessions
{
    /// <summary>
    /// <c>--session-id</c> for the node's conversation; empty when the profile picks one itself
    /// (<c>--resume</c>, <c>--continue</c>, <c>--session-id</c>).
    /// </summary>
    public static string Arguments(string sessionId, string profileArguments)
    {
        var words = profileArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w is "-r" or "--resume" or "--continue" or "--session-id"
            || w.StartsWith("--resume=", StringComparison.Ordinal) || w.StartsWith("--session-id=", StringComparison.Ordinal)))
            return "";
        return $"--session-id {sessionId}";
    }
}
