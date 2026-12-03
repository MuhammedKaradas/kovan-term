using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.Services.Mesh;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

/// <summary>The mesh's node tools (#157): agents open, drive, read and wait on terminals.</summary>
public sealed class MeshNodeToolsTests
{
    private static readonly Guid Workspace = Guid.NewGuid(), OtherWorkspace = Guid.NewGuid(), Group = Guid.NewGuid();
    private static readonly Guid Me = Guid.NewGuid(), Peer = Guid.NewGuid(), UserShell = Guid.NewGuid(), Elsewhere = Guid.NewGuid(),
        OtherProject = Guid.NewGuid(), Grouped = Guid.NewGuid();
    private const string Shop = @"C:\shop", ShopKey = @"c:\shop";

    /// <summary>A canvas in memory: what the server asked for is recorded.</summary>
    private sealed class FakeCanvas : IMeshCanvas
    {
        private readonly object _lock = new();
        private readonly List<MeshNode> _nodes = [];
        public readonly Dictionary<Guid, NodeOutput> Outputs = new();
        public readonly List<(Guid Node, string Text)> Written = [];
        public string? Screen;

        public IReadOnlyList<MeshNode> Nodes
        {
            get { lock (_lock) return _nodes.ToList(); }
        }

        public MeshNodePolicy Policy { get; set; } = new();
        public event Action? Changed;

        public void Add(MeshNode n)
        {
            lock (_lock) _nodes.Add(n);
            Outputs[n.Id] = new NodeOutput();
        }

        public void SetStatus(Guid id, NodeStatus status)
        {
            lock (_lock)
            {
                var i = _nodes.FindIndex(n => n.Id == id);
                _nodes[i] = _nodes[i] with { Status = status };
            }
            Changed?.Invoke();
        }

        public Task<MeshNode> SpawnAsync(MeshNode caller, MeshSpawn request)
        {
            var id = Guid.NewGuid();
            var node = new MeshNode(id, $"{request.Title ?? request.Command ?? "PowerShell"} ({id.ToString("N")[..4]})", caller.WorkspaceId,
                caller.ProjectKey, request.Folder, null, false, NodeStatus.Idle, caller.Id);
            Add(node);
            if (request.Command != null) Written.Add((id, request.Command + "\r"));
            return Task.FromResult(node);
        }

        public Task<bool> WriteAsync(Guid node, string text)
        {
            lock (_lock) Written.Add((node, text));
            return Task.FromResult(true);
        }

        public Task<string?> ReadScreenAsync(Guid node) => Task.FromResult(Screen);
        public NodeOutput? OutputOf(Guid node) => Outputs.GetValueOrDefault(node);

        public Task CloseAsync(Guid node)
        {
            lock (_lock) _nodes.RemoveAll(n => n.Id == node);
            Changed?.Invoke();
            return Task.CompletedTask;
        }
    }

    private static (MeshServer Server, FakeCanvas Canvas) Create(MeshNodePolicy? policy = null)
    {
        var canvas = new FakeCanvas { Policy = policy ?? new MeshNodePolicy() };
        canvas.Add(new MeshNode(Me, "Claude Code (meme)", Workspace, ShopKey, Shop, Group, true, NodeStatus.Working, null));
        canvas.Add(new MeshNode(Peer, "Codex (peer)", Workspace, ShopKey, Shop, null, true, NodeStatus.Working, null));
        canvas.Add(new MeshNode(UserShell, "PowerShell (user)", Workspace, ShopKey, Shop, null, false, NodeStatus.Idle, null));
        canvas.Add(new MeshNode(Elsewhere, "Shop server (else)", OtherWorkspace, ShopKey, Shop, null, false, NodeStatus.Idle, null));
        canvas.Add(new MeshNode(OtherProject, "Blog shell (blog)", Workspace, @"c:\blog", @"C:\blog", null, false, NodeStatus.Idle, null));
        canvas.Add(new MeshNode(Grouped, "Docs shell (docs)", Workspace, @"c:\docs", @"C:\docs", Group, false, NodeStatus.Idle, null));
        IReadOnlyList<MeshAgent> agents = [new(Me, "Claude Code (meme)", Shop, null, "working"), new(Peer, "Codex (peer)", Shop, null, "working")];
        return (new MeshServer(new MeshBoard(), () => agents, canvas), canvas);
    }

    private static async Task<(string Text, bool IsError)> Call(MeshServer server, string tool, JsonObject? args = null, Guid? caller = null)
    {
        var result = (await MeshTests.Call(server, caller ?? Me, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() }))["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    private static async Task<string> Ok(MeshServer server, string tool, JsonObject? args = null, Guid? caller = null)
    {
        var (text, isError) = await Call(server, tool, args, caller);
        Assert.False(isError, text);
        return text;
    }

    private static async Task<string> Refused(MeshServer server, string tool, JsonObject? args = null, Guid? caller = null)
    {
        var (text, isError) = await Call(server, tool, args, caller);
        Assert.True(isError, text);
        return text;
    }

    [Fact]
    public async Task Tools_AreListed_OnlyWhileTurnedOn()
    {
        var (server, canvas) = Create();
        var tools = (await MeshTests.Call(server, Me, "tools/list"))["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.Superset(new HashSet<string> { "node_list", "node_spawn", "node_run", "node_read", "node_wait_output", "agent_wait", "node_close", "send_message" },
            tools.ToHashSet());
        Assert.Contains("node_spawn", (string)(await MeshTests.Call(server, Me, "initialize"))["result"]!["instructions"]!);

        canvas.Policy = new MeshNodePolicy(Enabled: false);
        tools = (await MeshTests.Call(server, Me, "tools/list"))["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.DoesNotContain("node_spawn", tools);
        Assert.Contains("turned the node tools off", await Refused(server, "node_read", new JsonObject { ["node"] = "Codex" }));
    }

    [Fact]
    public async Task List_ShowsOnlyWhatTheCallerReaches()
    {
        var (server, _) = Create();
        var list = await Ok(server, "node_list");
        Assert.Contains("Codex (peer): agent, working", list);
        Assert.Contains("PowerShell (user): terminal", list);
        Assert.Contains("Docs shell (docs)", list); // same group frame, other project
        Assert.DoesNotContain("Shop server", list); // other workspace
        Assert.DoesNotContain("Blog shell", list); // other project, not in the group
        Assert.DoesNotContain("you can type", list); // nothing opened yet, writing elsewhere not allowed
        Assert.Contains("You have 0 terminal(s) open; you may have 4.", list);
    }

    [Fact]
    public async Task Spawn_OpensNextToTheCaller_InItsProject_UpToTheLimit()
    {
        var (server, canvas) = Create(new MeshNodePolicy(MaxOpenNodes: 2));
        var text = await Ok(server, "node_spawn", new JsonObject { ["command"] = "npm run dev", ["folder"] = "web" });
        Assert.Contains(@"in C:\shop\web, running: npm run dev", text);
        var spawned = canvas.Nodes.Single(n => n.OpenedBy == Me);
        Assert.Equal((@"C:\shop\web", Workspace), (spawned.Folder, spawned.WorkspaceId));
        Assert.Contains("npm run dev (", spawned.Name);

        Assert.Contains("outside your project", await Refused(server, "node_spawn", new JsonObject { ["folder"] = @"C:\Windows" }));
        Assert.Contains("outside your project", await Refused(server, "node_spawn", new JsonObject { ["folder"] = @"..\blog" }));
        await Ok(server, "node_spawn", new JsonObject { ["folder"] = @"C:\shop\api" });
        Assert.Contains("limit is 2", await Refused(server, "node_spawn"));
        Assert.Contains("opened by you", await Ok(server, "node_list"));
    }

    [Fact]
    public void SpawnFolder_StaysInTheFolderOrTheRepository()
    {
        var worktree = new MeshNode(Me, "a", Workspace, @"c:\repo", @"C:\repo\.worktrees\feat", null, true, NodeStatus.Idle, null);
        Assert.Equal(@"C:\repo\.worktrees\feat", MeshServer.SpawnFolder(worktree, null));
        Assert.Equal(@"C:\repo\.worktrees\feat\src", MeshServer.SpawnFolder(worktree, "src"));
        Assert.Equal(@"C:\repo\docs", MeshServer.SpawnFolder(worktree, @"C:\repo\docs")); // the repository the worktree belongs to
        Assert.Throws<MeshException>(() => MeshServer.SpawnFolder(worktree, @"C:\repository"));
        Assert.Throws<MeshException>(() => MeshServer.SpawnFolder(worktree, @"..\..\..\other"));
    }

    [Fact]
    public async Task Run_OnlyIntoNodesTheCallerOpened_UnlessAllowed()
    {
        var (server, canvas) = Create();
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "tests" });
        var mine = canvas.Nodes.Single(n => n.OpenedBy == Me);

        await Ok(server, "node_run", new JsonObject { ["node"] = "tests", ["text"] = "dotnet test\nexit" });
        Assert.Equal([(mine.Id, "dotnet test\rexit"), (mine.Id, "\r")], canvas.Written);

        Assert.Contains("didn't open", await Refused(server, "node_run", new JsonObject { ["node"] = "PowerShell (user)", ["text"] = "rm -r *" }));
        Assert.Contains("That's you", await Refused(server, "node_run", new JsonObject { ["node"] = "Claude Code (meme)", ["text"] = "hi" }));
        Assert.Contains("No terminal named", await Refused(server, "node_run", new JsonObject { ["node"] = "Blog shell", ["text"] = "hi" }));
        // Another agent can't drive what this one opened either
        Assert.Contains("didn't open", await Refused(server, "node_run", new JsonObject { ["node"] = "tests", ["text"] = "x" }, Peer));

        canvas.Policy = new MeshNodePolicy(WriteToAnyNode: true);
        canvas.Written.Clear();
        await Ok(server, "node_run", new JsonObject { ["node"] = "codex", ["text"] = "Review \x1b[31msrc/auth" });
        // An agent gets one paste without the escape sequence the caller tried, then Enter
        Assert.Equal([(Peer, "\x1b[200~Review [31msrc/auth\x1b[201~"), (Peer, "\r")], canvas.Written);
        canvas.Written.Clear();
        await Ok(server, "node_run", new JsonObject { ["node"] = "PowerShell (user)", ["interrupt"] = true });
        Assert.Equal([(UserShell, "\x03")], canvas.Written);
    }

    [Fact]
    public async Task Read_TheOutputsLastLines_OrTheScreen()
    {
        var (server, canvas) = Create(new MeshNodePolicy(ReadAnyTerminal: true));
        canvas.Outputs[UserShell].Append("\x1b[32mPS C:\\shop>\x1b[0m npm test\r\n");
        canvas.Outputs[UserShell].Append("\x1b]0;title\x07running 1/3\rrunning 3/3\r\n3 passed\r\n\r\n");
        var read = await Ok(server, "node_read", new JsonObject { ["node"] = "powershell", ["lines"] = 2 });
        Assert.EndsWith("running 3/3\n3 passed", read);
        Assert.DoesNotContain('\x1b', read);

        canvas.Screen = "line 1\r\nline 2\r\n\r\n";
        Assert.EndsWith("line 1\nline 2", await Ok(server, "node_read", new JsonObject { ["node"] = "Codex", ["screen"] = true }));
        Assert.Contains("No terminal named", await Refused(server, "node_read", new JsonObject { ["node"] = "Shop server" }));
    }

    [Fact]
    public async Task WaitOutput_SeesWhatWasPrintedAlready_AndWhatComesLater()
    {
        var (server, canvas) = Create();
        await Ok(server, "node_spawn", new JsonObject { ["command"] = "npm run dev" });
        var dev = canvas.Nodes.Single(n => n.OpenedBy == Me);
        var output = canvas.Outputs[dev.Id];
        output.Append("> vite\r\n\x1b[32m  ready\x1b[0m on port 5173\r\n");
        // Printed before the wait started, after the terminal opened: counts
        Assert.Contains("ready on port 5173", await Ok(server, "node_wait_output", new JsonObject { ["node"] = dev.Name, ["pattern"] = "READY ON PORT" }));

        // new_only: only what comes after the call
        var waiting = Ok(server, "node_wait_output", new JsonObject
        {
            ["node"] = dev.Name, ["pattern"] = @"compiled in \d+ ms", ["regex"] = true, ["new_only"] = true, ["timeout_seconds"] = 10,
        });
        await Task.Delay(150);
        Assert.False(waiting.IsCompleted);
        output.Append("page reload\r\ncompiled in 42 ms\r\n");
        Assert.Contains("compiled in 42 ms", await waiting);
    }

    [Fact]
    public async Task WaitOutput_StartsFromTheLastInput()
    {
        var (server, canvas) = Create();
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "tests" });
        var output = canvas.Outputs[canvas.Nodes.Single(n => n.OpenedBy == Me).Id];
        output.Append("Failed: 1\r\n");
        await Ok(server, "node_run", new JsonObject { ["node"] = "tests", ["text"] = "dotnet test" });
        // The old run's result doesn't answer the new one
        var timedOut = await Ok(server, "node_wait_output", new JsonObject { ["node"] = "tests", ["pattern"] = "Failed", ["timeout_seconds"] = 0.3 });
        Assert.StartsWith("Timed out after 0.3 s", timedOut);
        output.Append("Passed!  - Failed: 0\r\n");
        Assert.Contains("Passed!", await Ok(server, "node_wait_output", new JsonObject { ["node"] = "tests", ["pattern"] = "Failed" }));
    }

    [Fact]
    public async Task Waits_TimeOutCleanly_AndHoldNoThreads()
    {
        var (server, _) = Create(new MeshNodePolicy(ReadAnyTerminal: true));
        ThreadPool.GetAvailableThreads(out var before, out _);
        var watch = Stopwatch.StartNew();
        // Many waits at once: if each held a thread, they'd starve the pool and take far longer than their timeout
        var waits = Enumerable.Range(0, MeshServer.MaxConcurrentWaits).Select(i => i % 2 == 0
            ? Ok(server, "node_wait_output", new JsonObject { ["node"] = "PowerShell (user)", ["pattern"] = "never", ["timeout_seconds"] = 0.5 })
            : Ok(server, "agent_wait", new JsonObject { ["agent"] = "Codex", ["timeout_seconds"] = 0.5 })).ToList();
        var results = await Task.WhenAll(waits);
        Assert.All(results, r => Assert.StartsWith("Timed out after 0.5 s", r));
        Assert.Contains(results, r => r.Contains("is still working"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        ThreadPool.GetAvailableThreads(out var after, out _);
        Assert.True(before - after < 20, $"{before - after} threads still busy");
        // More than that at once are refused, not queued
        var many = Enumerable.Range(0, MeshServer.MaxConcurrentWaits + 1)
            .Select(_ => Call(server, "agent_wait", new JsonObject { ["agent"] = "Codex", ["timeout_seconds"] = 0.3 })).ToList();
        var answers = await Task.WhenAll(many);
        Assert.Contains(answers, a => a.IsError && a.Text.Contains("waits are already running"));
    }

    [Fact]
    public async Task WaitOutput_RejectsABadRegex_AndEndsWhenTheNodeCloses()
    {
        var (server, canvas) = Create();
        Assert.Contains("Not a valid regular expression", await Refused(server, "node_wait_output",
            new JsonObject { ["node"] = "Codex", ["pattern"] = "(", ["regex"] = true }));
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "server" });
        var waiting = Ok(server, "node_wait_output", new JsonObject { ["node"] = "server", ["pattern"] = "ready", ["timeout_seconds"] = 20 });
        await Task.Delay(100);
        await Ok(server, "node_close", new JsonObject { ["node"] = "server" });
        Assert.Contains("was closed", await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AgentWait_ReturnsWhenTheStatusSaysSo()
    {
        var (server, canvas) = Create();
        var idle = Ok(server, "agent_wait", new JsonObject { ["agent"] = "Codex", ["until"] = "idle", ["timeout_seconds"] = 10 });
        await Task.Delay(100);
        canvas.SetStatus(Peer, NodeStatus.Waiting); // blocked isn't idle
        await Task.Delay(100);
        Assert.False(idle.IsCompleted);
        canvas.SetStatus(Peer, NodeStatus.Done);
        Assert.Contains("Codex (peer) is idle (its turn is done)", await idle.WaitAsync(TimeSpan.FromSeconds(5)));

        canvas.SetStatus(Peer, NodeStatus.Working);
        var blocked = Ok(server, "agent_wait", new JsonObject { ["agent"] = "Codex", ["until"] = "blocked", ["timeout_seconds"] = 10 });
        canvas.SetStatus(Peer, NodeStatus.Waiting);
        Assert.Contains("blocked", await blocked.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Contains("isn't an agent", await Refused(server, "agent_wait", new JsonObject { ["agent"] = "PowerShell (user)" }));
        Assert.Contains("That's you", await Refused(server, "agent_wait", new JsonObject { ["agent"] = "Claude Code (meme)" }));
    }

    [Fact]
    public async Task AgentWait_AfterTypingIntoIt_WaitsForItToStartFirst()
    {
        var (server, canvas) = Create(new MeshNodePolicy(WriteToAnyNode: true));
        canvas.SetStatus(Peer, NodeStatus.Idle);
        await Ok(server, "node_run", new JsonObject { ["node"] = "Codex", ["text"] = "Run the tests" });
        var wait = Ok(server, "agent_wait", new JsonObject { ["agent"] = "Codex", ["timeout_seconds"] = 10 });
        await Task.Delay(200);
        Assert.False(wait.IsCompleted); // still idle: it hasn't picked the prompt up yet
        canvas.SetStatus(Peer, NodeStatus.Working);
        await Task.Delay(100);
        Assert.False(wait.IsCompleted);
        canvas.SetStatus(Peer, NodeStatus.Done);
        Assert.Contains("is idle", await wait.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Close_OnlyWhatTheCallerOpened()
    {
        var (server, canvas) = Create();
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "watcher" });
        Assert.Contains("didn't open", await Refused(server, "node_close", new JsonObject { ["node"] = "PowerShell (user)" }));
        Assert.Contains("didn't open", await Refused(server, "node_close", new JsonObject { ["node"] = "watcher" }, Peer));
        Assert.Equal(7, canvas.Nodes.Count);
        await Ok(server, "node_close", new JsonObject { ["node"] = "watcher" });
        Assert.Equal(6, canvas.Nodes.Count);
    }

    [Fact]
    public void Output_StripsEscapes_KeepsTheEnd_AndCountsPositions()
    {
        var output = new NodeOutput(capacity: 20);
        output.Append("0123456789");
        output.Append("abcdefghijklmnop");
        Assert.Equal(26, output.Position);
        Assert.Equal("ghijklmnop", output.RawSince(16));
        Assert.Equal(20, output.RawSince(0).Length); // the start was dropped

        Assert.Equal(["red", "bold"], NodeOutput.ToLines("\x1b[31mred\x1b[0m\r\n\x1b[1mbold"));
        // A repaint moves the cursor instead of printing line breaks
        Assert.Equal(["top", "bottom"], NodeOutput.ToLines("\x1b[1;1Htop\x1b[2;1Hbottom"));
        Assert.Equal(["50%"], NodeOutput.ToLines("10%\r50%"));
        Assert.Equal("ab", NodeOutput.StripEscapes("a\x1b]8;;http://x\x1b\\b\x1b(B"));
        Assert.Equal("ac", NodeOutput.StripEscapes("ab\bc"));
    }

    [Fact]
    public async Task Output_WakesWaiters()
    {
        var output = new NodeOutput();
        var more = output.WhenMoreAsync(CancellationToken.None);
        Assert.False(more.IsCompleted);
        output.Append("x");
        await more.WaitAsync(TimeSpan.FromSeconds(5));
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => output.WhenMoreAsync(cts.Token));
    }

    [Fact]
    public void Match_FindsTheLine_AndRefusesACatastrophicPattern()
    {
        Assert.Equal("Local: http://localhost:5173/", MeshServer.Match(new Regex("localhost:\\d+", RegexOptions.IgnoreCase), "x\r\n  Local: http://localhost:5173/\r\n"));
        Assert.Equal("second", MeshServer.Match(new Regex("^sec", RegexOptions.Multiline), "first\r\nsecond\r\n"));
        Assert.Null(MeshServer.Match(new Regex("absent"), "first\r\nsecond"));
        // Many lines, each a trap: one evaluation with one overall timeout, not one per line
        var raw = string.Concat(Enumerable.Repeat(new string('a', 30) + "!\r\n", 300));
        var watch = Stopwatch.StartNew();
        Assert.Throws<MeshException>(() => MeshServer.Match(new Regex("(a+)+$", RegexOptions.Multiline, TimeSpan.FromMilliseconds(100)), raw));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task WaitOutput_ACatastrophicPatternIsAnError_NotAHang()
    {
        var (server, canvas) = Create();
        canvas.Outputs[Peer].Append(string.Concat(Enumerable.Repeat(new string('a', 40) + "!\r\n", 200)));
        var watch = Stopwatch.StartNew();
        var answer = await Refused(server, "node_wait_output", new JsonObject { ["node"] = "Codex", ["pattern"] = "(a+)+$", ["regex"] = true, ["timeout_seconds"] = 30 });
        Assert.Contains("takes too long", answer);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task UserShells_AreReadOnlyWithTheSetting()
    {
        var (server, canvas) = Create();
        canvas.Outputs[UserShell].Append("SECRET=hunter2\r\n");
        canvas.Outputs[Peer].Append("agent output\r\n");
        Assert.Contains("user's own terminal", await Refused(server, "node_read", new JsonObject { ["node"] = "PowerShell (user)" }));
        Assert.Contains("user's own terminal", await Refused(server, "node_read", new JsonObject { ["node"] = "PowerShell (user)", ["screen"] = true }));
        Assert.Contains("user's own terminal", await Refused(server, "node_wait_output", new JsonObject { ["node"] = "PowerShell (user)", ["pattern"] = "SECRET" }));
        Assert.Contains("PowerShell (user): terminal, you can't read it", await Ok(server, "node_list"));
        // Agents and what the caller opened stay readable
        Assert.Contains("agent output", await Ok(server, "node_read", new JsonObject { ["node"] = "Codex" }));
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "mine" });
        canvas.Outputs[canvas.Nodes.Single(n => n.OpenedBy == Me).Id].Append("built\r\n");
        Assert.Contains("built", await Ok(server, "node_read", new JsonObject { ["node"] = "mine" }));

        canvas.Policy = new MeshNodePolicy(ReadAnyTerminal: true);
        Assert.Contains("SECRET=hunter2", await Ok(server, "node_read", new JsonObject { ["node"] = "PowerShell (user)" }));
    }

    [Fact]
    public async Task SpawnTitle_IsOneLineOfText()
    {
        Assert.Equal("dev server ok", MeshServer.CleanTitle("dev\nserver\x1b ok\r"));
        Assert.Null(MeshServer.CleanTitle(" \n\t "));
        Assert.Equal(60, MeshServer.CleanTitle(new string('x', 100))!.Length);
        var (server, canvas) = Create();
        await Ok(server, "node_spawn", new JsonObject { ["title"] = "evil\r\nPS C:\\> \x1b]0;x\x07title" });
        var name = canvas.Nodes.Single(n => n.OpenedBy == Me).Name;
        Assert.DoesNotContain(name, c => char.IsControl(c));
        Assert.StartsWith("evil PS C:\\> ]0;x title (", name);
    }

    [Fact]
    public void OpenLimit_CountsWholeChains_AndAllAgents()
    {
        var root = Guid.NewGuid();
        var helperAgent = new MeshNode(Guid.NewGuid(), "helper", Workspace, ShopKey, Shop, null, true, NodeStatus.Idle, root);
        List<MeshNode> nodes =
        [
            new(root, "root", Workspace, ShopKey, Shop, null, true, NodeStatus.Idle, null),
            helperAgent,
            new(Guid.NewGuid(), "a", Workspace, ShopKey, Shop, null, false, NodeStatus.Idle, helperAgent.Id),
            new(Guid.NewGuid(), "b", Workspace, ShopKey, Shop, null, false, NodeStatus.Idle, helperAgent.Id),
        ];
        Assert.Equal(root, MeshServer.ChainRoot(nodes, helperAgent.Id));
        Assert.Equal(3, MeshServer.OpenedUnder(nodes, root));
        // The agent the root opened can't get around the root's allowance by opening more itself
        var policy = new MeshNodePolicy(MaxOpenNodes: 3);
        Assert.Throws<MeshException>(() => MeshServer.CheckOpenLimits(nodes, helperAgent.Id, policy));
        Assert.Throws<MeshException>(() => MeshServer.CheckOpenLimits(nodes, root, policy));
        MeshServer.CheckOpenLimits(nodes, root, new MeshNodePolicy(MaxOpenNodes: 4));
        // And all agents together have a cap of their own
        var crowd = Enumerable.Range(0, MeshNodePolicy.MaxAgentOpenedNodes)
            .Select(_ => new MeshNode(Guid.NewGuid(), "n", Workspace, null, null, null, false, NodeStatus.Idle, Guid.NewGuid())).ToList();
        Assert.Contains("Agents have", Assert.Throws<MeshException>(() => MeshServer.CheckOpenLimits(crowd, root, new MeshNodePolicy(MaxOpenNodes: 100))).Message);
    }

    [Theory]
    [InlineData("--permission-mode bypassPermissions", true)]
    [InlineData("--dangerously-skip-permissions", true)]
    [InlineData("--dangerously-bypass-approvals-and-sandbox", true)]
    [InlineData("--yolo", true)]
    [InlineData("-y", true)]
    [InlineData("--approval-mode yolo", true)]
    [InlineData("--model sonnet", false)]
    [InlineData("--permission-mode acceptEdits", false)]
    [InlineData("", false)]
    public void SkipsPrompts(string arguments, bool skips) => Assert.Equal(skips, PermissionBypass.SkipsPrompts(arguments));

    [Fact]
    public void Output_RingKeepsTheNewestText()
    {
        var output = new NodeOutput(capacity: 8);
        output.Append("abcde");
        output.Append("fgh");     // exactly full
        Assert.Equal("abcdefgh", output.RawSince(0));
        output.Append("ijk");     // wraps around
        Assert.Equal("defghijk", output.RawSince(0));
        Assert.Equal("ijk", output.RawSince(8));
        Assert.Equal("", output.RawSince(11));
        output.Append("0123456789ABC"); // longer than the ring
        Assert.Equal("6789ABC", output.RawSince(17));
        Assert.Equal("56789ABC", output.RawSince(0));
        Assert.Equal(24, output.Position);
    }

    [Fact]
    public void Reach_IsTheWorkspaceAndTheProjectOrTheGroup()
    {
        var me = new MeshNode(Me, "me", Workspace, ShopKey, Shop, Group, true, NodeStatus.Idle, null);
        MeshNode Node(Guid ws, string? project, Guid? group = null, Guid? openedBy = null) =>
            new(Guid.NewGuid(), "n", ws, project, null, group, false, NodeStatus.Idle, openedBy);
        Assert.True(MeshServer.Reaches(me, Node(Workspace, @"C:\SHOP")));
        Assert.True(MeshServer.Reaches(me, Node(Workspace, @"c:\docs", Group)));
        Assert.True(MeshServer.Reaches(me, Node(Workspace, null, openedBy: Me)));
        Assert.False(MeshServer.Reaches(me, Node(Workspace, null)));
        Assert.False(MeshServer.Reaches(me, Node(OtherWorkspace, ShopKey)));
        Assert.False(MeshServer.Reaches(me with { ProjectKey = null, GroupId = null }, Node(Workspace, null)));
    }

    [Fact]
    public async Task Skill_CoversEveryNodeTool_AndStopsOutsideKovan()
    {
        var skill = MeshServer.Skill;
        Assert.StartsWith("---\nname: kovan-canvas", skill.Replace("\r\n", "\n"));
        Assert.Contains("KOVAN_ENV", skill);
        Assert.Contains("do nothing", skill);
        var (server, _) = Create();
        var tools = (await MeshTests.Call(server, Me, "tools/list"))["result"]!["tools"]!.AsArray()
            .Select(t => (string)t!["name"]!).Where(n => n.StartsWith("node_") || n == "agent_wait");
        Assert.All(tools, t => Assert.Contains($"`{t}`", skill));
        // Shipped next to the exe as well
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "kovan-skill.md")));
    }

    // ---- The canvas side ----

    [Fact]
    public void SpawnForAgent_PlacesTheNodeNextToTheCaller_WithoutTakingFocusOrMovingTheCanvas()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kovan-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var exe in new[] { "claude.exe", "pwsh.exe" }) File.WriteAllText(Path.Combine(dir, exe), "");
            var store = new WorkspaceStore(Path.Combine(dir, "workspace.json"));
            store.Save(new WorkspaceState
            {
                Nodes = [new NodeState { Title = "Claude", CommandLine = "claude.exe", WorkingDirectory = dir, X = 100, Y = 50, Width = 400, Height = 300 }],
                Viewport = new ViewportState { Zoom = 0.8, X = -20, Y = 30 },
            });
            var resolver = new CommandResolver(path: dir, pathExt: ".exe");
            var vm = new MainViewModel(store, new ProfileStore(Path.Combine(dir, "profiles.json")), resolver, new WslLauncher(resolver, () => ""),
                new NoDialogs(), new SettingsStore(Path.Combine(dir, "settings.json")));
            var agent = vm.Nodes.Single();
            vm.CurrentNode = agent;
            var (zoom, location) = (vm.ViewportZoom, vm.ViewportLocation);

            var caller = vm.MeshCanvas.Nodes.Single();
            Assert.True(caller.IsAgent);
            var spawned = vm.SpawnForAgent(caller, new MeshSpawn(null, "npm run dev", dir, null));

            Assert.Same(agent, vm.CurrentNode);
            Assert.Equal((zoom, location), (vm.ViewportZoom, vm.ViewportLocation));
            Assert.Equal(agent.Location.Y, spawned.Location.Y);
            Assert.True(spawned.Location.X >= agent.Location.X + agent.Width + NodePlacement.Gap);
            Assert.Equal((agent.Id, "pwsh"), (spawned.OpenedBy, spawned.ProfileId));
            Assert.Equal("Opened by " + MainViewModel.MeshName(agent), spawned.OpenedByText);
            Assert.Equal("npm run dev", spawned.Title);
            var node = vm.MeshCanvas.Nodes.Single(n => n.Id == spawned.Id);
            Assert.Equal((agent.Id, false), (node.OpenedBy, node.CanTakeInput)); // its terminal hasn't started (no view in tests)

            // Who opened it is kept across a restart
            var state = spawned.ToState();
            Assert.Equal(agent.Id, TerminalNodeViewModel.FromState(state).OpenedBy);

            Assert.Throws<MeshException>(() => vm.SpawnForAgent(caller, new MeshSpawn("Claude Code", "ls", dir, null)));
            Assert.Throws<MeshException>(() => vm.SpawnForAgent(caller, new MeshSpawn("nope", null, dir, null)));
            var title = vm.SpawnForAgent(caller, new MeshSpawn(null, null, dir, "two\nlines\x07"));
            Assert.Equal("two lines", title.Title);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SpawnForAgent_NeverStartsAHelperWithoutPermissionPrompts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kovan-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "claude.exe"), "");
            var trusted = Path.Combine(dir, "trusted");
            Directory.CreateDirectory(trusted);
            var settingsStore = new SettingsStore(Path.Combine(dir, "settings.json"));
            // The user trusts a subfolder: their own Claude Code starts without prompts there, not in the parent
            settingsStore.Save(new AppSettings { SkipPermissionsFolders = [trusted] });
            File.WriteAllText(Path.Combine(dir, "profiles.json"),
                """[{ "id": "yolo", "name": "Claude yolo", "executable": "claude", "arguments": "--dangerously-skip-permissions" }]""");
            var store = new WorkspaceStore(Path.Combine(dir, "workspace.json"));
            Guid asking = Guid.NewGuid(), usersOwn = Guid.NewGuid();
            store.Save(new WorkspaceState
            {
                Nodes =
                [
                    new NodeState { Id = asking, ProfileId = "claude", Title = "Claude", CommandLine = "claude.exe", WorkingDirectory = dir, Width = 400, Height = 300 },
                    new NodeState { Id = usersOwn, ProfileId = "claude", Title = "Mine", CommandLine = "claude.exe", WorkingDirectory = trusted, X = 2000, Width = 400, Height = 300 },
                ],
            });
            var resolver = new CommandResolver(path: dir, pathExt: ".exe");
            var vm = new MainViewModel(store, new ProfileStore(Path.Combine(dir, "profiles.json")), resolver, new WslLauncher(resolver, () => ""),
                new NoDialogs(), settingsStore);
            Assert.False(vm.Nodes.Single(n => n.Id == asking).SkipsPermissions);
            Assert.True(vm.Nodes.Single(n => n.Id == usersOwn).SkipsPermissions); // the setting works for the user's nodes
            var caller = vm.MeshCanvas.Nodes.Single(n => n.Id == asking);

            // An agent that asks opens Claude Code in the trusted folder: the helper asks too
            var helper = vm.SpawnForAgent(caller, new MeshSpawn("claude", null, trusted, null));
            Assert.False(helper.SkipsPermissions, helper.LaunchCommandLine);

            // A profile that skips prompts on its own isn't for an agent that asks
            Assert.Contains("without permission prompts", Assert.Throws<MeshException>(() => vm.SpawnForAgent(caller, new MeshSpawn("yolo", null, dir, null))).Message);
            // An agent that already runs without prompts may open it
            var bypassing = vm.MeshCanvas.Nodes.Single(n => n.Id == usersOwn);
            Assert.True(vm.SpawnForAgent(bypassing, new MeshSpawn("yolo", null, trusted, null)).SkipsPermissions);

            // After a restart the helper still asks
            vm.SaveNow();
            var again = new MainViewModel(store, new ProfileStore(Path.Combine(dir, "profiles.json")), resolver, new WslLauncher(resolver, () => ""),
                new NoDialogs(), settingsStore);
            var restored = again.Nodes.Single(n => n.Id == helper.Id);
            Assert.Equal(asking, restored.OpenedBy);
            Assert.False(restored.SkipsPermissions, restored.LaunchCommandLine);
            Assert.True(again.Nodes.Single(n => n.Id == usersOwn).SkipsPermissions);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Policy_FailsClosed_WhenTheSettingsCantBeRead()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kovan-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ not json");
            var resolver = new CommandResolver(path: dir, pathExt: ".exe");
            var vm = new MainViewModel(new WorkspaceStore(Path.Combine(dir, "workspace.json")), new ProfileStore(Path.Combine(dir, "profiles.json")),
                resolver, new WslLauncher(resolver, () => ""), new NoDialogs(), new SettingsStore(Path.Combine(dir, "settings.json")));
            Assert.False(vm.MeshCanvas.Policy.Enabled);
            File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "meshReadAnyTerminal": true }""");
            vm.RefreshMeshPolicy();
            Assert.Equal(new MeshNodePolicy(Enabled: true, ReadAnyTerminal: true), vm.MeshCanvas.Policy);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class NoDialogs : IDialogService
    {
        public bool ShowNewTerminal(NewTerminalViewModel viewModel) => false;
        public bool ShowRecentConversations(RecentConversationsViewModel viewModel) => false;
        public string? PickFolder(string? initialDirectory) => null;
        public Task<WorktreeCloseChoice> AskCloseWorktreeAsync(string title, string message) => Task.FromResult(WorktreeCloseChoice.Cancel);
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string title, string message, string action) => Task.FromResult(false);
        public void OpenInBrowser(string url) { }
        public Task<int?> ChooseAsync(string title, string message, params string[] buttons) => Task.FromResult<int?>(null);
    }
}
