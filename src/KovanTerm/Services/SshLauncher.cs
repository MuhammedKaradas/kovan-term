using System.Diagnostics;
using System.IO;
using System.Text;

namespace KovanTerm.Services;

/// <summary>
/// Builds the <c>ssh.exe</c> command line that runs a profile on another machine (docs/decisions/0005). The program
/// always runs in a tmux session there, the same one a persistent WSL node uses (<see cref="WslLauncher.TmuxScript"/>),
/// so it keeps running when the connection drops or Kovan closes and the next start attaches to it again.
/// Kovan never sees a key or password: ssh reads the user's <c>~/.ssh/config</c>, keys and agent, and asks in the
/// node's terminal when it has to.
/// </summary>
public sealed class SshLauncher
{
    /// <summary>Full path of <c>ssh.exe</c>, or <c>null</c> if there is none.</summary>
    public string? SshPath { get; }

    /// <param name="sshPath">Replaces the lookup (tests).</param>
    public SshLauncher(CommandResolver resolver, string? sshPath = null)
    {
        // Windows' own client first: it talks to the Windows ssh-agent service, which another ssh on PATH may not
        var system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh.exe");
        SshPath = sshPath ?? (File.Exists(system) ? system : resolver.Resolve("ssh.exe"));
    }

    /// <summary>
    /// <c>KOVAN_SSH_CONFIG=&lt;file&gt;</c>: ssh reads this file instead of <c>~/.ssh/config</c> (<c>ssh -F</c>), so a test
    /// can reach a throwaway server with its own key and known-hosts file without touching the user's.
    /// </summary>
    public const string ConfigVariable = "KOVAN_SSH_CONFIG";

    private static string? ConfigFile => Environment.GetEnvironmentVariable(ConfigVariable) is { Length: > 0 } file ? file : null;

    /// <summary>Seconds between keep-alives, and how many may go unanswered: a dead link is noticed in about 45 s.</summary>
    private const string KeepAlive = "-o ServerAliveInterval=15 -o ServerAliveCountMax=3";

    /// <summary>
    /// Command line passed to ConPTY. ssh hands everything after the destination to the remote login shell as one
    /// string, so the script is quoted once for that shell, like <c>wsl.exe --</c> does. Without an executable the
    /// machine's login shell opens (in tmux too). <paramref name="nodeId"/> is exported as <c>KOVAN_NODE_ID</c>.
    /// </summary>
    public static string BuildCommandLine(string sshPath, string destination, string directory, string executable, string arguments,
        string tmuxSession, Guid? nodeId = null, string? configFile = null)
    {
        configFile ??= ConfigFile;
        var config = configFile != null ? $" -F {EnvironmentLauncher.QuoteArgument(configFile)}" : "";
        const string where = "this machine";
        var script = string.IsNullOrWhiteSpace(executable) ? WslLauncher.LoginShell : WslLauncher.CommandScript(executable, arguments, where);
        if (nodeId is { } id) script = $"export {AgentEnvironment.NodeIdVar}={id:D}; {script}";
        script = WslLauncher.TmuxScript(tmuxSession, script, "on " + where, titles: true);
        var remote = $"cd {DirectoryArgument(directory)} && exec \"${{SHELL:-/bin/sh}}\" -lic {WslLauncher.ShellQuote(script)}";
        // -t: a terminal on the other side; "--": the destination can't be read as an option
        return $"{EnvironmentLauncher.QuoteArgument(sshPath)}{config} -t {KeepAlive} -- {destination} {EnvironmentLauncher.QuoteArgument(remote)}";
    }

    /// <summary><c>~</c> and <c>~/…</c> are left for the remote shell to expand; the rest is quoted.</summary>
    public static string DirectoryArgument(string directory) =>
        directory == WslLauncher.HomeDirectory ? "~"
        : directory.StartsWith("~/", StringComparison.Ordinal) ? "~/" + WslLauncher.ShellQuote(directory[2..])
        : WslLauncher.ShellQuote(directory);

    /// <summary>Stops a node's tmux session on the machine (and what runs in it).</summary>
    public Task KillSessionAsync(string destination, string session) =>
        RunAsync(destination, $"tmux -L {WslLauncher.TmuxSocket} kill-session -t ={session}");

    /// <summary>Names of the sessions on Kovan's tmux server on the machine; empty if there are none or it doesn't answer.</summary>
    public async Task<IReadOnlyList<string>> ListSessionsAsync(string destination)
    {
        var output = await RunAsync(destination, $"tmux -L {WslLauncher.TmuxSocket} list-sessions -F '#{{session_name}}'");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Runs a command on the machine without a window and returns its output; empty on failure. BatchMode makes ssh
    /// fail instead of asking for a password or about a new host key where nobody would see the question.
    /// </summary>
    private async Task<string> RunAsync(string destination, string command)
    {
        if (SshPath is not { } ssh || !Models.SshMachine.IsValidDestination(destination)) return "";
        var psi = new ProcessStartInfo(ssh)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        if (ConfigFile is { } config)
        {
            psi.ArgumentList.Add("-F");
            psi.ArgumentList.Add(config);
        }
        foreach (var a in new[] { "-o", "BatchMode=yes", "-o", "ConnectTimeout=10", "--", destination, command }) psi.ArgumentList.Add(a);
        Process? p = null;
        try
        {
            p = Process.Start(psi)!;
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await p.WaitForExitAsync(timeout.Token);
            return p.ExitCode == 0 ? await output : "";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            Debug.WriteLine($"ssh {destination} {command} failed: {ex.Message}");
            // Timed out: don't leave it waiting on a machine that doesn't answer
            try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
            catch (Exception kill) when (kill is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return "";
        }
        finally
        {
            p?.Dispose();
        }
    }
}
