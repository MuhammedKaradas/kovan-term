namespace KovanTerm.Models;

/// <summary>
/// Template for launching a new terminal (PowerShell, Claude Code, Codex…).
/// <see cref="Executable"/> is looked up on PATH; a full path can also be given.
/// </summary>
public sealed record TerminalProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>For WSL profiles a Linux command; empty opens the distro's login shell.</summary>
    public required string Executable { get; init; }
    public string Arguments { get; init; } = "";
    /// <summary>Accent color shown in the node header (#RRGGBB). Default if empty.</summary>
    public string? Color { get; init; }
    /// <summary>Runs inside WSL instead of on Windows.</summary>
    public bool Wsl { get; init; }
    /// <summary>WSL distro; the default distro if empty.</summary>
    public string? Distro { get; init; }
    /// <summary>
    /// WSL only: run in a hidden tmux session, so the agent keeps running when Kovan closes and the node attaches to
    /// it again on the next start. The default of the "Keep running" option in the New terminal dialog.
    /// </summary>
    public bool Persistent { get; init; }
    /// <summary>
    /// Runs on another machine over SSH: what <c>ssh</c> is given (a host from <c>~/.ssh/config</c>,
    /// <c>user@host</c>, <c>ssh://user@host:port</c>). <see cref="Executable"/> is then a command on that machine, and
    /// the program always runs in a tmux session there (see <see cref="Services.SshLauncher"/>).
    /// </summary>
    public string? Ssh { get; init; }
    /// <summary>
    /// Environment variables for this profile's terminals only. A value <c>secret:&lt;key&gt;</c> is an API key kept in
    /// Windows Credential Manager, asked for in the terminal the first time (see <see cref="Services.EnvironmentLauncher"/>).
    /// </summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
    /// <summary>
    /// Where the New terminal dialog lists models from: <c>ollama</c> lists the local Ollama's. The picked model is
    /// saved with the node and given to Claude Code for every model name it uses (see <see cref="Services.OllamaModels"/>).
    /// </summary>
    public string? ModelSource { get; init; }
}
