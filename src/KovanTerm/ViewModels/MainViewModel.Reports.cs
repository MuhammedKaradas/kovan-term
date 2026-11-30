using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using KovanTerm.Models;
using KovanTerm.Services;

namespace KovanTerm.ViewModels;

// Agents' own reports through `KovanLaunch node …` (docs/add-kovan-support.md)
public partial class MainViewModel
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(2);

    // Shells an agent is started from: their child on the way to a reporter is the agent, whose exit releases the node.
    // KovanLaunch (profiles with environment variables) runs the profile's program as its child.
    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
        { "powershell", "pwsh", "cmd", "bash", "sh", "zsh", "fish", "nu", "KovanLaunch" };

    /// <summary>Each running terminal's root process and its node; set by the window, which owns the terminals.</summary>
    public Func<IReadOnlyDictionary<int, TerminalNodeViewModel>>? TerminalProcesses { get; set; }

    // The agent process watched for each node, so a newer agent's report replaces the watch
    private readonly Dictionary<TerminalNodeViewModel, int> _reportingAgents = [];

    /// <summary>A report from the hook server's thread pool: applied on the UI thread, waited for briefly.</summary>
    private AgentReportOutcome OnAgentReport(AgentReport report)
    {
        // The snapshot takes a few ms: not on the UI thread
        var parents = report.NodeId == null && report.ProcessId != null ? ProcessAncestry.Parents() : null;
        try
        {
            return _dispatcher.Invoke<AgentReportOutcome?>(() => ApplyAgentReport(report, parents), DispatcherPriority.Normal,
                CancellationToken.None, ReportTimeout) ?? AgentReportOutcome.Busy;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            return AgentReportOutcome.Busy;
        }
    }

    public AgentReportOutcome ApplyAgentReport(AgentReport report, IReadOnlyDictionary<int, int>? parents)
    {
        TerminalNodeViewModel? node = null;
        int? agentPid = null;
        if (report.NodeId is { } id)
            node = Nodes.FirstOrDefault(n => n.Id == id && n.IsTerminal);
        else if (report.ProcessId is { } pid && parents != null && TerminalProcesses?.Invoke() is { } roots
                 && ProcessAncestry.Find(pid, parents, roots.Keys.ToHashSet()) is { } found)
        {
            node = roots[found.Root];
            if (found.RootChild is { } child && child != pid && IsShell(node)) agentPid = child;
        }
        if (node == null)
        {
            StatusLog($"report from {report.Source} for an unknown node (node {report.NodeId}, pid {report.ProcessId})");
            return AgentReportOutcome.UnknownNode;
        }

        // A program run by Claude Code or Codex (their Bash tool, say) is that node's descendant too: it must not take
        // over a node whose status comes from the agent's own hooks or reports
        if (node.AgentKind is { Length: > 0 })
        {
            StatusLog($"{node.Title} report from {report.Source} refused: the node runs {node.AgentKind}");
            return AgentReportOutcome.NodeHasAgent;
        }

        var outcome = AgentReportOutcome.Invalid;
        UpdateStatus(node, () => outcome = node.ApplyAgentReport(report));
        StatusLog($"{node.Title} report {report.Kind} {report.Source} {report.State} seq={report.Seq} -> {outcome.Code()}");
        if (outcome != AgentReportOutcome.Applied) return outcome;
        if (report.Kind == AgentReportKind.Release) _reportingAgents.Remove(node);
        else if (agentPid is { } agent) WatchReportingAgent(node, agent);
        ScheduleSave();
        return outcome;
    }

    private static bool IsShell(TerminalNodeViewModel node) =>
        Shells.Contains(Path.GetFileNameWithoutExtension(CommandResolver.FirstToken(node.StartupCommandLine)));

    /// <summary>
    /// Releases the node when its agent's process ends, for agents that quit without saying so (a crash, a closed
    /// window). Its integration's own release is still the normal way.
    /// </summary>
    private void WatchReportingAgent(TerminalNodeViewModel node, int pid)
    {
        if (_reportingAgents.TryGetValue(node, out var watched) && watched == pid) return;
        Process process;
        try { process = Process.GetProcessById(pid); }
        catch (ArgumentException) { return; } // already gone
        _reportingAgents[node] = pid;
        _ = process.WaitForExitAsync().ContinueWith(_ =>
        {
            process.Dispose();
            _dispatcher.BeginInvoke(() =>
            {
                if (!_reportingAgents.TryGetValue(node, out var current) || current != pid) return;
                _reportingAgents.Remove(node);
                if (node.ReportedAgent.Source == null) return;
                StatusLog($"{node.Title} reporting agent (pid {pid}) exited");
                UpdateStatus(node, node.ReleaseReportedAgent);
                ScheduleSave();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// The command line that resumes a reported agent in a restored node, run once; <c>null</c> when there's none, or
    /// the node starts its own agent (whose resume Kovan already knows).
    /// </summary>
    private string? ReportedResumeCommandLine(NodeState s, TerminalNodeViewModel restored) =>
        s.ReportedResume is { } resume && !s.Wsl && !restored.HasStartError && string.IsNullOrEmpty(restored.AgentKind)
            ? ResumeLaunch.CommandLine(restored.LaunchCommandLine ?? restored.CommandLine, resume.Argv, _resolver.Resolve)
            : null;
}
