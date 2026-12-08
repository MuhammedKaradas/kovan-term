using System.IO;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.ViewModels;

namespace KovanTerm.Tests;

public sealed class ScreenRuleUpdatesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kovan-rule-updates-" + Guid.NewGuid().ToString("N"));
    private string Packs => Path.Combine(_dir, "screen-rules");
    private string Installed => Path.Combine(Packs, "kovan.json");

    private static readonly int BuiltIn =
        ScreenRules.Load(userFile: "does-not-exist.json", packFolder: "does-not-exist").PackVersions[ScreenRules.BuiltInPack];

    public ScreenRuleUpdatesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static string Pack(int version, string pack = "kovan", int minEngine = 2, string rule = """
        { "id": "x-idle", "agent": "opencode", "state": "idle", "priority": 1, "any": ["ready"] }
        """) => $$"""
        { "pack": "{{pack}}", "version": {{version}}, "min_engine_version": {{minEngine}}, "rules": [ {{rule}} ] }
        """;

    [Fact]
    public void ANewerValidPack_IsInstalled_AndLoadedInsteadOfTheBuiltInOne()
    {
        var result = ScreenRuleUpdates.Install(Pack(BuiltIn + 1), BuiltIn, Packs);

        Assert.Equal(BuiltIn + 1, result.Installed);
        Assert.False(File.Exists(Installed + ".tmp"));
        var rules = ScreenRules.Load(userFile: "does-not-exist.json", packFolder: Packs);
        Assert.Equal(BuiltIn + 1, rules.PackVersions["kovan"]);
        Assert.Equal("x-idle", rules.Match("opencode", "ready")?.Id);
    }

    [Theory]
    [InlineData(0, "kovan", 2, "up to date")]          // not newer
    [InlineData(1, "other", 2, "isn't 'kovan'")]       // only the built-in pack is updated this way
    [InlineData(1, "kovan", 99, "needs a newer Kovan")]
    public void PacksThatArentANewerKovanPack_AreRefused(int versionOffset, string pack, int minEngine, string reason)
    {
        var result = ScreenRuleUpdates.Install(Pack(BuiltIn + versionOffset, pack, minEngine), BuiltIn, Packs);

        Assert.Null(result.Installed);
        Assert.Contains(reason, result.Message);
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public void APackWithARuleThisKovanCantRead_IsRefusedAsAWhole()
    {
        var bad = """{ "id": "x", "agent": "opencode", "state": "idle", "region": "somewhere_new", "any": ["ready"] }""";
        var result = ScreenRuleUpdates.Install(Pack(BuiltIn + 1, rule: bad), BuiltIn, Packs);

        Assert.Null(result.Installed);
        Assert.Contains("can't read", result.Message);
        Assert.False(File.Exists(Installed));
    }

    [Theory]
    [InlineData("<html>404</html>")]
    [InlineData("""{ "pack": "kovan", "version": 999 }""")]
    [InlineData("""{ "version": 999, "rules": [] }""")]  // no pack name
    public void TextThatIsntARuleFile_IsRefused(string text)
    {
        Assert.Null(ScreenRuleUpdates.Install(text, BuiltIn, Packs).Installed);
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public void AHugeFile_IsRefused() =>
        Assert.Null(ScreenRuleUpdates.Install(new string(' ', ScreenRuleUpdates.MaxBytes + 1), BuiltIn, Packs).Installed);

    [Fact]
    public void TheBuiltInPack_IsInstallableAsAnUpdate()
    {
        // The file on main is what opted-in Kovans download: one unreadable rule would make them refuse all of it
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "KovanTerm", "Resources", "screen-rules.json"));
        var result = ScreenRuleUpdates.Install(json, 0, Packs);
        Assert.Equal(BuiltIn, result.Installed);
    }

    [Fact]
    public void TheSourceIsTheBuiltInFileInThisRepository() =>
        Assert.Equal($"https://raw.githubusercontent.com/{UpdateCheck.Repository}/main/src/KovanTerm/Resources/screen-rules.json",
            ScreenRuleUpdates.SourceUrl);

    private MainViewModel NewViewModel(bool updatesOn, Func<Task<string?>> fetch)
    {
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        settings.Save(new AppSettings { UpdateScreenRules = updatesOn });
        var resolver = new CommandResolver(path: _dir, pathExt: ".exe");
        return new MainViewModel(new WorkspaceStore(Path.Combine(_dir, "workspace.json")),
            new ProfileStore(Path.Combine(_dir, "profiles.json")), resolver, new WslLauncher(resolver, () => ""),
            new AntigravityConversationsTests.NoDialogs(), settings)
        {
            FetchScreenRules = fetch,
            ScreenRulePackFolder = Packs,
        };
    }

    [Fact]
    public async Task TurnedOff_NothingIsFetched()
    {
        var fetched = false;
        var vm = NewViewModel(updatesOn: false, () => { fetched = true; return Task.FromResult<string?>(Pack(BuiltIn + 1)); });

        await vm.UpdateScreenRulesAsync();

        Assert.False(fetched);
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public async Task TurnedOn_ANewerPackIsInstalledAndUsedRightAway_AndNotFetchedAgainSoon()
    {
        var fetches = 0;
        var vm = NewViewModel(updatesOn: true, () => { fetches++; return Task.FromResult<string?>(Pack(BuiltIn + 1)); });

        Assert.Equal(ScreenRuleUpdates.Interval, await vm.UpdateScreenRulesAsync());
        await vm.UpdateScreenRulesAsync();

        Assert.True(File.Exists(Installed));
        Assert.Equal(BuiltIn + 1, vm.ScreenRulePackVersion);
        Assert.Equal(1, fetches);
    }

    [Fact]
    public async Task Offline_TheRulesStayAsTheyWere()
    {
        var vm = NewViewModel(updatesOn: true, () => Task.FromResult<string?>(null));
        var before = vm.ScreenRulePackVersion;

        // Asked again soon, not in 12 hours
        Assert.Equal(ScreenRuleUpdates.RetryAfterFailure, await vm.UpdateScreenRulesAsync());

        Assert.Equal(before, vm.ScreenRulePackVersion);
        Assert.False(File.Exists(Installed));
    }

    [Fact]
    public async Task ADifferentlyCasedPackName_IsStillTheBuiltInPack() =>
        Assert.Equal(BuiltIn + 1, ScreenRuleUpdates.Install(Pack(BuiltIn + 1, pack: "Kovan"), BuiltIn, Packs).Installed);

    [Fact]
    public async Task SavingOtherSettings_DoesntFetch_TurningUpdatesOnDoes()
    {
        var fetches = 0;
        var vm = NewViewModel(updatesOn: false, () => { fetches++; return Task.FromResult<string?>(null); });
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));

        vm.OnSettingsSavedForScreenRules();                       // e.g. the theme changed, updates still off
        settings.Save(settings.Load() with { UpdateScreenRules = true });
        vm.OnSettingsSavedForScreenRules();                       // turned on: fetches
        vm.OnSettingsSavedForScreenRules();                       // another setting changed: doesn't
        await Task.Yield();

        Assert.Equal(1, fetches);
    }

    [Fact]
    public async Task AFailureWhileInstalling_IsLoggedNotThrown()
    {
        // The pack folder's path is a file: creating the folder fails
        var file = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(file, "");
        var vm = NewViewModel(updatesOn: true, () => Task.FromResult<string?>(Pack(BuiltIn + 1)));
        vm.ScreenRulePackFolder = Path.Combine(file, "screen-rules");

        var before = vm.ScreenRulePackVersion;

        await vm.UpdateScreenRulesAsync();                         // doesn't throw

        Assert.Equal(before, vm.ScreenRulePackVersion);
    }
}
