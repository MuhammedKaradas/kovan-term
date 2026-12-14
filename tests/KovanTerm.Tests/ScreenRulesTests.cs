using System.IO;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

public sealed class ScreenRulesTests : IDisposable
{
    private static readonly ScreenRules Rules = ScreenRules.Load(userFile: "does-not-exist.json", packFolder: "does-not-exist");
    private readonly string _userFile = Path.Combine(Path.GetTempPath(), $"kovan-rules-{Guid.NewGuid():N}.json");
    private readonly string _packFolder = Path.Combine(Path.GetTempPath(), $"kovan-packs-{Guid.NewGuid():N}");

    public void Dispose()
    {
        File.Delete(_userFile);
        if (Directory.Exists(_packFolder)) Directory.Delete(_packFolder, recursive: true);
    }

    private static ScreenRules RulesFrom(string json) => new(ScreenRules.Parse(json));

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ScreenFixtures", name + ".screen"));

    // Captured from real terminals (UI Automation text of the visible screen); gemini-* are synthetic
    [Theory]
    [InlineData("claude", "claude-trust", "claude-trust")]
    [InlineData("claude", "claude-permission", "claude-permission")]
    [InlineData("claude", "claude-working", "claude-working")]
    [InlineData("claude", "claude-idle", null)]
    [InlineData("codex", "codex-trust", "codex-trust")]
    [InlineData("codex", "codex-approval", "codex-approval")]
    [InlineData("codex", "codex-approval-2", "codex-approval")]
    [InlineData("codex", "codex-working", "codex-working")] // also shows the idle placeholder: working wins
    [InlineData("codex", "codex-queued-questions", "codex-queued-questions")] // above "esc to interrupt": the questions win
    [InlineData("codex", "codex-queued-message", "codex-working")] // the user's own queued message that says the same
    [InlineData("copilot", "copilot-trust", "copilot-trust")]
    [InlineData("copilot", "copilot-permission", null)] // Copilot reports it over OSC 7501
    [InlineData("copilot", "copilot-working", null)]
    [InlineData("copilot", "copilot-idle", null)]
    [InlineData("gemini", "gemini-trust", "gemini-trust")]
    [InlineData("gemini", "gemini-permission", "gemini-permission")]
    [InlineData("gemini", "gemini-working", "gemini-working")]
    [InlineData("gemini", "gemini-idle", "gemini-idle")]
    [InlineData("opencode", "opencode-permission", "opencode-permission")]
    [InlineData("opencode", "opencode-working", "opencode-working")] // the footer's ctrl+p too: working wins
    [InlineData("opencode", "opencode-idle", "opencode-idle")]
    [InlineData("opencode", "opencode-idle-after-turn", "opencode-idle")]
    public void Fixtures_MatchTheExpectedRule(string agent, string fixture, string? expectedRule) =>
        Assert.Equal(expectedRule, Rules.Match(agent, Fixture(fixture))?.Id);

    // Screens Claude Code covers with its own views (captured from 2.1.337). Their text says nothing reliable about the
    // state (the transcript hides the "esc to interrupt" footer, the model picker ends in "Esc to cancel"), so the
    // window title decides, and a screen-only read must not claim a prompt is waiting.
    [Theory]
    [InlineData("claude-transcript-working", "⠂ Bees essay", "claude-title-working")]
    [InlineData("claude-transcript-done", "✳ Bees essay", "claude-title-idle")]
    [InlineData("claude-model-picker", "✳ Claude Code", "claude-title-idle")]
    [InlineData("claude-settings", "✳ Claude Code", "claude-title-idle")]
    public void ClaudeOverlays_FollowTheWindowTitle(string fixture, string title, string expectedRule)
    {
        Assert.Equal(expectedRule, Rules.Match("claude", Fixture(fixture), title)?.Id);
        Assert.Null(Rules.Match("claude", Fixture(fixture)));
    }

    [Fact]
    public void RulesOnlyApplyToTheirAgent()
    {
        Assert.Null(Rules.Match("codex", Fixture("claude-trust")));
        Assert.Null(Rules.Match(null, Fixture("claude-trust")));
        Assert.False(Rules.HasRulesFor("powershell"));
        Assert.True(Rules.HasRulesFor("gemini"));
    }

    [Fact]
    public void WrappedPhrases_StillMatch()
    {
        // "Do you want to" split over two lines, odd spacing and case
        Assert.Equal("claude-permission", Rules.Match("claude", "Do you want\n   to  create a.txt?\n ESC to cancel")?.Id);
    }

    [Fact]
    public void OnlyTheBottomOfTheScreenCounts()
    {
        // An old prompt scrolled far up is history, not the current state
        var screen = "Do you want to create x?\nEsc to cancel\n" + string.Join("\n", Enumerable.Range(1, 40).Select(i => $"output line {i}"));
        Assert.Null(Rules.Match("claude", screen));
    }

    [Fact]
    public void UserRules_ReplaceAndAdd()
    {
        File.WriteAllText(_userFile, """
            { "rules": [
              { "id": "claude-working", "agent": "claude", "state": "working", "priority": 50, "any": ["thinking hard"] },
              { "id": "aider-waiting", "agent": "aider", "state": "blocked", "kind": "question", "priority": 80, "any": ["(y)es/(n)o"] }
            ] }
            """);
        var rules = ScreenRules.Load(_userFile, _packFolder);
        Assert.Null(rules.Match("claude", "esc to interrupt"));
        Assert.Equal("claude-working", rules.Match("claude", "Thinking hard…")?.Id);
        Assert.Equal("aider-waiting", rules.Match("aider", "Apply edit? (Y)es/(N)o")?.Id);
    }

    [Theory]
    [InlineData("cmd.exe /k \"C:\\npm\\claude.cmd --model opus\"", "claude")]
    [InlineData("cmd.exe /k \"\"C:\\Program Files\\nodejs\\claude.cmd\" --settings \"C:\\x y\\h.json\"\"", "claude")]
    [InlineData("\"C:\\tools\\codex.exe\" --no-daemon", "codex")]
    [InlineData("gemini", "gemini")]
    [InlineData("powershell.exe -NoLogo", null)]
    [InlineData("cmd.exe", null)]
    public void AgentOf_LooksInsideCmdWrappers(string commandLine, string? agent) =>
        Assert.Equal(agent, ScreenRules.AgentOf(commandLine));

    [Theory]
    [InlineData(@"C:\Program Files\nodejs\claude.cmd", "claude")] // spaces: a path, not a command line
    [InlineData(@"C:\Users\me\AppData\Roaming\npm\codex.CMD", "codex")]
    [InlineData(@"C:\Windows\System32\cmd.exe", null)]
    public void AgentOfExecutable_UsesTheFileName(string path, string? agent) =>
        Assert.Equal(agent, ScreenRules.AgentOfExecutable(path));

    [Fact]
    public void Screen_FillsGaps_ButReportsWin()
    {
        var working = new AgentStatus(NodeStatus.Working, "Bash");
        var trust = new AgentStatus(NodeStatus.Waiting, "Trust this folder?");
        // A prompt nothing reported shows as waiting
        Assert.Equal(trust, TerminalNodeViewModel.Combine(AgentStatus.Idle, trust, agentReports: true));
        // Otherwise the agent's own reports win over the screen
        Assert.Equal(working, TerminalNodeViewModel.Combine(working, AgentStatus.Idle, agentReports: true));
        // An agent that reports nothing is shown from its screen
        Assert.Equal(working, TerminalNodeViewModel.Combine(AgentStatus.Idle, working, agentReports: false));
    }

    [Fact]
    public void ScreenOnlyAgent_WorkingThenIdle_IsDone_AndGeminiAllowsWithEnter()
    {
        var node = new TerminalNodeViewModel { Title = "Gemini", CommandLine = "gemini" };
        Assert.Equal("\r", node.AllowKey);
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("gemini", Fixture("gemini-working"))));
        Assert.Equal(NodeStatus.Working, node.Status);
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("gemini", Fixture("gemini-idle"))));
        Assert.Equal(NodeStatus.Done, node.Status);
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("gemini", Fixture("gemini-idle"))));
        Assert.Equal(NodeStatus.Done, node.Status);

        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("gemini", Fixture("gemini-permission"))));
        Assert.Equal(NodeStatus.Waiting, node.Status);
        Assert.True(node.AwaitsPermission);
    }

    [Fact]
    public void ClaudeTrustPrompt_WaitsWithoutAllowDeny()
    {
        var node = new TerminalNodeViewModel { Title = "Claude", CommandLine = "cmd.exe /k \"C:\\npm\\claude.cmd\"" };
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match(node.AgentKind, Fixture("claude-trust"))));
        Assert.Equal(NodeStatus.Waiting, node.Status);
        Assert.Equal("Needs you · Trust this folder?", node.StatusText);
        Assert.False(node.AwaitsPermission); // its first option is "No, exit": Allow must not press it

        // Once trusted, the hooks take over
        node.ApplyScreen(null);
        node.ApplyAgentEvent(new AgentEvent("UserPromptSubmit"));
        Assert.Equal(NodeStatus.Working, node.Status);
    }

    // ---- Engine v2 ----

    [Fact]
    public void BuiltInPack_IsVersioned()
    {
        Assert.Single(Rules.Sources);
        Assert.Matches(@"^kovan v\d+ \(built in\)$", Rules.Sources[0]);
        Assert.True(ScreenRules.EngineVersion >= 2);
    }

    [Fact]
    public void Not_And_NestedGroups()
    {
        var rules = RulesFrom("""
            { "rules": [ { "id": "r", "agent": "a", "state": "blocked", "priority": 1,
              "all": ["proceed?", { "any": ["yes", { "contains": ["ok", "fine"] }] }],
              "not": { "any": ["history", "transcript"] } } ] }
            """);
        Assert.Equal("r", rules.Match("a", "Proceed?\n1. Yes")?.Id);
        Assert.Equal("r", rules.Match("a", "Proceed? it's fine, ok")?.Id);
        Assert.Null(rules.Match("a", "Proceed? ok")); // "fine" missing from the contains list
        Assert.Null(rules.Match("a", "Proceed? yes\nTranscript view"));
    }

    [Fact]
    public void Regex_And_LineRegex()
    {
        var rules = RulesFrom("""
            { "rules": [
              { "id": "spinner", "agent": "a", "state": "working", "priority": 2, "line_regex": "^[\\u2801-\\u28FF] \\w+ing" },
              { "id": "elapsed", "agent": "a", "state": "working", "priority": 1, "regex": "\\(\\d+s\\)\\n.*READY" }
            ] }
            """);
        Assert.Equal("spinner", rules.Match("a", "output\n⠼ Thinking about it")?.Id);
        Assert.Null(rules.Match("a", "text ⠼ Thinking")); // not at the line start
        Assert.Equal("elapsed", rules.Match("a", "done (12s)\nall ready")?.Id); // regexes ignore case, span lines
    }

    [Fact]
    public void BadRules_AreSkipped_NotTheWholeFile()
    {
        var rules = ScreenRules.Parse("""
            { "rules": [
              { "id": "bad-regex", "agent": "a", "state": "idle", "regex": "(" },
              { "id": "typo", "agent": "a", "state": "idle", "anyy": ["x"] },
              { "id": "bad-region", "agent": "a", "state": "idle", "region": "top", "any": ["x"] },
              { "id": "bad-state", "agent": "a", "state": "sleeping", "any": ["x"] },
              { "id": "empty", "agent": "a", "state": "idle" },
              { "id": "only-not", "agent": "a", "state": "idle", "not": "x" },
              { "id": "good", "agent": "a", "state": "idle", "any": ["x"] }
            ] }
            """);
        Assert.Equal(["good"], rules.Select(r => r.Id));
    }

    [Fact]
    public void Regions_CutTheScreen()
    {
        const string screen = """
            ● Wrote 3 lines
            ✽ Thinking… (4s)
            ────────────────────
            > esc to interrupt please
            ────────────────────  ◐ manual mode on · esc to interrupt
            """;
        var view = new ScreenView(screen, "⠂ Fix the build");
        Assert.Equal(["> esc to interrupt please"], view.Lines(new(ScreenRegionKind.PromptBoxBody, 16)));
        // The bottom rule ran into the footer (a full-width row has no line break): it's split off again
        Assert.Equal(["◐ manual mode on · esc to interrupt"], view.Lines(new(ScreenRegionKind.AfterLastHorizontalRule, 16)));
        Assert.Equal(["✽ Thinking… (4s)"], view.Lines(new(ScreenRegionKind.LastNonEmptyAbovePromptBox, 16)));
        Assert.Equal(["⠂ Fix the build"], view.Lines(new(ScreenRegionKind.OscTitle, 16)));
        Assert.Equal(2, view.Lines(new(ScreenRegionKind.BottomNonEmptyLines, 2)).Length);
        Assert.Equal(6, view.Lines(new(ScreenRegionKind.WholeRecent, 16)).Length);
        Assert.Empty(new ScreenView("plain output", null).Lines(new(ScreenRegionKind.PromptBoxBody, 16)));
        Assert.Empty(new ScreenView("plain output", null).Lines(new(ScreenRegionKind.OscTitle, 16)));
    }

    [Fact]
    public void Regions_KeepTypedTextFromMatching()
    {
        var rules = RulesFrom("""
            { "rules": [ { "id": "w", "agent": "a", "state": "working", "region": "after_last_horizontal_rule", "any": ["esc to interrupt"] } ] }
            """);
        Assert.Null(rules.Match("a", "────────────\n> esc to interrupt\n────────────\n  ? for shortcuts"));
        Assert.Equal("w", rules.Match("a", "────────────\n>\n────────────\n  esc to interrupt")?.Id);
        // "lines" narrows the default region
        var bottom = RulesFrom("""{ "rules": [ { "id": "b", "agent": "a", "state": "idle", "lines": 1, "any": ["ready"] } ] }""");
        Assert.Null(bottom.Match("a", "ready\nmore"));
        Assert.Equal("b", bottom.Match("a", "more\nready")?.Id);
    }

    [Theory]
    [InlineData("⠂ Fix the build", "claude-title-working")]
    [InlineData("⣾ Refactor", "claude-title-working")]
    [InlineData("◐ Thinking", "claude-title-working")]
    [InlineData("✳ Fix the build", "claude-title-idle")]
    [InlineData("Claude Code", null)]
    [InlineData(null, null)]
    public void ClaudeWindowTitle_GivesItsState(string? title, string? rule) =>
        Assert.Equal(rule, Rules.Match("claude", "", title)?.Id);

    [Fact]
    public void ClaudeWindowTitle_LosesToWhatTheScreenShows()
    {
        // A permission prompt on screen while the title still spins: the prompt wins
        Assert.Equal("claude-permission", Rules.Match("claude", Fixture("claude-permission"), "⠂ Write a file")?.Id);
        Assert.Equal("claude-working", Rules.Match("claude", Fixture("claude-working"), "✳ Idle")?.Id);
    }

    [Fact]
    public void ClaudeWithoutHooks_TitleWorkingThenIdle_IsDone()
    {
        var node = new TerminalNodeViewModel { Title = "Claude", CommandLine = "claude" };
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("claude", Fixture("claude-idle"), "⠐ Fix it")));
        Assert.Equal(NodeStatus.Working, node.Status);
        node.ApplyScreen(ScreenRules.ToStatus(Rules.Match("claude", Fixture("claude-idle"), "✳ Fix it")));
        Assert.Equal(NodeStatus.Done, node.Status);
    }

    [Fact]
    public void SkipStateUpdate_Rule_HasNoState()
    {
        var rules = RulesFrom("""
            { "rules": [
              { "id": "transcript", "agent": "a", "skip_state_update": true, "priority": 100, "any": ["ctrl+o to toggle"] },
              { "id": "idle", "agent": "a", "state": "idle", "priority": 1, "any": ["> "] }
            ] }
            """);
        var rule = rules.Match("a", "> \nShowing transcript · ctrl+o to toggle");
        Assert.Equal("transcript", rule?.Id);
        Assert.True(rule!.SkipStateUpdate);
        Assert.Null(ScreenRules.ToStatus(rule));
    }

    [Fact]
    public void Packs_NewerReplacesBuiltIn_TooNewIsSkipped_UserFileWins()
    {
        Directory.CreateDirectory(_packFolder);
        File.WriteAllText(Path.Combine(_packFolder, "kovan.json"), """
            { "pack": "kovan", "version": 999, "min_engine_version": 2, "rules": [
              { "id": "claude-working", "agent": "claude", "state": "working", "priority": 50, "any": ["brewing"] } ] }
            """);
        File.WriteAllText(Path.Combine(_packFolder, "future.json"), """
            { "pack": "future", "version": 1, "min_engine_version": 999, "rules": [
              { "id": "x", "agent": "aider", "state": "idle", "any": ["x"] } ] }
            """);
        File.WriteAllText(Path.Combine(_packFolder, "old.json"), """
            { "pack": "kovan", "version": 1, "rules": [ { "id": "old", "agent": "claude", "state": "idle", "any": ["old"] } ] }
            """);
        File.WriteAllText(Path.Combine(_packFolder, "extra.json"), """
            { "version": 3, "rules": [ { "id": "amp-idle", "agent": "amp", "state": "idle", "any": ["type a message"] } ] }
            """);
        File.WriteAllText(Path.Combine(_packFolder, "broken.json"), "{ not json");
        File.WriteAllText(Path.Combine(_packFolder, "typo.json"), """
            { "pack": "typo", "rules": [ { "id": "t", "agent": "amp", "state": "idle", "Any": ["x"] } ] }
            """);

        var rules = ScreenRules.Load("does-not-exist.json", _packFolder);
        // The newer built-in pack replaced the whole built-in one
        Assert.Equal("claude-working", rules.Match("claude", "Brewing…")?.Id);
        Assert.Null(rules.Match("claude", Fixture("claude-trust")));
        Assert.Null(rules.Match("claude", "old"));
        Assert.False(rules.HasRulesFor("aider"));
        Assert.False(rules.HasRulesFor("codex"));
        Assert.Equal("amp-idle", rules.Match("amp", "Type a message")?.Id); // a pack is named after its file by default
        Assert.Equal(["kovan v999 (kovan.json)", "extra v3 (extra.json)", "typo v0 (typo.json)"], rules.Sources);
        // Skipped files and rules are reported, not silently dropped
        Assert.Contains(rules.Warnings, w => w.StartsWith("couldn't read broken.json", StringComparison.Ordinal));
        Assert.Contains(rules.Warnings, w => w.StartsWith("future.json needs a newer Kovan", StringComparison.Ordinal));
        Assert.Contains(rules.Warnings, w => w.Contains("typo.json: rule skipped: t: unknown field \"Any\"", StringComparison.Ordinal));

        File.WriteAllText(_userFile, """{ "rules": [ { "id": "claude-working", "agent": "claude", "state": "working", "any": ["mine"] } ] }""");
        var withUser = ScreenRules.Load(_userFile, _packFolder);
        Assert.Null(withUser.Match("claude", "brewing"));
        Assert.Equal("claude-working", withUser.Match("claude", "mine")?.Id);
    }

    [Theory]
    [InlineData(new[] { "\u001b]0;⠂ Fix it\u0007" }, "⠂ Fix it")]
    [InlineData(new[] { "out\u001b]2;one\u001b\\more\u001b]0;two\u0007" }, "two")]
    [InlineData(new[] { "a\u001b]0;sp", "lit\u0007b" }, "split")]
    [InlineData(new[] { "a\u001b", "]0;esc split\u0007" }, "esc split")]
    [InlineData(new[] { "a\u001b]", "0;x\u0007" }, "x")]
    [InlineData(new[] { "\u001b]7501;state=idle\u0007\u001b]8;;http://x\u0007" }, null)]
    [InlineData(new[] { "plain output" }, null)]
    public void TitleParser_FollowsOsc0And2(string[] chunks, string? expected)
    {
        var parser = new TerminalTitleParser();
        string? last = null;
        foreach (var chunk in chunks) last = parser.Feed(chunk) ?? last;
        Assert.Equal(expected, last);
    }
}

public sealed class ClaudeTypedTextTests
{
    [Fact]
    public void ClaudeWorking_NotFromTextTypedInThePromptBox()
    {
        var rules = KovanTerm.Services.ScreenRules.Load("does-not-exist.json", "does-not-exist");
        var idle = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "ScreenFixtures", "claude-idle.screen"));
        // The user typed the footer's words into an idle Claude's prompt box
        var lines = idle.Replace("\r\n", "\n").Split('\n').ToList();
        var bottom = lines.FindLastIndex(l => l.TrimStart().StartsWith("────────", StringComparison.Ordinal));
        var top = lines.FindLastIndex(bottom - 1, l => l.TrimStart().StartsWith("────────", StringComparison.Ordinal));
        Assert.True(top >= 0 && bottom > top);
        lines.Insert(bottom, "> what does esc to interrupt do?");
        Assert.Null(rules.Match("claude", string.Join("\n", lines)));
    }
}
