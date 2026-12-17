using CommunityToolkit.Mvvm.ComponentModel;
using KovanTerm.Models;
using KovanTerm.Services;
using KovanTerm.Services.Dictation;

namespace KovanTerm.ViewModels;

/// <summary>A choice in a list: what's stored, and what's shown.</summary>
public sealed record SettingChoice(string Value, string Label);

/// <summary>
/// The Settings window: the preferences that only lived in <c>settings.json</c>, saved as soon as they change. Values
/// that aren't shown here (panels, worktree setup commands) are kept as they are.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly Action<ThemePreference>? _applyTheme;
    private readonly Func<bool, string?>? _applyOutsideSessions;
    private bool _loading;

    /// <param name="applyOutsideSessions">
    /// Adds or removes the hook for sessions outside Kovan and saves the setting; an error message if it couldn't.
    /// </param>
    public SettingsViewModel(SettingsStore store, Action<ThemePreference>? applyTheme = null, Func<bool, string?>? applyOutsideSessions = null)
    {
        _store = store;
        _applyTheme = applyTheme;
        _applyOutsideSessions = applyOutsideSessions;
        var s = store.Load();
        _loading = true;
        Theme = s.Theme;
        TerminalSchemeDark = Views.TerminalThemes.Find(s.TerminalSchemeDark, dark: true).Name;
        TerminalSchemeLight = Views.TerminalThemes.Find(s.TerminalSchemeLight, dark: false).Name;
        ColorBlindPalette = s.ColorBlindPalette;
        TitlesFromClaude = s.TitlesFromClaude;
        NotifyWhenWaiting = s.NotifyWhenWaiting;
        NotifyWhenDone = s.NotifyWhenDone;
        KeepAwakeWhileWorking = s.KeepAwakeWhileWorking;
        MeshNodeTools = s.MeshNodeTools;
        MeshWriteToAnyNode = s.MeshWriteToAnyNode;
        MeshReadAnyTerminal = s.MeshReadAnyTerminal;
        StatusLight = s.StatusLight;
        SkipPermissionsEverywhere = s.SkipPermissionsEverywhere;
        ShowOutsideSessions = s.ShowOutsideSessions;
        OpenWebLinksInPreview = s.OpenWebLinksInPreview;
        StartAgentsOnOpen = s.StartAgentsOnOpen;
        SshMachines = SshMachine.Format(s.SshMachines);
        CheckForUpdates = s.CheckForUpdates;
        UpdateScreenRules = s.UpdateScreenRules;
        SendCrashReports = s.SendCrashReports == true;
        SendUsageStats = s.SendUsageStats == true;
        DictationModel = SpeechModel.Find(s.DictationModel).Name;
        // A language typed into the file by hand is kept, and shown
        if (Languages.All(l => l.Value != s.DictationLanguage))
            Languages = [.. Languages, new SettingChoice(s.DictationLanguage, s.DictationLanguage)];
        DictationLanguage = s.DictationLanguage;
        _loading = false;
    }

    public IReadOnlyList<ThemePreference> Themes { get; } = [ThemePreference.System, ThemePreference.Dark, ThemePreference.Light];

    public IReadOnlyList<SettingChoice> Models { get; } =
        SpeechModel.All.Select(m => new SettingChoice(m.Name, $"{m.Name} ({m.SizeText}){(m.Name == SpeechModel.DefaultName ? ", recommended" : "")}")).ToList();

    public IReadOnlyList<SettingChoice> Languages { get; private set; } =
    [
        new("auto", "Detect it (Turkish and English commands both work)"),
        new("tr", "Turkish"),
        new("en", "English"),
        new("de", "German"),
        new("fr", "French"),
        new("es", "Spanish"),
        new("it", "Italian"),
        new("pt", "Portuguese"),
        new("ru", "Russian"),
        new("ja", "Japanese"),
        new("zh", "Chinese"),
    ];

    [ObservableProperty] public partial ThemePreference Theme { get; set; }
    [ObservableProperty] public partial bool ColorBlindPalette { get; set; }
    [ObservableProperty] public partial string TerminalSchemeDark { get; set; } = Views.TerminalThemes.DefaultDark;
    [ObservableProperty] public partial string TerminalSchemeLight { get; set; } = Views.TerminalThemes.DefaultLight;

    public IReadOnlyList<string> DarkSchemes { get; } = Views.TerminalThemes.DarkSchemes.Select(s => s.Name).ToList();
    public IReadOnlyList<string> LightSchemes { get; } = Views.TerminalThemes.LightSchemes.Select(s => s.Name).ToList();
    [ObservableProperty] public partial bool TitlesFromClaude { get; set; }
    [ObservableProperty] public partial bool NotifyWhenWaiting { get; set; }
    [ObservableProperty] public partial bool NotifyWhenDone { get; set; }
    [ObservableProperty] public partial bool KeepAwakeWhileWorking { get; set; }
    [ObservableProperty] public partial bool MeshNodeTools { get; set; }
    [ObservableProperty] public partial bool MeshWriteToAnyNode { get; set; }
    [ObservableProperty] public partial bool MeshReadAnyTerminal { get; set; }
    [ObservableProperty] public partial bool StatusLight { get; set; }
    [ObservableProperty] public partial bool SkipPermissionsEverywhere { get; set; }
    [ObservableProperty] public partial bool ShowOutsideSessions { get; set; }
    /// <summary>Why turning <see cref="ShowOutsideSessions"/> on or off didn't work; <c>null</c> when it did.</summary>
    [ObservableProperty] public partial string? OutsideSessionsError { get; private set; }
    public bool CanShowOutsideSessions => _applyOutsideSessions != null;
    [ObservableProperty] public partial bool OpenWebLinksInPreview { get; set; }
    [ObservableProperty] public partial bool StartAgentsOnOpen { get; set; }

    /// <summary>Machines reached over SSH, one per line (<see cref="SshMachine.Parse"/>).</summary>
    [ObservableProperty] public partial string SshMachines { get; set; } = "";

    /// <summary>Says so when a line was left out; empty otherwise.</summary>
    public string SshMachinesNote
    {
        get
        {
            var lines = SshMachines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            var skipped = lines - SshMachine.Parse(SshMachines).Count;
            return skipped == 0 ? ""
                : $"{skipped} {(skipped == 1 ? "line isn't" : "lines aren't")} used: a repeated name, or something ssh can't connect to (spaces, a leading -).";
        }
    }
    [ObservableProperty] public partial bool CheckForUpdates { get; set; }
    [ObservableProperty] public partial bool UpdateScreenRules { get; set; }
    [ObservableProperty] public partial bool SendCrashReports { get; set; }
    [ObservableProperty] public partial bool SendUsageStats { get; set; }

    /// <summary>Only builds with an address for them show these settings, and the Privacy section if either.</summary>
    public bool CanSendCrashReports => CrashReports.Endpoint != null;
    public bool CanSendUsageStats => UsageStats.Endpoint != null;
    public bool ShowsPrivacy => CanSendCrashReports || CanSendUsageStats;

    /// <summary>The running version, for the About section.</summary>
    public string Version => $"Kovan Term {UpdateCheck.CurrentVersion}";
    public string ReleasesPage => UpdateCheck.ReleasesPage;
    [ObservableProperty] public partial string DictationModel { get; set; } = SpeechModel.DefaultName;
    [ObservableProperty] public partial string DictationLanguage { get; set; } = "auto";

    /// <summary>Where the file is, for those who'd rather edit it.</summary>
    public string FilePath => _store.FilePath;

    partial void OnThemeChanged(ThemePreference value)
    {
        if (_loading) return;
        // The main window owns the theme (it saves it too)
        if (_applyTheme != null) _applyTheme(value);
        else Save();
    }

    partial void OnColorBlindPaletteChanged(bool value) => Save();
    partial void OnTerminalSchemeDarkChanged(string value) => Save();
    partial void OnTerminalSchemeLightChanged(string value) => Save();
    partial void OnTitlesFromClaudeChanged(bool value) => Save();
    partial void OnNotifyWhenWaitingChanged(bool value) => Save();
    partial void OnNotifyWhenDoneChanged(bool value) => Save();
    partial void OnKeepAwakeWhileWorkingChanged(bool value) => Save();
    partial void OnMeshNodeToolsChanged(bool value) => Save();
    partial void OnMeshWriteToAnyNodeChanged(bool value) => Save();
    partial void OnMeshReadAnyTerminalChanged(bool value) => Save();
    partial void OnStatusLightChanged(bool value) => Save();
    partial void OnSkipPermissionsEverywhereChanged(bool value) => Save();

    partial void OnShowOutsideSessionsChanged(bool value)
    {
        if (_loading || _applyOutsideSessions == null) return;
        OutsideSessionsError = _applyOutsideSessions(value);
        if (OutsideSessionsError != null)
        {
            _loading = true;
            ShowOutsideSessions = !value;
            _loading = false;
        }
        Saved?.Invoke();
    }
    partial void OnOpenWebLinksInPreviewChanged(bool value) => Save();
    partial void OnStartAgentsOnOpenChanged(bool value) => Save();
    partial void OnSshMachinesChanged(string value)
    {
        OnPropertyChanged(nameof(SshMachinesNote));
        Save();
    }
    partial void OnCheckForUpdatesChanged(bool value) => Save();
    partial void OnUpdateScreenRulesChanged(bool value) => Save();

    partial void OnSendCrashReportsChanged(bool value)
    {
        if (_loading) return;
        _store.Save(CrashReports.With(_store.Load(), value));
        CrashReports.Apply(_store.Load());
        Saved?.Invoke();
    }

    partial void OnSendUsageStatsChanged(bool value)
    {
        if (_loading) return;
        _store.Save(UsageStats.With(_store.Load(), value));
        UsageStats.Apply(_store.Load());
        Saved?.Invoke();
    }
    partial void OnDictationModelChanged(string value) => Save();
    partial void OnDictationLanguageChanged(string value) => Save();

    private void Save()
    {
        if (_loading) return;
        // Read first: the main window saves panels and the theme into the same file
        _store.Save(_store.Load() with
        {
            Theme = _applyTheme == null ? Theme : _store.Load().Theme,
            ColorBlindPalette = ColorBlindPalette,
            TerminalSchemeDark = TerminalSchemeDark,
            TerminalSchemeLight = TerminalSchemeLight,
            TitlesFromClaude = TitlesFromClaude,
            NotifyWhenWaiting = NotifyWhenWaiting,
            NotifyWhenDone = NotifyWhenDone,
            KeepAwakeWhileWorking = KeepAwakeWhileWorking,
            MeshNodeTools = MeshNodeTools,
            MeshWriteToAnyNode = MeshWriteToAnyNode,
            MeshReadAnyTerminal = MeshReadAnyTerminal,
            StatusLight = StatusLight,
            SkipPermissionsEverywhere = SkipPermissionsEverywhere,
            OpenWebLinksInPreview = OpenWebLinksInPreview,
            StartAgentsOnOpen = StartAgentsOnOpen,
            SshMachines = SshMachine.Parse(SshMachines),
            CheckForUpdates = CheckForUpdates,
            UpdateScreenRules = UpdateScreenRules,
            DictationModel = DictationModel,
            DictationLanguage = DictationLanguage,
        });
        Saved?.Invoke();
    }

    /// <summary>A setting was written (the main window re-reads what it keeps in memory).</summary>
    public event Action? Saved;
}
