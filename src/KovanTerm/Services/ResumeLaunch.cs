using System.IO;
using System.Text;

namespace KovanTerm.Services;

/// <summary>
/// Starts a terminal node with the resume command its agent reported (<see cref="ReportedResume"/>). In PowerShell and
/// cmd the agent runs inside the shell, which stays open when the agent quits; any other program is replaced by the
/// agent. The argv was checked by <see cref="ReportedAgent.ValidResumeArgv"/>: no quotes, apostrophes or <c>%</c>.
/// </summary>
public static class ResumeLaunch
{
    /// <summary>
    /// The command line that starts <paramref name="shellCommandLine"/> running the agent; <c>null</c> when the argv
    /// isn't safe or its command can't be found (the node then opens as before).
    /// </summary>
    public static string? CommandLine(string shellCommandLine, IReadOnlyList<string> argv, Func<string, string?> resolve)
    {
        if (!ReportedAgent.ValidResumeArgv(argv) || resolve(argv[0]) is not { } agentPath) return null;
        var shell = Path.GetFileNameWithoutExtension(CommandResolver.FirstToken(shellCommandLine)).ToLowerInvariant();
        return shell switch
        {
            "powershell" or "pwsh" => $"{shellCommandLine} -NoExit -Command {EnvironmentLauncher.QuoteArgument(PowerShellCall(argv))}",
            "cmd" => $"{shellCommandLine} /k {CmdCall(argv)}",
            _ => Direct(agentPath, argv),
        };
    }

    /// <summary><c>&amp; 'agent' 'arg' …</c>: single-quoted words are literal in PowerShell.</summary>
    public static string PowerShellCall(IReadOnlyList<string> argv) =>
        "& " + string.Join(' ', argv.Select(a => $"'{a}'"));

    /// <summary>The words for <c>cmd /k</c>, quoting the ones with spaces or characters cmd would act on.</summary>
    public static string CmdCall(IReadOnlyList<string> argv) =>
        string.Join(' ', argv.Select(a => a.Length == 0 || a.IndexOfAny([' ', '\t', '&', '|', '<', '>', '^', '(', ')', ',', ';', '=', '!']) >= 0 ? $"\"{a}\"" : a));

    // A .cmd shim (npm's agents) gets cmd's quoting, the rest the program's (CommandLineToArgvW rules)
    private static string Direct(string agentPath, IReadOnlyList<string> argv)
    {
        var ext = Path.GetExtension(agentPath);
        var script = ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase);
        var args = argv.Skip(1).ToList();
        var sb = new StringBuilder();
        foreach (var a in args) sb.Append(' ').Append(script ? CmdCall([a]) : EnvironmentLauncher.QuoteArgument(a));
        return CommandResolver.BuildCommandLine(agentPath, sb.ToString().TrimStart());
    }
}
