using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.Services.Mesh;

namespace KovanTerm.ViewModels;

/// <summary>The canvas side of the mesh's node tools (#157): agents open, drive, read and close terminals.</summary>
public partial class MainViewModel
{
    /// <summary>How long typing into a terminal waits for it to come up (a new node is created on the next layout).</summary>
    public static readonly TimeSpan TerminalStartWait = TimeSpan.FromSeconds(20);

    // Read by the MCP server on socket threads: replaced as a whole, never changed in place
    private volatile IReadOnlyList<MeshNode> _meshNodes = [];
    private readonly ConcurrentDictionary<Guid, NodeOutput> _outputs = new();
    /// <summary>Nodes an agent opened: never started without permission prompts (<see cref="SkipsPermissions"/>).</summary>
    private readonly HashSet<Guid> _openedByAgent = [];
    // The node tools' settings, read on the UI thread when Kovan starts and when Settings saves; read by the MCP server
    private volatile MeshNodePolicy _meshPolicy = MeshNodePolicy.Off;
    // Moving and resizing nodes changes which group frame they're in: the scope is refreshed once things settle
    private System.Windows.Threading.DispatcherTimer? _meshLayoutTimer;

    /// <summary>Reads the node tools' settings again (Settings saved). Fails closed: unreadable settings turn them off.</summary>
    public void RefreshMeshPolicy() => _meshPolicy = _settings.TryLoad(out var s)
        ? new MeshNodePolicy(s.MeshNodeTools, s.MeshWriteToAnyNode, Math.Max(0, s.MeshMaxOpenNodes), s.MeshReadAnyTerminal)
        : MeshNodePolicy.Off;

    /// <summary>A node moved or was resized: its group frame may have changed.</summary>
    private void ScheduleMeshLayoutUpdate()
    {
        if (_meshLayoutTimer == null)
        {
            _meshLayoutTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(300),
            };
            _meshLayoutTimer.Tick += (_, _) =>
            {
                _meshLayoutTimer.Stop();
                UpdateMeshAgents();
            };
        }
        _meshLayoutTimer.Stop();
        _meshLayoutTimer.Start();
    }

    /// <summary>Reads a terminal's visible screen (set by the view, which owns the terminals).</summary>
    public Func<TerminalNodeViewModel, Task<string?>>? ReadScreen { get; set; }

    /// <summary>The canvas as the mesh server sees it.</summary>
    public IMeshCanvas MeshCanvas => _meshCanvas ??= new MeshCanvasAdapter(this);
    private MeshCanvasAdapter? _meshCanvas;

    /// <summary>
    /// The terminal of <paramref name="node"/> has started: its output is kept from now on, for agents to read (the view
    /// appends to it). Called on the UI thread.
    /// </summary>
    public NodeOutput OutputFor(TerminalNodeViewModel node)
    {
        if (_outputs.TryGetValue(node.Id, out var output)) return output;
        output = _outputs.GetOrAdd(node.Id, _ => new NodeOutput());
        // It can take input now
        UpdateMeshAgents();
        return output;
    }

    private void ForgetOutput(TerminalNodeViewModel node) => _outputs.TryRemove(node.Id, out _);

    private event Action? MeshChanged;

    private void UpdateMeshNodes()
    {
        var groups = Nodes.Where(n => n.IsGroup).ToList();
        _meshNodes = Nodes.Where(n => n.IsTerminal).Select(n => new MeshNode(n.Id, MeshName(n), n.WorkspaceId, n.ProjectKey,
                n.WorkingDirectory, GroupOf(n, groups)?.Id, n.AgentKind is { Length: > 0 }, n.Status, n.OpenedBy, n.IsWsl,
                CanTakeInput(n)))
            .ToList();
        MeshChanged?.Invoke();
    }

    /// <summary>The smallest group frame the node lies in, on its workspace.</summary>
    private static TerminalNodeViewModel? GroupOf(TerminalNodeViewModel n, IEnumerable<TerminalNodeViewModel> groups) =>
        groups.Where(g => g.WorkspaceId == n.WorkspaceId && g.Bounds.Contains(n.Bounds)).MinBy(g => g.Width * g.Height);

    private bool CanTakeInput(TerminalNodeViewModel n) => !n.IsDormant && !n.IsStarting && !n.HasStartError && _outputs.ContainsKey(n.Id);

    /// <summary>The shell a spawned terminal gets when the agent names no profile: PowerShell 7, Windows PowerShell or cmd.</summary>
    private static readonly string[] DefaultShells = ["pwsh", "powershell", "cmd"];

    /// <summary>
    /// Opens a terminal for an agent: next to it on its workspace, marked as opened by it. Unlike the New terminal
    /// command it doesn't become the current node and nothing focuses it, so the user's typing and the canvas stay put
    /// (#35).
    /// </summary>
    public TerminalNodeViewModel SpawnForAgent(MeshNode caller, MeshSpawn request)
    {
        var opener = Nodes.FirstOrDefault(n => n.Id == caller.Id) ?? throw new MeshException("This terminal isn't on the canvas any more.");
        if (!Directory.Exists(request.Folder)) throw new MeshException($"The folder {request.Folder} doesn't exist.");
        // Checked again here, on the UI thread: two calls at once both passed the server's check
        MeshServer.CheckOpenLimits(_meshNodes, opener.Id, _meshPolicy);
        TerminalProfile profile;
        if (request.Profile is { } wanted)
        {
            profile = _profiles.FirstOrDefault(p => p.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                      ?? _profiles.FirstOrDefault(p => p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                      ?? throw new MeshException($"No profile '{wanted}'. Profiles: {string.Join(", ", _profiles.Where(p => !p.Wsl).Select(p => p.Id))}.");
            if (profile.Wsl) throw new MeshException("WSL profiles can't be opened by agents yet.");
        }
        else
            profile = DefaultShells.Select(id => _profiles.FirstOrDefault(p => p.Id == id)).OfType<TerminalProfile>().FirstOrDefault(p => Resolve(p) != null)
                      ?? throw new MeshException("No shell found (pwsh, powershell or cmd).");
        if (Resolve(profile) is not { } path) throw new MeshException($"{profile.Name} isn't installed ('{profile.Executable}' not found).");
        if (request.Command != null && ScreenRules.AgentOfExecutable(path) != null)
            throw new MeshException($"'command' is for shells; {profile.Name} is an agent. Open it, then give it a prompt with node_run.");
        // A helper never asks less than the agent that opens it
        if (ScreenRules.AgentOfExecutable(path) != null && PermissionBypass.SkipsPrompts(profile.Arguments) && !PermissionBypass.SkipsPrompts(opener.LaunchCommandLine ?? opener.CommandLine))
            throw new MeshException($"{profile.Name} runs without permission prompts and you don't, so you can't open it.");

        var title = MeshServer.CleanTitle(request.Title ?? (request.Command is { } c ? c.Length > 40 ? c[..40] + "…" : c : null));
        // Known before its command is built, so the folder settings can't start it without prompts
        var id = Guid.NewGuid();
        _openedByAgent.Add(id);
        var node = CreateNode(profile, path, request.Folder, opener.Location, title: title, nodeId: id);
        node.OpenedBy = opener.Id;
        node.OpenedByName = MeshName(opener);
        node.WorkspaceId = opener.WorkspaceId;
        // To the right of the agent, or the nearest free spot; the viewport doesn't matter (and doesn't move)
        var workspace = Workspaces.FirstOrDefault(w => w.Id == opener.WorkspaceId) ?? ActiveWorkspace;
        node.Location = FreeSpot(node, workspace, opener.Location + new Vector(opener.Width + NodePlacement.Gap, 0), null);
        node.IsInActiveWorkspace = node.WorkspaceId == ActiveWorkspace.Id;
        node.OtherWorkspaceName = node.IsInActiveWorkspace ? null : workspace.Name;
        PinCursorChat(node, profile, path);
        Nodes.Add(node);
        UsageStats.Count(UsageStats.NodeEvent(node.AgentKind, node.IsNote, node.IsBrowser, node.IsGroup, node.ProfileId));
        StatusLog($"{opener.Title} opened {node.Title} ({profile.Id}) in {request.Folder}");
        if (request.Command is { } command) _ = WriteWhenReadyAsync(node.Id, command + "\r");
        UpdateMeshAgents();
        return node;
    }

    /// <summary>Types into a node's terminal once it's up; <c>false</c> if it didn't come up in time or is gone.</summary>
    private async Task<bool> WriteWhenReadyAsync(Guid id, string text)
    {
        var deadline = DateTime.UtcNow + TerminalStartWait;
        while (true)
        {
            var node = Nodes.FirstOrDefault(n => n.Id == id);
            if (node == null || node.HasStartError) return false;
            if (CanTakeInput(node))
            {
                TerminalInputRequested?.Invoke(node, text);
                return true;
            }
            if (DateTime.UtcNow > deadline) return false;
            await Task.Delay(100);
        }
    }

    /// <summary>
    /// <see cref="IMeshCanvas"/> over the view model: reads the snapshot from any thread, runs changes on the UI thread.
    /// </summary>
    private sealed class MeshCanvasAdapter : IMeshCanvas
    {
        private readonly MainViewModel _vm;

        public MeshCanvasAdapter(MainViewModel vm)
        {
            _vm = vm;
            vm.MeshChanged += () => Changed?.Invoke();
        }

        public IReadOnlyList<MeshNode> Nodes => _vm._meshNodes;

        public MeshNodePolicy Policy => _vm._meshPolicy;

        public event Action? Changed;

        public async Task<MeshNode> SpawnAsync(MeshNode caller, MeshSpawn request)
        {
            var node = await OnUi(() => Task.FromResult(_vm.SpawnForAgent(caller, request)));
            return _vm._meshNodes.FirstOrDefault(n => n.Id == node.Id) ?? throw new MeshException("The terminal closed right away.");
        }

        public Task<bool> WriteAsync(Guid node, string text) => OnUi(() => _vm.WriteWhenReadyAsync(node, text));

        public Task<string?> ReadScreenAsync(Guid node) => OnUi(() =>
            _vm.Nodes.FirstOrDefault(n => n.Id == node) is { } n && _vm.ReadScreen is { } read ? read(n) : Task.FromResult<string?>(null));

        public NodeOutput? OutputOf(Guid node) => _vm._outputs.TryGetValue(node, out var o) ? o : null;

        public Task CloseAsync(Guid node) => OnUi(() =>
            _vm.Nodes.FirstOrDefault(n => n.Id == node) is { } n
                ? _vm.CloseNodeAsync(n, askForNote: false, worktreeChoice: WorktreeCloseChoice.Keep)
                : Task.CompletedTask);

        private async Task<T> OnUi<T>(Func<Task<T>> action) =>
            _vm._dispatcher.CheckAccess() ? await action() : await await _vm._dispatcher.InvokeAsync(action);

        private async Task OnUi(Func<Task> action)
        {
            if (_vm._dispatcher.CheckAccess()) await action();
            else await await _vm._dispatcher.InvokeAsync(action);
        }
    }
}
