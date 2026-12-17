using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using KovanTerm.Models;
using KovanTerm.Services;

namespace KovanTerm.ViewModels;

public partial class TerminalNodeViewModel : ObservableObject
{
    public const double DefaultWidth = 560;
    public const double DefaultHeight = 340;
    public const double MinWidth = 240;
    public const double MinHeight = 120;
    public const double MaxSize = 4000;
    /// <summary>Height of the chrome around the terminal (header + color stripe + resize strip); used in layout calculations.</summary>
    public const double ChromeHeight = 46;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string? ProfileId { get; init; }

    /// <summary>The workspace (canvas) the node is on; set by <see cref="MainViewModel"/>, which can move it to another.</summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>On the workspace being shown. Nodes on other workspaces are hidden but keep running.</summary>
    [ObservableProperty]
    public partial bool IsInActiveWorkspace { get; set; } = true;

    /// <summary>The node's workspace name while that workspace isn't shown (Agents panel); <c>null</c> otherwise.</summary>
    [ObservableProperty]
    public partial string? OtherWorkspaceName { get; set; }

    /// <summary>Header text; a group's name can be edited.</summary>
    [ObservableProperty]
    public required partial string Title { get; set; }

    /// <summary>The user named the node: Claude Code's automatic title doesn't replace that name (a <c>/rename</c> does).</summary>
    public bool TitleSetByUser { get; set; }

    /// <summary>The header shows a box to type a new name in.</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    /// <summary>The header shows the find box (#141).</summary>
    [ObservableProperty]
    public partial bool IsFinding { get; set; }

    [ObservableProperty]
    public partial string FindText { get; set; } = "";

    /// <summary>"2 of 5", "No results"; <c>null</c> before a search.</summary>
    [ObservableProperty]
    public partial string? FindStatus { get; set; }

    private string? _seenCustomTitle, _seenAiTitle;

    /// <summary>
    /// Follows the title of the Claude Code conversation (#41, #44 in the issue): a <c>/rename</c> always renames the
    /// node; Claude's automatic title only does while the user hasn't named it. Titles already seen (also before a
    /// restart) change nothing, so a name the user types stays until the conversation's title changes again.
    /// <c>true</c> if the title changed.
    /// </summary>
    public bool ApplyConversationTitle(string? custom, string? ai)
    {
        var customChanged = custom != null && custom != _seenCustomTitle;
        var aiChanged = ai != null && ai != _seenAiTitle;
        if (custom != null) _seenCustomTitle = custom;
        if (ai != null) _seenAiTitle = ai;
        string? title = null;
        if (customChanged) title = custom;
        else if (aiChanged && custom == null && !TitleSetByUser) title = ai;
        if (title == null || title == Title) return false;
        Title = title;
        TitleSetByUser = false;
        return true;
    }

    /// <summary>The user typed a name: it's kept until the conversation is renamed.</summary>
    public void Rename(string title)
    {
        title = title.Trim();
        if (title.Length == 0) return;
        Title = title;
        TitleSetByUser = true;
    }
    public required string CommandLine { get; init; }
    /// <summary>
    /// What the terminal actually runs: <see cref="CommandLine"/> plus per-run arguments such as the hook settings.
    /// Not persisted; the saved command stays reusable on the next run.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StartupCommandLine), nameof(SkipsPermissions))]
    public partial string? LaunchCommandLine { get; set; }

    /// <summary>Claude Code runs without permission prompts here (#140): the header shows a shield.</summary>
    public bool SkipsPermissions => Services.PermissionBypass.IsOn(LaunchCommandLine ?? CommandLine);
    /// <summary>
    /// What the terminal is started with: <see cref="LaunchCommandLine"/> (or the saved command), run through the
    /// launcher that sets <see cref="ExtraEnvironment"/> when the profile has any.
    /// </summary>
    public string StartupCommandLine => Services.EnvironmentLauncher.Wrap(LaunchCommandLine ?? CommandLine, LaunchEnvironment, IsWsl);

    // Wrapped anyway, so the node's id comes along for agents' reports (WSL nodes export it themselves)
    private IReadOnlyDictionary<string, string>? LaunchEnvironment => ExtraEnvironment is { Count: > 0 } env && !IsWsl && !IsRemote
        ? new Dictionary<string, string>(env) { [AgentEnvironment.NodeIdVar] = Id.ToString("D") }
        // On another machine the variables would only reach ssh.exe here, not the program there
        : IsRemote ? null : ExtraEnvironment;
    /// <summary>The profile's environment variables (<see cref="TerminalProfile.Environment"/>); not persisted.</summary>
    public IReadOnlyDictionary<string, string>? ExtraEnvironment { get; init; }
    /// <summary>The model picked in the New terminal dialog (Ollama); saved, and set again on every start.</summary>
    public string? Model { get; init; }
    /// <summary>For WSL nodes a Linux path (or <c>~</c>), passed via <c>wsl.exe --cd</c>.</summary>
    public string? WorkingDirectory { get; init; }
    public bool IsWsl { get; init; }
    /// <summary>A WSL node whose program runs in a tmux session that keeps running after the terminal closes.</summary>
    public bool IsPersistent { get; init; }
    /// <summary>
    /// The agent that opened this terminal with the mesh's <c>node_spawn</c> (#157); <c>null</c> when the user did. That
    /// agent may type into it and close it; the header shows who opened it.
    /// </summary>
    public Guid? OpenedBy { get; set; }
    public string? OpenedByName { get; set; }
    public bool IsOpenedByAgent => OpenedBy != null;
    public string? OpenedByText => OpenedByName is { } name ? $"Opened by {name}" : OpenedBy != null ? "Opened by an agent" : null;
    /// <summary>Directory the process starts in on Windows; WSL nodes start in the user folder and change directory themselves.</summary>
    public string? ProcessDirectory => IsWsl || IsRemote ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : WorkingDirectory;

    /// <summary>
    /// A WSL node waits for its distro to boot before the terminal starts (see <see cref="Services.WslLauncher.StartDistroAsync"/>);
    /// the node shows <see cref="StartingText"/> meanwhile.
    /// </summary>
    [ObservableProperty]
    public partial bool IsStarting { get; set; }

    /// <summary>
    /// An agent that hasn't started yet (agents start on demand): the node shows its conversation, and no terminal
    /// exists until it's started.
    /// </summary>
    [ObservableProperty]
    public partial bool IsDormant { get; set; }

    /// <summary>The last messages of the conversation, shown while the agent hasn't started.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConversationPreview))]
    public partial IReadOnlyList<Services.PreviewMessage> ConversationPreview { get; set; } = [];

    public bool HasConversationPreview => ConversationPreview.Count > 0;

    /// <summary>What was typed into a node that hadn't started: sent once its agent is up.</summary>
    public string? PendingMessage { get; set; }

    public string? StartingText { get; set; }
    /// <summary>The git worktree this node's agent works in (created by Kovan); <c>null</c> for a normal folder.</summary>
    public WorktreeInfo? Worktree { get; init; }
    public string? BranchText => Worktree?.Branch;

    /// <summary>The worktree branch's pull request, if it has one (looked up with gh).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PullRequestText), nameof(HasFailedChecks), nameof(IsPullRequestMerged), nameof(HasConflicts))]
    public partial Services.PullRequestStatus? PullRequest { get; set; }

    public string? PullRequestText => PullRequest?.Summary;
    public bool HasFailedChecks => PullRequest is { Checks: Services.ChecksState.Failing, State: not Services.PullRequestState.Merged };
    public bool IsPullRequestMerged => PullRequest?.State == Services.PullRequestState.Merged;
    public bool HasConflicts => PullRequest?.HasConflicts == true;
    public string MergeLabel => Worktree?.BaseBranch is { } b ? $"Merge into {b}" : "Merge";
    /// <summary>Header accent color (#RRGGBB); default if empty.</summary>
    public string? Color { get; init; }
    /// <summary>Width of the terminal area (canvas units).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Bounds))]
    public partial double Width { get; set; } = DefaultWidth;

    /// <summary>Height of the terminal area (canvas units), excluding the header.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Bounds))]
    public partial double Height { get; set; } = DefaultHeight;

    /// <summary>Explanation shown to the user if the terminal can't be started (e.g. command not found).</summary>
    public string? StartError { get; init; }
    public bool HasStartError => StartError != null;

    // ---- Group ----

    /// <summary>A frame on the canvas: dragging its header moves the nodes inside it. Width/Height are the whole frame.</summary>
    public bool IsGroup { get; init; }

    /// <summary>The frame's size, for Nodify's <c>GroupingNode.ActualSize</c>.</summary>
    public Size GroupSize
    {
        get => new(Width, Height);
        set
        {
            Width = Math.Clamp(value.Width, MinWidth, MaxGroupSize);
            Height = Math.Clamp(value.Height, MinHeight, MaxGroupSize);
            OnPropertyChanged();
        }
    }

    public const double MaxGroupSize = 20000;

    // ---- Note ----

    /// <summary>A Markdown note (plain WPF, no process) instead of a terminal.</summary>
    public bool IsNote { get; init; }

    [ObservableProperty]
    public partial string NoteText { get; set; } = "";

    /// <summary>The note shows its Markdown source in an editor rather than rendered.</summary>
    [ObservableProperty]
    public partial bool IsEditingNote { get; set; }

    /// <summary>A terminal (not a note or a web preview).</summary>
    public bool IsTerminal => !IsNote && !IsBrowser && !IsGroup;

    public void ToggleNoteTask(int line) => NoteText = Services.NoteMarkdown.ToggleTask(NoteText, line);

    // ---- Web preview ----

    /// <summary>A web preview node (WebView2) instead of a terminal.</summary>
    public bool IsBrowser { get; init; }

    /// <summary>The preview's address, edited in its address bar.</summary>
    [ObservableProperty]
    public partial string? Url { get; set; }

    /// <summary>
    /// A terminal: the last local web address it printed (a dev server's <c>http://localhost:3000</c>), offered as
    /// "Preview" in its header; <c>null</c> until one shows up.
    /// </summary>
    [ObservableProperty]
    public partial string? PreviewUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Bounds))]
    public partial Point Location { get; set; }

    /// <summary>Outer bounds of the node on the canvas (including the header).</summary>
    public Rect Bounds => IsGroup ? new(Location, new Size(Width, Height)) : new(Location, new Size(Width, Height + ChromeHeight));

    /// <summary>Changes the size by the given amount; min/max limits apply.</summary>
    public void ResizeBy(double dx, double dy)
    {
        Width = Math.Clamp(Width + dx, MinWidth, MaxSize);
        Height = Math.Clamp(Height + dy, MinHeight, MaxSize);
    }

    [ObservableProperty]
    public partial NodeStatus Status { get; set; }

    /// <summary>Short status text for the header, e.g. "Needs you · Bash"; <c>null</c> when there's nothing to say.</summary>
    [ObservableProperty]
    public partial string? StatusText { get; set; }

    /// <summary>The agent is asking a yes/no tool permission, which the header's Allow/Deny buttons can answer.</summary>
    [ObservableProperty]
    public partial bool AwaitsPermission { get; set; }

    /// <summary>
    /// The agent's conversation (Claude Code session id). Chosen when the node is created and resumed on the next
    /// launch; follows the agent's events, so a <c>/clear</c> moves the node to the new conversation.
    /// </summary>
    [ObservableProperty]
    public partial string? SessionId { get; set; }

    private AgentStatus _agent = AgentStatus.Idle;

    /// <summary>Which agent runs in the node (<c>claude</c>, <c>codex</c>, <c>gemini</c>), from its command line; empty otherwise.</summary>
    public string? AgentKind => _agentKind ??=
        (AgentExecutable != null ? ScreenRules.AgentOfExecutable(AgentExecutable) : ScreenRules.AgentOf(CommandLine)) ?? "";

    /// <summary>A WSL node's program (its command line is wsl.exe's): which agent it is, see <see cref="AgentKind"/>.</summary>
    public string? AgentExecutable { get; init; }

    /// <summary>A WSL node's distro (<c>null</c>: the default one); turns the agent's Linux paths into Windows ones.</summary>
    public string? Distro { get; init; }

    /// <summary>The machine a remote node runs on, as ssh is given it (<see cref="TerminalProfile.Ssh"/>); <c>null</c> for a local node.</summary>
    public string? SshDestination { get; init; }

    /// <summary>Runs on another machine over SSH: its files, transcripts and git aren't on this computer.</summary>
    public bool IsRemote => SshDestination != null;

    /// <summary>
    /// The transcript as Windows can read it: a WSL agent reports a Linux path, read through <c>\\wsl.localhost</c>;
    /// <c>null</c> if unknown (or in the default distro, whose name isn't known).
    /// </summary>
    public string? ReadableTranscriptPath => TranscriptPath is not { } p ? null
        : !p.StartsWith('/') ? p
        : Distro is { } d ? WslLauncher.ToUncPath(d, p) : null;
    private string? _agentKind;

    /// <summary>
    /// What Allow types into the terminal: the "Yes" row's key. Claude Code: <c>1</c>; Codex: <c>y</c>;
    /// Gemini CLI and OpenCode: Enter (their first choice, "Allow once", is highlighted); Antigravity: <c>y</c>;
    /// Qwen Code: <c>1</c>. Deny is Escape for all.
    /// </summary>
    public string AllowKey => _allowKey ?? AgentKind switch { "codex" or "antigravity" => "y", "gemini" or "opencode" => "\r", _ => "1" };
    private string? _allowKey;

    /// <summary>Updates the status from the program's own OSC 7501 report.</summary>
    public void ApplyProgramStatus(ProgramStatusReport report)
    {
        _reports = true;
        if (report.App == "codex") _allowKey = "y";
        if (AgentStatusReducer.FromReport(report) is { } s) SetAgentStatus(s);
    }

    /// <summary>The agent integration reporting through <c>KovanLaunch node …</c> (docs/add-kovan-support.md), if any.</summary>
    public ReportedAgent ReportedAgent { get; } = new();

    /// <summary>The name the reporting agent gave; <c>null</c> when none holds the node.</summary>
    [ObservableProperty]
    public partial string? ReportedAgentName { get; private set; }

    /// <summary>Applies an agent's own report; an agent that goes from working to idle has finished, shown as done.</summary>
    public AgentReportOutcome ApplyAgentReport(AgentReport report)
    {
        var before = ReportedAgent.Status;
        var outcome = ReportedAgent.Apply(report);
        if (outcome != AgentReportOutcome.Applied) return outcome;
        ReportedAgentName = ReportedAgent.Agent;
        if (report.Kind == AgentReportKind.Release)
        {
            ReleaseReportedAgent();
            return outcome;
        }
        if (ReportedAgent.Status is { } s && report.Kind == AgentReportKind.State)
        {
            _reports = true;
            SetAgentStatus(s == AgentStatus.Idle && before?.Status is NodeStatus.Working or NodeStatus.Done ? new AgentStatus(NodeStatus.Done) : s);
        }
        return outcome;
    }

    /// <summary>The reporting agent quit (or its process ended): back to a plain terminal.</summary>
    public void ReleaseReportedAgent()
    {
        ReportedAgent.Release();
        ReportedAgentName = null;
        _reports = false;
        SetAgentStatus(AgentStatus.Idle);
    }

    /// <summary>Updates the status from an agent event (see <see cref="AgentStatusReducer"/>).</summary>
    public void ApplyAgentEvent(AgentEvent e)
    {
        _reports = true;
        if (e.SessionId != null) SessionId = e.SessionId;
        if (e.TranscriptPath != null) TranscriptPath = e.TranscriptPath;
        if (e.AgentId != null)
        {
            if (e.Name == "SubagentStart") _subagents[e.AgentId] = e.AgentType is { Length: > 0 } t ? t : "agent";
            else if (e.Name == "SubagentStop") _subagents.Remove(e.AgentId);
            SubagentsText = DescribeSubagents(_subagents.Values);
        }
        // A new conversation starts without subagents (e.g. after /clear)
        if (e.Name == "SessionStart" && _subagents.Count > 0)
        {
            _subagents.Clear();
            SubagentsText = null;
        }
        SetAgentStatus(AgentStatusReducer.Apply(_agent, e));
    }

    // ---- Agents panel ----

    /// <summary>The conversation's transcript file, from the agent's events.</summary>
    public string? TranscriptPath { get; private set; }

    /// <summary>Context the agent's conversation uses, e.g. "ctx 65k"; <c>null</c> until known.</summary>
    [ObservableProperty]
    public partial string? ContextText { get; private set; }

    /// <summary>How full the context window is: amber from 75 %, red from 90 % (Claude Code compacts near the end).</summary>
    [ObservableProperty]
    public partial ContextLevel ContextLevel { get; private set; }

    public void SetContextTokens(long? tokens)
    {
        ContextText = tokens is { } t ? $"ctx {TranscriptUsage.Format(t)}" : null;
        ContextLevel = tokens is { } n ? LevelOf(n, ContextWindow(n, LaunchCommandLine ?? CommandLine, Model)) : ContextLevel.Normal;
    }

    public const long StandardContextWindow = 200_000;
    public const long LargeContextWindow = 1_000_000;

    /// <summary>
    /// The model's context window: 1M when the model asks for it (<c>[1m]</c>) or the context already went past the
    /// standard 200k, which only a 1M model can do; 200k otherwise.
    /// </summary>
    public static long ContextWindow(long tokens, string? commandLine, string? model) =>
        tokens > StandardContextWindow
        || (commandLine?.Contains("[1m]", StringComparison.OrdinalIgnoreCase) ?? false)
        || (model?.Contains("[1m]", StringComparison.OrdinalIgnoreCase) ?? false)
            ? LargeContextWindow
            : StandardContextWindow;

    public static ContextLevel LevelOf(long tokens, long window) =>
        tokens >= window * 0.9 ? ContextLevel.Full : tokens >= window * 0.75 ? ContextLevel.High : ContextLevel.Normal;

    private readonly Dictionary<string, string> _subagents = new();

    /// <summary>Running subagents, e.g. "2 subagents: Explore, Plan"; <c>null</c> when none.</summary>
    [ObservableProperty]
    public partial string? SubagentsText { get; private set; }

    public static string? DescribeSubagents(IEnumerable<string> types)
    {
        var list = types.ToList();
        if (list.Count == 0) return null;
        var names = string.Join(", ", list.GroupBy(t => t).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));
        return list.Count == 1 ? $"1 subagent: {names}" : $"{list.Count} subagents: {names}";
    }

    /// <summary>
    /// Panel grouping: the working folder's name; for a worktree, its repository's, so all agents on one repository
    /// stay together.
    /// </summary>
    public string GroupName => (Worktree?.RepoRoot ?? WorkingDirectory) is { Length: > 0 } dir
        ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir))) is { Length: > 0 } name ? name : dir
        : "(no folder)";

    /// <summary>
    /// The project a terminal works in, for its color (<see cref="Views.ProjectColors"/>): the repository of a worktree,
    /// else the working folder; <c>null</c> for notes, groups, previews and terminals without a folder.
    /// </summary>
    public string? ProjectKey => IsTerminal && (Worktree?.RepoRoot ?? WorkingDirectory) is { Length: > 0 } dir
        ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)).ToLowerInvariant()
        : null;

    /// <summary>Panel order within a group: waiting first, then working, then the rest.</summary>
    public int StatusOrder => Status switch
    {
        NodeStatus.Waiting => 0,
        NodeStatus.Working => 1,
        NodeStatus.Error => 2,
        _ => 3,
    };

    /// <summary>When the node last started waiting for the user; "go to waiting" visits the longest wait first.</summary>
    public DateTime WaitingSince { get; private set; }

    partial void OnStatusChanged(NodeStatus value)
    {
        if (value == NodeStatus.Waiting) WaitingSince = DateTime.UtcNow;
        OnPropertyChanged(nameof(StatusOrder));
    }

    /// <summary>
    /// Panel order of the node's folder group: its busiest node's <see cref="StatusOrder"/>, so projects with something
    /// waiting come first, then those at work, then idle ones (set by <c>MainViewModel</c>).
    /// </summary>
    [ObservableProperty]
    public partial int GroupOrder { get; set; } = 3;

    /// <summary>
    /// The prompt was answered. Allowed: the agent carries on. Otherwise (or unknown, when the user answered in the
    /// terminal) it's idle: a refusal sends no event, and an approval is followed by PostToolUse, which sets Working.
    /// </summary>
    public void PromptAnswered(bool allowed)
    {
        if (Status != NodeStatus.Waiting) return;
        // The prompt is gone; the next screen read says what's there now
        if (_screen?.Status == NodeStatus.Waiting) _screen = null;
        SetAgentStatus(allowed ? new AgentStatus(NodeStatus.Working) : AgentStatus.Idle);
    }

    // ---- Where the status comes from ----

    /// <summary>Has the agent reported anything itself (hooks, OSC 7501)? Until then the screen decides.</summary>
    private bool _reports;
    /// <summary>The latest screen rule result (see <see cref="ScreenRules"/>); <c>null</c> = no opinion.</summary>
    private AgentStatus? _screen;

    /// <summary>The bottom of the terminal screen was read and matched against the screen rules.</summary>
    public void ApplyScreen(AgentStatus? screen)
    {
        // An agent with no other source going from working to idle has finished: show it as done
        if (!_reports && screen == AgentStatus.Idle && _screen?.Status == NodeStatus.Working) screen = new AgentStatus(NodeStatus.Done);
        else if (!_reports && screen == AgentStatus.Idle && _screen?.Status == NodeStatus.Done) screen = _screen;
        if (screen == _screen) return;
        _screen = screen;
        Show();
    }

    private void SetAgentStatus(AgentStatus s)
    {
        _agent = s;
        Show();
    }

    private void Show()
    {
        var s = Combine(_agent, _screen, _reports);
        Status = s.Status;
        StatusText = AgentStatusReducer.Describe(s);
        AwaitsPermission = s.AwaitsPermission;
    }

    /// <summary>
    /// What the node shows. The agent's own reports win, except that a prompt seen on screen which they didn't report
    /// (a folder trust question, say) still shows as waiting; an agent that reports nothing is shown from its screen.
    /// </summary>
    public static AgentStatus Combine(AgentStatus reported, AgentStatus? screen, bool agentReports)
    {
        if (screen is { Status: NodeStatus.Waiting } && reported.Status != NodeStatus.Waiting) return screen;
        return agentReports ? reported : screen ?? reported;
    }

    public NodeState ToState() => new()
    {
        Id = Id,
        WorkspaceId = WorkspaceId,
        ProfileId = ProfileId,
        Title = Title,
        TitleSetByUser = TitleSetByUser,
        ClaudeCustomTitle = _seenCustomTitle,
        ClaudeAiTitle = _seenAiTitle,
        CommandLine = CommandLine,
        SessionId = SessionId,
        Model = Model,
        Worktree = Worktree,
        Url = IsBrowser ? Url : null,
        Note = IsNote ? NoteText : null,
        Group = IsGroup,
        Color = Color,
        WorkingDirectory = WorkingDirectory,
        Wsl = IsWsl,
        Ssh = SshDestination,
        Persistent = IsPersistent,
        ReportedResume = ReportedAgent.Resume,
        OpenedBy = OpenedBy,
        OpenedByName = OpenedByName,
        X = Location.X,
        Y = Location.Y,
        Width = Width,
        Height = Height,
    };

    public static TerminalNodeViewModel FromState(NodeState s, string? commandLine = null, string? startError = null, string? launchCommandLine = null,
        TerminalProfile? profile = null) => new()
    {
        AgentExecutable = profile is { Wsl: true } or { Ssh: not null } ? profile.Executable : null,
        Distro = profile is { Wsl: true, Distro.Length: > 0 } ? profile.Distro : null,
        SshDestination = profile != null ? profile.Ssh : s.Ssh is { } ssh && SshMachine.IsValidDestination(ssh) ? ssh : null,
        ExtraEnvironment = profile?.Environment,
        Id = s.Id,
        WorkspaceId = s.WorkspaceId ?? Guid.Empty,
        ProfileId = s.ProfileId,
        Title = s.Title,
        TitleSetByUser = s.TitleSetByUser,
        _seenCustomTitle = s.ClaudeCustomTitle,
        _seenAiTitle = s.ClaudeAiTitle,
        CommandLine = commandLine ?? s.CommandLine,
        LaunchCommandLine = launchCommandLine,
        SessionId = s.SessionId,
        Model = s.Model,
        Worktree = s.Worktree,
        IsBrowser = s.Url != null,
        IsNote = s.Note != null,
        IsGroup = s.Group,
        NoteText = s.Note ?? "",
        Url = s.Url,
        Color = s.Color,
        WorkingDirectory = s.WorkingDirectory,
        IsWsl = s.Wsl,
        IsPersistent = s.Persistent,
        OpenedBy = s.OpenedBy,
        OpenedByName = s.OpenedByName,
        StartError = startError,
        Location = new Point(s.X, s.Y),
        // Size may be 0 in old/incomplete saves
        Width = s.Width > 0 ? Math.Clamp(s.Width, MinWidth, s.Group ? MaxGroupSize : MaxSize) : DefaultWidth,
        Height = s.Height > 0 ? Math.Clamp(s.Height, MinHeight, s.Group ? MaxGroupSize : MaxSize) : DefaultHeight,
    };
}

/// <summary>How full an agent's context window is (<see cref="TerminalNodeViewModel.ContextLevel"/>).</summary>
public enum ContextLevel { Normal, High, Full }
