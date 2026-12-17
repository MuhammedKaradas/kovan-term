using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

/// <summary>Terminals on other machines over SSH: the machines in Settings, their profiles, the ssh command line and the nodes.</summary>
public sealed class SshMachinesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kovan-test-" + Guid.NewGuid().ToString("N"));
    private const string Ssh = @"C:\Windows\System32\OpenSSH\ssh.exe";

    public SshMachinesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // ---- Machines ----

    [Theory]
    [InlineData("buildbox")]
    [InlineData("me@10.0.0.5")]
    [InlineData("ssh://me@build.example.com:2222")]
    [InlineData("me@[fe80::1%eth0]")]
    public void Destination_ThatSshCanTake(string destination) => Assert.True(SshMachine.IsValidDestination(destination));

    [Theory]
    [InlineData("")]
    [InlineData("-oProxyCommand=calc")] // would be read as an option
    [InlineData("box; rm -rf ~")]
    [InlineData("box name")]
    [InlineData("box\"")]
    [InlineData("box$(id)")]
    public void Destination_ThatIsRefused(string destination) => Assert.False(SshMachine.IsValidDestination(destination));

    [Fact]
    public void Parse_TakesNamesAndPlainDestinations_AndLeavesOutWhatCantBeUsed()
    {
        var machines = SshMachine.Parse("buildbox\r\nGPU box = me@10.0.0.5\n\n-oBatchMode\nbad = two words\nBuildBox = other\n = solo");

        Assert.Equal([("buildbox", "buildbox"), ("GPU box", "me@10.0.0.5"), ("solo", "solo")], machines.Select(m => (m.Name, m.Destination)));
        Assert.Equal(["buildbox", "gpu-box", "solo"], machines.Select(m => m.Id));
        Assert.Equal(machines, SshMachine.Parse(SshMachine.Format(machines)));
    }

    [Fact]
    public void Profiles_AShellClaudeAndCodexPerMachine()
    {
        var profiles = new ProfileStore(Path.Combine(_dir, "profiles.json"))
            .Load(sshMachines: [new SshMachine("GPU box", "me@10.0.0.5"), new SshMachine("bad", "-oX")]);

        var remote = profiles.Where(p => p.Ssh != null).ToList();
        Assert.Equal(["ssh-gpu-box", "claude-ssh-gpu-box", "codex-ssh-gpu-box"], remote.Select(p => p.Id));
        Assert.All(remote, p => Assert.Equal("me@10.0.0.5", p.Ssh));
        Assert.Equal(["", "claude", "codex"], remote.Select(p => p.Executable));
    }

    [Fact]
    public void ProfileDetail_SaysWhereItRuns_OrWhyItCant()
    {
        var profile = new TerminalProfile { Id = "c", Name = "c", Executable = "claude", Ssh = "buildbox" };

        Assert.Equal("SSH · buildbox · claude", new ProfileOptionViewModel(profile, Ssh).Detail);
        Assert.Contains("ssh.exe not found", new ProfileOptionViewModel(profile, null).Detail);
        Assert.Contains("ssh can connect to", new ProfileOptionViewModel(profile with { Ssh = "-oX" }, null).Detail);
    }

    // ---- Command line ----

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    /// <summary>The arguments a program gets from the command line, by Windows' own rules.</summary>
    private static string[] Arguments(string commandLine)
    {
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero) throw new Win32Exception();
        try
        {
            return Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!).ToArray();
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [Fact]
    public void CommandLine_RunsTheProgramInTmuxOnTheMachine()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var line = SshLauncher.BuildCommandLine(Ssh, "me@10.0.0.5", "/srv/my app", "claude", "--model opus", WslLauncher.SessionName(id), id);

        var args = Arguments(line);
        // ssh gets exactly: options, "--", the destination, and the remote command as one argument
        Assert.Equal(Ssh, args[0]);
        Assert.Equal(["-t", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=3", "--", "me@10.0.0.5"], args[1..8]);
        Assert.Equal(9, args.Length);

        var remote = args[8];
        Assert.StartsWith("cd '/srv/my app' && exec \"${SHELL:-/bin/sh}\" -lic '", remote);
        Assert.Contains("tmux -L kovan", remote);
        Assert.Contains("new-session -A -s kovan-11111111222233334444555555555555", remote);
        Assert.Contains("set -g set-titles on", remote);
        Assert.Contains("claude --model opus", remote);
        Assert.Contains("KOVAN_NODE_ID=11111111-2222-3333-4444-555555555555", remote);
        Assert.Contains("on this machine", remote);
    }

    [Fact]
    public void CommandLine_WithoutAProgram_OpensTheLoginShellInTmux()
    {
        var remote = Arguments(SshLauncher.BuildCommandLine(Ssh, "buildbox", "~", "", "", "kovan-x"))[^1];

        Assert.StartsWith("cd ~ && exec ", remote);
        Assert.Contains("new-session -A -s kovan-x", remote);
        Assert.DoesNotContain("not found on the login shell PATH", remote);
    }

    [Fact]
    public void CommandLine_WithATestConfigFile_HandsItToSsh()
    {
        var args = Arguments(SshLauncher.BuildCommandLine(Ssh, "buildbox", "~", "", "", "kovan-x", configFile: @"C:\my tests\config"));

        Assert.Equal(["-F", @"C:\my tests\config", "-t"], args[1..4]);
        Assert.Equal("buildbox", args[^2]);
    }

    [Theory]
    [InlineData("~", "~")]
    [InlineData("~/my app", "~/'my app'")] // the shell expands ~, the rest is quoted
    [InlineData("/srv/app", "'/srv/app'")]
    [InlineData("/srv/it's", @"'/srv/it'\''s'")]
    [InlineData("$(id)", "'$(id)'")]
    public void Directory_IsQuotedForTheRemoteShell(string directory, string expected) =>
        Assert.Equal(expected, SshLauncher.DirectoryArgument(directory));

    [Fact]
    public void WslScripts_KeepTheirWording()
    {
        // The shared builders got a place name; WSL's own text must not change
        var line = WslLauncher.BuildCommandLine(@"C:\Windows\System32\wsl.exe", "Debian", "~", "claude", "", "kovan-x");

        Assert.Contains("not found on the login shell PATH of this distro.", line);
        Assert.Contains("installed in this distro, so this terminal stops", line);
        Assert.DoesNotContain("set-titles", line);
    }

    // ---- New terminal dialog ----

    private sealed class Dialogs(int? choice = null) : IDialogService
    {
        public string? Asked { get; private set; }
        public bool ShowNewTerminal(NewTerminalViewModel viewModel) => false;
        public bool ShowRecentConversations(RecentConversationsViewModel viewModel) => false;
        public string? PickFolder(string? initialDirectory) => @"C:\picked";
        public Task<WorktreeCloseChoice> AskCloseWorktreeAsync(string title, string message) => Task.FromResult(WorktreeCloseChoice.Cancel);
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string title, string message, string action) => Task.FromResult(true);
        public void OpenInBrowser(string url) { }
        public Task<int?> ChooseAsync(string title, string message, params string[] buttons)
        {
            Asked = message;
            return Task.FromResult(choice);
        }
    }

    [Fact]
    public void Dialog_ARemoteProfileTakesAFolderOnThatMachine()
    {
        var local = new ProfileOptionViewModel(new TerminalProfile { Id = "cmd", Name = "cmd", Executable = "cmd" }, @"C:\bin\cmd.exe");
        var remote = new ProfileOptionViewModel(new TerminalProfile { Id = "claude-ssh-b", Name = "Claude (b)", Executable = "claude", Ssh = "buildbox" }, Ssh);
        var vm = new NewTerminalViewModel(new Dialogs(), [local, remote], [Path.GetTempPath(), "/home/me/in-wsl"]);

        vm.SelectedProfile = remote;

        // Not a folder of this computer or of a distro: the home folder there
        Assert.True(vm.IsRemote);
        Assert.Equal("~", vm.WorkingDirectory);
        Assert.Contains("buildbox", vm.RemoteNote);
        Assert.False(vm.ShowsSkipPermissions);
        Assert.True(vm.ConfirmCommand.CanExecute(null));

        // A path that can't be checked from here is taken as typed
        vm.WorkingDirectory = "/srv/does-not-exist-here";
        Assert.Null(vm.ValidationMessage);

        vm.WorkingDirectory = @"C:\src";
        Assert.Equal("Type a folder on the other machine: ~ or a path that starts with /.", vm.ValidationMessage);

        // Nothing to browse on another machine
        vm.BrowseCommand.Execute(null);
        Assert.Equal(@"C:\src", vm.WorkingDirectory);
    }

    [Fact]
    public void Dialog_TheFolderStaysOnTheSameMachine_AndGoesWhenLeavingIt()
    {
        ProfileOptionViewModel Remote(string id, string exe, string machine) =>
            new(new TerminalProfile { Id = id, Name = id, Executable = exe, Ssh = machine }, Ssh);
        var local = new ProfileOptionViewModel(new TerminalProfile { Id = "cmd", Name = "cmd", Executable = "cmd" }, @"C:\bin\cmd.exe");
        var claude = Remote("claude-ssh-b", "claude", "buildbox");
        var codex = Remote("codex-ssh-b", "codex", "buildbox");
        var other = Remote("claude-ssh-g", "claude", "gpu");
        var vm = new NewTerminalViewModel(new Dialogs(), [local, claude, codex, other], [Path.GetTempPath()]);

        vm.SelectedProfile = claude;
        vm.WorkingDirectory = "/srv/app";

        vm.SelectedProfile = codex;
        Assert.Equal("/srv/app", vm.WorkingDirectory);

        vm.SelectedProfile = other;
        Assert.Equal("~", vm.WorkingDirectory);

        vm.WorkingDirectory = "/srv/elsewhere";
        vm.SelectedProfile = local;
        Assert.Equal(Path.GetTempPath(), vm.WorkingDirectory);
        Assert.True(vm.ConfirmCommand.CanExecute(null));
    }

    // ---- Settings ----

    [Fact]
    public void Settings_MachinesAreSaved_AndALeftOutLineIsSaid()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var vm = new SettingsViewModel(store);
        Assert.Equal("", vm.SshMachines);
        Assert.Equal("", vm.SshMachinesNote);

        vm.SshMachines = "buildbox\nGPU = me@10.0.0.5\n-oBatchMode";

        Assert.Equal([new SshMachine("buildbox", "buildbox"), new SshMachine("GPU", "me@10.0.0.5")], store.Load().SshMachines);
        Assert.StartsWith("1 line isn't used", vm.SshMachinesNote);
        Assert.Equal("buildbox" + Environment.NewLine + "GPU = me@10.0.0.5", new SettingsViewModel(store).SshMachines);
    }

    // ---- Nodes ----

    private MainViewModel CreateViewModel(WorkspaceState saved, IDialogService? dialogs = null, string? ssh = Ssh)
    {
        var store = new WorkspaceStore(Path.Combine(_dir, "workspace.json"));
        store.Save(saved);
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        settings.Save(new AppSettings { SshMachines = [new SshMachine("buildbox", "buildbox")] });
        var resolver = new CommandResolver(path: _dir, pathExt: ".exe");
        return new MainViewModel(store, new ProfileStore(Path.Combine(_dir, "profiles.json")), resolver,
            new WslLauncher(resolver, () => ""), dialogs ?? new Dialogs(), settings, ssh: new SshLauncher(resolver, ssh));
    }

    private static NodeState Saved(string profile, string? session = null) => new()
    {
        Title = "remote", CommandLine = "old", ProfileId = profile, WorkingDirectory = "/srv/app", SessionId = session, Width = 600, Height = 400,
    };

    [Fact]
    public void RestoredNode_RunsOverSsh_InItsOwnTmuxSession_AndResumesItsConversationThere()
    {
        var session = Guid.NewGuid().ToString();
        var state = Saved("claude-ssh-buildbox", session);
        var vm = CreateViewModel(new WorkspaceState { Nodes = [state] });

        var node = vm.Nodes.Single();
        Assert.True(node.IsRemote);
        Assert.False(node.IsWsl);
        Assert.True(node.IsPersistent); // always: a dropped connection mustn't end the agent
        Assert.Equal("buildbox", node.SshDestination);
        Assert.Equal("claude", node.AgentKind);
        Assert.False(node.HasStartError);

        var remote = Arguments(node.StartupCommandLine)[^1];
        Assert.StartsWith("cd '/srv/app' && ", remote);
        Assert.Contains($"new-session -A -s {WslLauncher.SessionName(state.Id)}", remote);
        // The shell on the other machine picks --resume or --session-id: the transcripts are there
        Assert.Contains($"echo --resume || echo --session-id) {session}", remote);
        // Nothing of this computer: no hook settings file, no mesh config
        Assert.DoesNotContain("--settings", remote);
        Assert.DoesNotContain("--mcp-config", remote);
    }

    [Fact]
    public void ANodeWhoseMachineLeftSettings_StillKnowsWhereItsSessionIs()
    {
        var vm = CreateViewModel(new WorkspaceState { Nodes = [Saved("ssh-buildbox")] });
        var state = vm.Nodes.Single().ToState();
        Assert.Equal("buildbox", state.Ssh);

        // No profile any more: the saved command line runs, and closing still asks about the session on that machine
        var orphan = TerminalNodeViewModel.FromState(state with { ProfileId = "ssh-gone" });
        Assert.True(orphan.IsRemote);
        Assert.Equal("buildbox", orphan.SshDestination);
        Assert.False(TerminalNodeViewModel.FromState(state with { Ssh = "-oProxyCommand=x" }).IsRemote);
    }

    [Fact]
    public void RestoredShell_HasNoAgent_AndWithoutSshSaysSo()
    {
        var vm = CreateViewModel(new WorkspaceState { Nodes = [Saved("ssh-buildbox")] });
        Assert.Equal("", vm.Nodes.Single().AgentKind);
        Assert.StartsWith($"{Ssh} -t ", vm.Nodes.Single().StartupCommandLine);
    }

    [Fact]
    public async Task ClosingARemoteNode_AsksAboutItsSessionOnThatMachine()
    {
        var dialogs = new Dialogs(choice: null); // Cancel
        var vm = CreateViewModel(new WorkspaceState { Nodes = [Saved("ssh-buildbox")] }, dialogs);

        await vm.CloseNodeCommand.ExecuteAsync(vm.Nodes.Single());

        Assert.Contains("tmux session on buildbox", dialogs.Asked);
        Assert.Single(vm.Nodes);
    }

    [Fact]
    public void ChangesPanel_SaysRemoteFoldersArentShownYet()
    {
        var vm = CreateViewModel(new WorkspaceState { Nodes = [Saved("ssh-buildbox")] });

        vm.ShowChangesPanel = true;
        vm.CurrentNode = vm.Nodes.Single();

        Assert.Equal("Changes aren't shown yet for a terminal on another machine.", vm.Changes.Message);
    }
}
