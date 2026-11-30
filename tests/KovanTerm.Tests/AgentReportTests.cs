using System.IO;
using System.Net.Http;
using System.Text;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

public sealed class AgentReportTests
{
    private static AgentReport State(string state, long? seq = null, string source = "my-agent", IReadOnlyList<string>? resume = null,
        string? message = null) =>
        new(AgentReportKind.State, source, "My Agent", state, message, seq, ResumeArgv: resume);

    // ---- Ordering ----

    [Fact]
    public void OlderOrRepeatedSequenceNumbers_AreIgnored()
    {
        var agent = new ReportedAgent();
        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(State("working", seq: 5)));
        // A late "idle" from before the turn started must not overwrite "working"
        Assert.Equal(AgentReportOutcome.Stale, agent.Apply(State("idle", seq: 4)));
        Assert.Equal(AgentReportOutcome.Stale, agent.Apply(State("idle", seq: 5)));
        Assert.Equal(NodeStatus.Working, agent.Status!.Status);

        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(State("blocked", seq: 6, message: "Run tests?")));
        Assert.Equal(new AgentStatus(NodeStatus.Waiting, "Run tests?"), agent.Status);
    }

    [Fact]
    public void ReportsWithoutSequence_AreAppliedInArrivalOrder()
    {
        var agent = new ReportedAgent();
        agent.Apply(State("working"));
        agent.Apply(State("idle"));
        Assert.Equal(AgentStatus.Idle, agent.Status);
    }

    [Fact]
    public void Sequences_AreKeptPerSource()
    {
        var agent = new ReportedAgent();
        agent.Apply(State("working", seq: 100, source: "a"));
        // Another integration has its own numbering: its first report takes the node
        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(State("idle", seq: 1, source: "b")));
        Assert.Equal("b", agent.Source);
    }

    // ---- Holding the node ----

    [Fact]
    public void ResumeAndRelease_OnlyWorkForTheSourceHoldingTheNode()
    {
        var agent = new ReportedAgent();
        var session = new AgentReport(AgentReportKind.Session, "my-agent", ResumeArgv: ["my-agent", "--resume", "s1"]);
        Assert.Equal(AgentReportOutcome.ResumeNotAccepted, agent.Apply(session));

        agent.Apply(State("idle"));
        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(session));
        Assert.Equal(["my-agent", "--resume", "s1"], agent.Resume!.Argv);

        Assert.Equal(AgentReportOutcome.ResumeNotAccepted, agent.Apply(new AgentReport(AgentReportKind.Release, "other")));
        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(new AgentReport(AgentReportKind.Release, "my-agent")));
        Assert.Null(agent.Source);
        Assert.Null(agent.Status);
        Assert.Null(agent.Resume);
    }

    [Fact]
    public void ANewAgentTakingTheNode_DropsThePreviousResumeCommand()
    {
        var agent = new ReportedAgent();
        agent.Apply(State("idle", resume: ["first", "--resume", "x"], source: "first"));
        agent.Apply(State("working", source: "second"));
        Assert.Null(agent.Resume);
    }

    [Fact]
    public void InvalidReports_AreRefused()
    {
        var agent = new ReportedAgent();
        Assert.Equal(AgentReportOutcome.Invalid, agent.Apply(State("thinking")));
        Assert.Equal(AgentReportOutcome.Invalid, agent.Apply(State("idle", source: "kovan:claude")));
        Assert.Equal(AgentReportOutcome.Invalid, agent.Apply(State("idle", source: "has space")));
        Assert.Equal(AgentReportOutcome.Invalid, agent.Apply(State("idle", message: new string('x', 201))));
        // A refused report changes nothing, its sequence number included
        Assert.Equal(AgentReportOutcome.InvalidResumeArgv, agent.Apply(State("idle", seq: 9, resume: [@"C:\tools\agent.exe"])));
        Assert.Equal(AgentReportOutcome.Applied, agent.Apply(State("idle", seq: 9)));
    }

    // ---- Resume commands ----

    [Theory]
    [InlineData(new[] { "my-agent", "--resume", "0c7e", "--model", "big" }, true)]
    [InlineData(new[] { "agent.cmd" }, true)]
    [InlineData(new[] { @"C:\tools\agent.exe" }, false)] // a path, not a command on PATH
    [InlineData(new[] { "./agent" }, false)]
    [InlineData(new[] { "agent", "it's" }, false)]
    [InlineData(new[] { "agent", "say \"hi\"" }, false)]
    [InlineData(new[] { "agent", "%PATH%" }, false)]
    [InlineData(new[] { "agent", "`whoami`" }, false)]
    [InlineData(new[] { "agent", "line\nbreak" }, false)]
    [InlineData(new[] { "agent", "x\u2019; Start-Process calc; \u2019" }, false)] // PowerShell takes typographic quotes as quotes
    [InlineData(new[] { "agent", "say \u201Chi\u201D" }, false)]
    public void ResumeArgv_IsCheckedBeforeKovanRunsIt(string[] argv, bool valid) =>
        Assert.Equal(valid, ReportedAgent.ValidResumeArgv(argv));

    [Fact]
    public void ResumeArgv_HasLimits()
    {
        Assert.False(ReportedAgent.ValidResumeArgv([]));
        Assert.False(ReportedAgent.ValidResumeArgv(["agent", .. Enumerable.Repeat("x", ReportedAgent.MaxArguments)]));
        Assert.False(ReportedAgent.ValidResumeArgv(["agent", new string('x', ReportedAgent.MaxArgvLength)]));
    }

    [Fact]
    public void ResumeLaunch_RunsTheAgentInsidePowerShellAndCmd()
    {
        string? Resolve(string name) => name == "my-agent" ? @"C:\Users\me\AppData\Roaming\npm\my-agent.cmd" : null;
        string[] argv = ["my-agent", "--resume", "s1", "--title", "fix it"];

        Assert.Equal("pwsh.exe -NoLogo -NoExit -Command \"& 'my-agent' '--resume' 's1' '--title' 'fix it'\"",
            ResumeLaunch.CommandLine("pwsh.exe -NoLogo", argv, Resolve));
        Assert.Equal("cmd.exe /k my-agent --resume s1 --title \"fix it\"", ResumeLaunch.CommandLine("cmd.exe", argv, Resolve));
        // Another program is replaced by the agent; npm's .cmd shims go through cmd
        Assert.Equal(@"cmd.exe /k ""C:\Users\me\AppData\Roaming\npm\my-agent.cmd --resume s1 --title ""fix it""""",
            ResumeLaunch.CommandLine("nu.exe", argv, Resolve));
        // Not installed (any more): the node opens as before
        Assert.Null(ResumeLaunch.CommandLine("pwsh.exe", ["gone", "--resume", "x"], Resolve));
    }

    // ---- Finding the node ----

    [Fact]
    public void ProcessAncestry_FindsTheNodeAndTheAgentUnderItsShell()
    {
        // pwsh (10) → node agent (20) → sh hook (30) → KovanLaunch (40)
        var parents = new Dictionary<int, int> { [10] = 1, [20] = 10, [30] = 20, [40] = 30, [99] = 1 };
        var roots = new HashSet<int> { 10, 50 };

        Assert.Equal((10, (int?)20), ProcessAncestry.Find(40, parents, roots));
        Assert.Equal((10, (int?)null), ProcessAncestry.Find(10, parents, roots));
        Assert.Null(ProcessAncestry.Find(99, parents, roots));
        Assert.Null(ProcessAncestry.Find(12345, parents, roots));
    }

    [Fact]
    public void ProcessAncestry_StopsOnALoop()
    {
        // A reused process id can make a parent "loop"
        var parents = new Dictionary<int, int> { [1] = 2, [2] = 1 };
        Assert.Null(ProcessAncestry.Find(1, parents, new HashSet<int> { 7 }));
    }

    [Fact]
    public void ProcessAncestry_ReadsThisProcess()
    {
        var parents = ProcessAncestry.Parents();
        Assert.True(parents.ContainsKey(Environment.ProcessId));
    }

    // ---- Environment ----

    [Fact]
    public void WslForwarding_KeepsTheUsersEntriesAndAddsOursOnce()
    {
        Assert.Equal("KOVAN_ENV:KOVAN_BIN_PATH/p:KOVAN_ENDPOINT/p:KOVAN_NODE_ID", AgentEnvironment.WithWslForwarding(null));
        Assert.Equal("GOPATH/l:KOVAN_ENV:KOVAN_BIN_PATH/p:KOVAN_ENDPOINT/p:KOVAN_NODE_ID",
            AgentEnvironment.WithWslForwarding("GOPATH/l:KOVAN_BIN_PATH:KOVAN_ENV"));
    }

    [Fact]
    public void WslNodes_ExportTheirNodeId()
    {
        var id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000156");
        var shell = WslLauncher.BuildCommandLine("wsl.exe", null, "~", "", "", nodeId: id);
        Assert.Equal("wsl.exe --cd ~ -- exec \"${SHELL:-/bin/sh}\" -lic 'export KOVAN_NODE_ID=aaaaaaaa-0000-0000-0000-000000000156; exec \"${SHELL:-/bin/sh}\" -l'", shell);

        // Inside tmux, so the session's processes have it too
        var tmux = WslLauncher.BuildCommandLine("wsl.exe", null, "~", "claude", "", WslLauncher.SessionName(id), id);
        Assert.Contains("new-session -A -s kovan-aaaaaaaa000000000000000000000156 '\\''export KOVAN_NODE_ID=", tmux);
    }

    [Fact]
    public void WrappedNodes_GetTheirNodeId()
    {
        var node = new TerminalNodeViewModel { Title = "t", CommandLine = "pwsh.exe", ExtraEnvironment = new Dictionary<string, string> { ["A"] = "1" } };
        Assert.Contains($"--set KOVAN_NODE_ID={node.Id:D}", node.StartupCommandLine);
        // Nothing to set: started directly, found from the process tree instead
        Assert.Equal("pwsh.exe", new TerminalNodeViewModel { Title = "t", CommandLine = "pwsh.exe" }.StartupCommandLine);
    }

    // ---- The node ----

    [Fact]
    public void Node_ShowsTheReportedStateAndDoneAfterATurn()
    {
        var node = new TerminalNodeViewModel { Title = "t", CommandLine = "pwsh.exe" };
        node.ApplyAgentReport(State("working", seq: 1, message: "Editing files"));
        Assert.Equal(NodeStatus.Working, node.Status);
        Assert.Equal("Working · Editing files", node.StatusText);
        Assert.Equal("My Agent", node.ReportedAgentName);

        node.ApplyAgentReport(State("idle", seq: 2));
        Assert.Equal(NodeStatus.Done, node.Status);

        node.ApplyAgentReport(State("blocked", seq: 3));
        Assert.Equal(NodeStatus.Waiting, node.Status);

        node.ApplyAgentReport(new AgentReport(AgentReportKind.Release, "my-agent", Seq: 4));
        Assert.Equal(NodeStatus.Idle, node.Status);
        Assert.Null(node.ReportedAgentName);
    }

    [Fact]
    public void Node_SavesTheResumeCommand()
    {
        var node = new TerminalNodeViewModel { Title = "t", CommandLine = "pwsh.exe" };
        node.ApplyAgentReport(State("idle", resume: ["my-agent", "--resume", "s1"]) with { SessionId = "s1" });
        var saved = node.ToState().ReportedResume!;
        Assert.Equal(("my-agent", "My Agent", "s1"), (saved.Source, saved.Agent, saved.SessionId));
        Assert.Equal(["my-agent", "--resume", "s1"], saved.Argv);
    }

    // ---- Wire ----

    [Fact]
    public void Parse_ReadsTheCliBody()
    {
        var node = Guid.NewGuid();
        var r = AgentReport.Parse(Encoding.UTF8.GetBytes(
            $$"""{"kind":"state","source":"my-agent","agent":"My Agent","state":"working","seq":7,"session_id":"s1","resume_argv":["my-agent","-r","s1"],"node":"{{node}}","pid":42}"""));
        Assert.NotNull(r);
        Assert.Equal(AgentReportKind.State, r.Kind);
        Assert.Equal(7, r.Seq);
        Assert.Equal(node, r.NodeId);
        Assert.Equal(42, r.ProcessId);
        Assert.Equal(["my-agent", "-r", "s1"], r.ResumeArgv);

        Assert.Null(AgentReport.Parse("""{"kind":"state"}"""u8));
        Assert.Null(AgentReport.Parse("""{"kind":"what","source":"a"}"""u8));
        Assert.Null(AgentReport.Parse("""{"kind":"state","source":"a","resume_argv":"my-agent"}"""u8));
        Assert.Null(AgentReport.Parse("not json"u8));
    }

    [Fact]
    public async Task Server_AnswersWithTheOutcome()
    {
        using var server = new AgentHookServer();
        server.ReportHandler = r => r.State == "idle" ? AgentReportOutcome.Applied : AgentReportOutcome.ResumeNotAccepted;
        using var http = new HttpClient();

        async Task<(System.Net.HttpStatusCode, string)> Post(string json, bool token = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, server.ReportUrl) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            if (token) request.Headers.Add(AgentHookServer.TokenHeader, server.Token);
            var response = await http.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await Post("""{"kind":"state","source":"a","state":"idle"}""", token: false)).Item1);
        Assert.Equal((System.Net.HttpStatusCode.OK, """{"ok":true,"result":"applied"}"""), await Post("""{"kind":"state","source":"a","state":"idle"}"""));
        Assert.Equal((System.Net.HttpStatusCode.BadRequest, """{"ok":false,"result":"resume_not_accepted"}"""),
            await Post("""{"kind":"state","source":"a","state":"working"}"""));
        Assert.Equal((System.Net.HttpStatusCode.BadRequest, """{"ok":false,"result":"invalid_report"}"""), await Post("{}"));
    }
}

public sealed class AgentReportNodeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kovan-test-" + Guid.NewGuid().ToString("N"));

    public AgentReportNodeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void AProgramRunByClaude_CantTakeItsNode()
    {
        var bin = Directory.CreateDirectory(Path.Combine(_dir, "bin")).FullName;
        foreach (var exe in new[] { "claude.exe", "pwsh.exe" }) File.WriteAllText(Path.Combine(bin, exe), "");
        NodeState Node(string command) => new() { Id = Guid.NewGuid(), Title = command, CommandLine = command, Width = 400, Height = 300 };
        var claude = Node("claude");
        var shell = Node("pwsh");
        var store = new WorkspaceStore(Path.Combine(_dir, "workspace.json"));
        store.Save(new WorkspaceState { Nodes = [claude, shell] });
        var resolver = new CommandResolver(path: bin, pathExt: ".exe");
        var vm = new MainViewModel(store, new ProfileStore(Path.Combine(_dir, "profiles.json")), resolver,
            new WslLauncher(resolver, () => ""), new AntigravityConversationsTests.NoDialogs(), new SettingsStore(Path.Combine(_dir, "settings.json")));
        var report = new AgentReport(AgentReportKind.State, "other-cli", "Other", "working", null, 1);

        // Claude's Bash tool ran another agent CLI that reports: Claude's hooks keep the node
        Assert.Equal(AgentReportOutcome.NodeHasAgent, vm.ApplyAgentReport(report with { NodeId = claude.Id }, null));
        Assert.Equal(AgentReportOutcome.Applied, vm.ApplyAgentReport(report with { NodeId = shell.Id }, null));
        Assert.Equal(NodeStatus.Working, vm.Nodes.Single(n => n.Id == shell.Id).Status);
    }
}

public sealed class ReportEndpointTests
{
    [Fact]
    public void Delete_LeavesAnotherRunsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kovan-endpoint-{Guid.NewGuid():N}");
        var first = new ReportEndpoint(path);
        first.Write("http://127.0.0.1:1/report", "a");
        new ReportEndpoint(path).Write("http://127.0.0.1:2/report", "b"); // a second Kovan on the same data folder
        first.Delete();
        Assert.True(File.Exists(path));
        var mine = new ReportEndpoint(path);
        mine.Write("http://127.0.0.1:3/report", "c");
        mine.Delete();
        Assert.False(File.Exists(path));
    }
}
