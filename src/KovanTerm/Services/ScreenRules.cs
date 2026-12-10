using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using KovanTerm.Models;

namespace KovanTerm.Services;

/// <summary>One screen rule (see <c>Resources/screen-rules.json</c> and docs/screen-rules.md).</summary>
public sealed record ScreenRule
{
    public required string Id { get; init; }
    /// <summary>Which agent's screen it applies to: <c>claude</c>, <c>codex</c>, <c>gemini</c>…</summary>
    public required string Agent { get; init; }
    /// <summary><c>blocked</c>, <c>working</c> or <c>idle</c>; empty for a <see cref="SkipStateUpdate"/> rule.</summary>
    public required string State { get; init; }
    /// <summary>For blocked: <c>permission</c> (Allow/Deny can answer it), <c>trust</c>, <c>question</c>.</summary>
    public string? Kind { get; init; }
    /// <summary>Text shown on the node, e.g. "Trust this folder?".</summary>
    public string? Detail { get; init; }
    public int Priority { get; init; }
    /// <summary>
    /// The screen shows something that says nothing about the agent's state (a transcript viewer, a model picker):
    /// the node keeps the state it had instead of falling back to "no opinion".
    /// </summary>
    public bool SkipStateUpdate { get; init; }
    public required ScreenCondition Condition { get; init; }
}

/// <summary>A rule file: a named, versioned pack of rules.</summary>
/// <param name="Pack">The pack's name; a newer pack with the same name replaces it.</param>
/// <param name="Version">Grows with every change to the pack.</param>
/// <param name="MinEngineVersion">The oldest <see cref="ScreenRules.EngineVersion"/> that understands it.</param>
public sealed record ScreenRulePack(string Pack, int Version, int MinEngineVersion, List<ScreenRule> Rules);

/// <summary>
/// Reads an agent's state from its terminal screen and window title, for agents (or prompts) that report nothing
/// themselves: Gemini CLI, folder trust prompts, Codex's hook review, Claude Code without hooks. Data-driven, so a
/// CLI changing its wording means editing a JSON file; captured screens in the tests catch it.
/// </summary>
public sealed class ScreenRules
{
    /// <summary>
    /// What this Kovan understands. 1: phrases (<c>all</c>/<c>any</c>/<c>none</c>) on the bottom 16 lines.
    /// 2: regions, <c>not</c>, <c>regex</c>/<c>line_regex</c>, nested groups, the window title, <c>skip_state_update</c>.
    /// </summary>
    public const int EngineVersion = 2;

    /// <summary>The pack built into Kovan.</summary>
    public const string BuiltInPack = "kovan";

    private readonly Dictionary<string, List<ScreenRule>> _byAgent;

    public ScreenRules(IEnumerable<ScreenRule> rules)
    {
        _byAgent = rules
            .GroupBy(r => r.Agent, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Priority).ToList(), StringComparer.OrdinalIgnoreCase);
    }

    public bool HasRulesFor(string? agent) => agent != null && _byAgent.ContainsKey(agent);

    /// <summary>Which packs were loaded, for the status log: <c>kovan v3 (built in)</c>.</summary>
    public IReadOnlyList<string> Sources { get; private init; } = [];

    /// <summary>Files and rules that were skipped and why, for the status log: a user's typo shouldn't fail silently.</summary>
    public IReadOnlyList<string> Warnings { get; private init; } = [];

    /// <summary>The version of each loaded pack, by name: <c>kovan</c> → 3.</summary>
    public IReadOnlyDictionary<string, int> PackVersions { get; private init; } = new Dictionary<string, int>();

    /// <summary>
    /// The rules: the built-in pack, or a newer pack of the same name from <c>&lt;data dir&gt;\screen-rules\</c>; other
    /// packs in that folder are added; the user's file (same id replaces, new ids are added) wins over all of them.
    /// </summary>
    public static ScreenRules Load(string? userFile = null, string? packFolder = null)
    {
        using var stream = typeof(ScreenRules).Assembly.GetManifestResourceStream("KovanTerm.Resources.screen-rules.json")
            ?? throw new InvalidOperationException("screen-rules.json resource missing");
        var warnings = new List<string>();
        var builtIn = ParsePack(new StreamReader(stream).ReadToEnd(), BuiltInPack, warnings);
        var packs = new Dictionary<string, (ScreenRulePack Pack, string Source)>(StringComparer.OrdinalIgnoreCase)
        {
            [builtIn.Pack] = (builtIn, "built in"),
        };

        packFolder ??= Path.Combine(AppPaths.DataDirectory, "screen-rules");
        if (Directory.Exists(packFolder))
        {
            foreach (var file in Directory.EnumerateFiles(packFolder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                if (TryRead(file, Path.GetFileNameWithoutExtension(file), warnings) is not { } pack) continue;
                if (pack.MinEngineVersion > EngineVersion)
                {
                    warnings.Add($"{Path.GetFileName(file)} needs a newer Kovan (rule engine {pack.MinEngineVersion}), skipped");
                    continue;
                }
                if (!packs.TryGetValue(pack.Pack, out var have) || pack.Version > have.Pack.Version)
                    packs[pack.Pack] = (pack, Path.GetFileName(file));
            }
        }

        var rules = new List<ScreenRule>();
        var sources = new List<string>();
        // The built-in pack (or its replacement) first, then the others by name: a later rule with the same id wins
        foreach (var (pack, source) in packs.Values.OrderBy(p => p.Pack.Pack != BuiltInPack).ThenBy(p => p.Pack.Pack, StringComparer.OrdinalIgnoreCase))
        {
            AddOrReplace(rules, pack.Rules);
            sources.Add($"{pack.Pack} v{pack.Version} ({source})");
        }

        userFile ??= Path.Combine(AppPaths.DataDirectory, "screen-rules.json");
        if (File.Exists(userFile) && TryRead(userFile, "user", warnings) is { } user)
        {
            AddOrReplace(rules, user.Rules);
            sources.Add($"user ({Path.GetFileName(userFile)})");
        }
        foreach (var w in warnings) Debug.WriteLine($"Screen rules: {w}");
        return new ScreenRules(rules)
        {
            Sources = sources,
            Warnings = warnings,
            PackVersions = packs.Values.ToDictionary(p => p.Pack.Pack, p => p.Pack.Version, StringComparer.OrdinalIgnoreCase),
        };
    }

    private static void AddOrReplace(List<ScreenRule> rules, IEnumerable<ScreenRule> add)
    {
        foreach (var rule in add)
        {
            rules.RemoveAll(r => r.Id == rule.Id);
            rules.Add(rule);
        }
    }

    private static ScreenRulePack? TryRead(string file, string defaultName, List<string> warnings)
    {
        try
        {
            var before = warnings.Count;
            var pack = ParsePack(File.ReadAllText(file), defaultName, warnings);
            for (var i = before; i < warnings.Count; i++) warnings[i] = $"{Path.GetFileName(file)}: {warnings[i]}";
            return pack;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"couldn't read {Path.GetFileName(file)}, skipped: {ex.Message}");
            return null;
        }
    }

    public static List<ScreenRule> Parse(string json) => ParsePack(json, "user").Rules;

    /// <summary>
    /// A rule file. A rule that can't be understood (an unknown field, a bad regex) is skipped and added to
    /// <paramref name="warnings"/>, so one mistake in a user's file doesn't throw away the rest; JSON that isn't a
    /// rule file throws.
    /// </summary>
    public static ScreenRulePack ParsePack(string json, string defaultName, List<string>? warnings = null)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("rules", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new JsonException("A screen rule file is an object with a \"rules\" array");
        var name = root.TryGetProperty("pack", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : defaultName;
        var version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out var vn) ? vn : 0;
        var minEngine = root.TryGetProperty("min_engine_version", out var m) && m.TryGetInt32(out var mn) ? mn : 1;

        var rules = new List<ScreenRule>();
        foreach (var item in list.EnumerateArray())
        {
            try
            {
                rules.Add(ParseRule(item));
            }
            catch (FormatException ex)
            {
                warnings?.Add($"rule skipped: {ex.Message}");
            }
        }
        return new ScreenRulePack(name, version, minEngine, rules);
    }

    private static readonly HashSet<string> RuleFields = ["id", "agent", "state", "kind", "detail", "priority", "skip_state_update", "//"];
    private static readonly string[] PositiveClauses = ["contains", "regex", "line_regex", "all", "any"];

    private static ScreenRule ParseRule(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new FormatException("a rule must be an object");
        string? Text(string field) => item.TryGetProperty(field, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var id = Text("id") ?? throw new FormatException("a rule needs an id");
        var agent = Text("agent") ?? throw new FormatException($"{id}: needs an agent");
        var skip = item.TryGetProperty("skip_state_update", out var s) && s.ValueKind == JsonValueKind.True;
        var state = Text("state") ?? "";
        if (!skip && state is not ("blocked" or "working" or "idle"))
            throw new FormatException($"{id}: state must be blocked, working or idle");
        var condition = ScreenCondition.Parse(item, ScreenRegion.Default, RuleFields, id)
            ?? throw new FormatException($"{id}: says nothing to match");
        // A rule of only "not"/"none" would match nearly every screen; those belong inside a group
        if (!PositiveClauses.Any(c => item.TryGetProperty(c, out _)))
            throw new FormatException($"{id}: needs contains, regex, line_regex, all or any");
        return new ScreenRule
        {
            Id = id,
            Agent = agent,
            State = skip ? "" : state,
            Kind = Text("kind"),
            Detail = Text("detail"),
            Priority = item.TryGetProperty("priority", out var pr) && pr.TryGetInt32(out var n) ? n : 0,
            SkipStateUpdate = skip,
            Condition = condition,
        };
    }

    /// <summary>
    /// The highest-priority rule matching the screen and window title; <c>null</c> = no opinion.
    /// </summary>
    public ScreenRule? Match(string? agent, string screen, string? title = null)
    {
        if (agent == null || !_byAgent.TryGetValue(agent, out var rules)) return null;
        var view = new ScreenView(screen, title);
        return rules.FirstOrDefault(r => r.Condition.IsMatch(view));
    }

    /// <summary>What a match means for the node: waiting (with Allow/Deny for permissions), working or idle.</summary>
    public static AgentStatus? ToStatus(ScreenRule? rule) => rule?.State switch
    {
        "blocked" => new AgentStatus(NodeStatus.Waiting, rule.Detail, AwaitsPermission: rule.Kind == "permission"),
        "working" => new AgentStatus(NodeStatus.Working, rule.Detail),
        "idle" => AgentStatus.Idle,
        _ => null,
    };

    /// <summary>Lower case, line breaks and runs of spaces as one space: a phrase wrapped across lines still matches.</summary>
    public static string Normalize(string text) => ScreenView.Normalize(text);

    /// <summary>
    /// Which agent a command line runs, from its executable's name (<c>claude</c>, <c>codex</c>, <c>gemini</c>…),
    /// looking inside <c>cmd /k "…"</c> wrappers; <c>null</c> for anything else.
    /// </summary>
    public static string? AgentOf(string commandLine)
    {
        var exe = CommandResolver.FirstToken(commandLine);
        if (Path.GetFileNameWithoutExtension(exe).Equals("cmd", StringComparison.OrdinalIgnoreCase))
        {
            var k = commandLine.IndexOf(" /k ", StringComparison.OrdinalIgnoreCase);
            if (k < 0) return null;
            var inner = commandLine[(k + 4)..].Trim();
            // cmd.exe /k "C:\npm\claude.cmd --x"  or  cmd.exe /k ""C:\Program Files\…\claude.cmd" --x"
            if (inner.StartsWith("\"\"", StringComparison.Ordinal)) inner = inner[1..];
            else if (inner.StartsWith('"')) inner = inner[1..].TrimEnd('"');
            exe = CommandResolver.FirstToken(inner);
        }
        return AgentOfExecutable(exe);
    }

    /// <summary>Which agent an executable is, from its file name (a path, possibly with spaces); <c>null</c> otherwise.</summary>
    public static string? AgentOfExecutable(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return name switch
        {
            "claude" or "codex" or "gemini" => name,
            "cursor-agent" => "cursor",
            "agy" => "antigravity",
            "qwen" => "qwen",
            "opencode" => "opencode",
            "copilot" => "copilot",
            _ => null,
        };
    }
}

/// <summary>Which part of the screen a clause looks at.</summary>
public enum ScreenRegionKind
{
    /// <summary>The last <see cref="ScreenRegion.Lines"/> non-empty lines (16 by default): prompts and status lines live there.</summary>
    BottomNonEmptyLines,
    /// <summary>Every non-empty line of the visible screen.</summary>
    WholeRecent,
    /// <summary>The window title the program set (OSC 0 / 2).</summary>
    OscTitle,
    /// <summary>The lines below the last horizontal rule (<c>────</c>, <c>╌╌╌╌</c>).</summary>
    AfterLastHorizontalRule,
    /// <summary>The lines between the last two horizontal rules: what's typed in a prompt box.</summary>
    PromptBoxBody,
    /// <summary>The last non-empty line above the prompt box: an agent's status line.</summary>
    LastNonEmptyAbovePromptBox,
}

public readonly record struct ScreenRegion(ScreenRegionKind Kind, int Lines)
{
    public const int DefaultLines = 16;
    public static readonly ScreenRegion Default = new(ScreenRegionKind.BottomNonEmptyLines, DefaultLines);

    public static ScreenRegionKind? ParseKind(string name) => name switch
    {
        "bottom_non_empty_lines" => ScreenRegionKind.BottomNonEmptyLines,
        "whole_recent" => ScreenRegionKind.WholeRecent,
        "osc_title" => ScreenRegionKind.OscTitle,
        "after_last_horizontal_rule" => ScreenRegionKind.AfterLastHorizontalRule,
        "prompt_box_body" => ScreenRegionKind.PromptBoxBody,
        "last_non_empty_above_prompt_box" => ScreenRegionKind.LastNonEmptyAbovePromptBox,
        _ => null,
    };
}

/// <summary>
/// A screen and window title, split into the regions rules look at. Built once per read and shared by every rule,
/// so each region is cut and normalized at most once.
/// </summary>
public sealed partial class ScreenView
{
    private readonly List<string> _lines;
    private readonly string _title;
    private readonly Dictionary<ScreenRegion, (string[] Lines, string Raw, string Normalized)> _regions = new();
    private (int Top, int Bottom)? _box;

    public ScreenView(string screen, string? title)
    {
        _lines = screen.Replace("\r\n", "\n").Split('\n').SelectMany(SplitRule).Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        _title = (title ?? "").Trim();
    }

    /// <summary>
    /// A row filled to the terminal's width has no line break after it in the screen text, so a full-width rule runs
    /// into the next row (<c>──────  ◐ manual mode on</c>): split it back into the rule and the row.
    /// </summary>
    private static IEnumerable<string> SplitRule(string line)
    {
        var start = line.Length - line.AsSpan().TrimStart().Length;
        var end = start;
        while (end < line.Length && RuleChars.Contains(line[end])) end++;
        if (end - start < MinRuleLength || end == line.Length || line.AsSpan(end).IsWhiteSpace()) return [line];
        return [line[..end], line[end..].TrimStart()];
    }

    public string[] Lines(ScreenRegion region) => Get(region).Lines;
    public string Raw(ScreenRegion region) => Get(region).Raw;
    public string Normalized(ScreenRegion region) => Get(region).Normalized;

    private (string[] Lines, string Raw, string Normalized) Get(ScreenRegion region)
    {
        if (_regions.TryGetValue(region, out var cut)) return cut;
        var lines = Cut(region);
        var raw = string.Join("\n", lines);
        return _regions[region] = (lines, raw, Normalize(raw));
    }

    private string[] Cut(ScreenRegion region)
    {
        switch (region.Kind)
        {
            case ScreenRegionKind.OscTitle:
                return _title.Length > 0 ? [_title] : [];
            case ScreenRegionKind.WholeRecent:
                return [.. _lines];
            case ScreenRegionKind.AfterLastHorizontalRule:
            {
                var last = _lines.FindLastIndex(IsHorizontalRule);
                return last < 0 ? [] : [.. _lines.Skip(last + 1)];
            }
            case ScreenRegionKind.PromptBoxBody:
                return PromptBox() is var (top, bottom) ? [.. _lines.Skip(top + 1).Take(bottom - top - 1)] : [];
            case ScreenRegionKind.LastNonEmptyAbovePromptBox:
                return PromptBox() is var (boxTop, _) && boxTop > 0 ? [_lines[boxTop - 1]] : [];
            default:
                return [.. _lines.Skip(Math.Max(0, _lines.Count - region.Lines))];
        }
    }

    /// <summary>The last two horizontal rules: the prompt box's top and bottom border.</summary>
    private (int Top, int Bottom)? PromptBox()
    {
        if (_box is { } known) return known.Top < 0 ? null : known;
        var bottom = _lines.FindLastIndex(IsHorizontalRule);
        var top = bottom > 0 ? _lines.FindLastIndex(bottom - 1, IsHorizontalRule) : -1;
        _box = top < 0 ? (-1, -1) : (top, bottom);
        return top < 0 ? null : (top, bottom);
    }

    private const string RuleChars = "─━═╌╍┄┅┈┉-—";
    private const int MinRuleLength = 8;

    /// <summary>A line drawn with box-drawing dashes (at least 8), optionally between corners (<c>╭───╮</c>).</summary>
    public static bool IsHorizontalRule(string line)
    {
        var s = line.AsSpan().Trim().TrimStart("╭╰├┌└").TrimEnd("╮╯┤┐┘");
        if (s.Length < MinRuleLength) return false;
        foreach (var c in s)
            if (!RuleChars.Contains(c)) return false;
        return true;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>Lower case, line breaks and runs of spaces as one space: a phrase wrapped across lines still matches.</summary>
    public static string Normalize(string text) => Whitespace().Replace(text.ToLowerInvariant(), " ").Trim();
}

/// <summary>
/// What a rule matches. In JSON, every clause of an object must hold:
/// <c>contains</c> (a phrase, or a list that must all appear), <c>regex</c> (on the region's lines joined with
/// <c>\n</c>), <c>line_regex</c> (any single line), <c>all</c>/<c>any</c> (lists of phrases or nested objects),
/// <c>none</c> (none of the list), <c>not</c> (a phrase or object). <c>region</c> and <c>lines</c> pick the part of
/// the screen for the object and everything inside it. Phrases ignore case, line breaks and repeated spaces; regexes
/// ignore case.
/// </summary>
public abstract class ScreenCondition
{
    public abstract bool IsMatch(ScreenView view);

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(20);

    private static readonly HashSet<string> Clauses = ["contains", "regex", "line_regex", "all", "any", "none", "not", "region", "lines"];

    /// <summary>The clauses of a JSON object, all of which must hold; <c>null</c> if it has none.</summary>
    internal static ScreenCondition? Parse(JsonElement obj, ScreenRegion region, IReadOnlySet<string> ignored, string id)
    {
        foreach (var property in obj.EnumerateObject())
            if (!Clauses.Contains(property.Name) && !ignored.Contains(property.Name))
                throw new FormatException($"{id}: unknown field \"{property.Name}\"");

        if (obj.TryGetProperty("region", out var r))
        {
            var name = r.ValueKind == JsonValueKind.String ? r.GetString()! : "";
            region = region with { Kind = ScreenRegion.ParseKind(name) ?? throw new FormatException($"{id}: unknown region \"{name}\"") };
        }
        if (obj.TryGetProperty("lines", out var l))
        {
            if (!l.TryGetInt32(out var n) || n < 1) throw new FormatException($"{id}: lines must be a positive number");
            region = region with { Lines = n };
        }

        var parts = new List<ScreenCondition>();
        if (obj.TryGetProperty("contains", out var c))
            parts.AddRange(c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(e => Phrase(e, region, id)) : [Phrase(c, region, id)]);
        if (obj.TryGetProperty("regex", out var re)) parts.Add(new RegexMatch(region, ParseRegex(re, id), false));
        if (obj.TryGetProperty("line_regex", out var lre)) parts.Add(new RegexMatch(region, ParseRegex(lre, id), true));
        if (obj.TryGetProperty("all", out var all)) parts.AddRange(Items(all, region, id));
        if (obj.TryGetProperty("any", out var any) && Items(any, region, id) is { Count: > 0 } anyItems) parts.Add(new AnyOf(anyItems));
        if (obj.TryGetProperty("none", out var none) && Items(none, region, id) is { Count: > 0 } noneItems) parts.Add(new Not(new AnyOf(noneItems)));
        if (obj.TryGetProperty("not", out var not)) parts.Add(new Not(Item(not, region, id)));

        // Only "none"/"not": matches everything else. Allowed inside a group; ParseRule refuses it as a whole rule
        return parts.Count switch
        {
            0 => null,
            1 => parts[0],
            _ => new AllOf(parts),
        };
    }

    private static List<ScreenCondition> Items(JsonElement list, ScreenRegion region, string id) =>
        list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(e => Item(e, region, id)).ToList()
            : throw new FormatException($"{id}: all, any and none take a list");

    private static ScreenCondition Item(JsonElement e, ScreenRegion region, string id) => e.ValueKind switch
    {
        JsonValueKind.String => Phrase(e, region, id),
        JsonValueKind.Object => Parse(e, region, new HashSet<string>(), id) ?? throw new FormatException($"{id}: an empty group"),
        _ => throw new FormatException($"{id}: expected a phrase or an object"),
    };

    private static ScreenCondition Phrase(JsonElement e, ScreenRegion region, string id)
    {
        var text = e.ValueKind == JsonValueKind.String ? ScreenView.Normalize(e.GetString()!) : "";
        return text.Length > 0 ? new Contains(region, text) : throw new FormatException($"{id}: a phrase must be non-empty text");
    }

    private static Regex ParseRegex(JsonElement e, string id)
    {
        try
        {
            return e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } pattern
                ? new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout)
                : throw new FormatException($"{id}: a regex must be non-empty text");
        }
        catch (ArgumentException ex)
        {
            throw new FormatException($"{id}: bad regex: {ex.Message}");
        }
    }

    private sealed class Contains(ScreenRegion region, string phrase) : ScreenCondition
    {
        public override bool IsMatch(ScreenView view) => view.Normalized(region).Contains(phrase, StringComparison.Ordinal);
    }

    private sealed class RegexMatch(ScreenRegion region, Regex regex, bool perLine) : ScreenCondition
    {
        public override bool IsMatch(ScreenView view)
        {
            try
            {
                return perLine ? view.Lines(region).Any(regex.IsMatch) : regex.IsMatch(view.Raw(region));
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }
    }

    private sealed class AllOf(List<ScreenCondition> parts) : ScreenCondition
    {
        public override bool IsMatch(ScreenView view) => parts.All(p => p.IsMatch(view));
    }

    private sealed class AnyOf(List<ScreenCondition> parts) : ScreenCondition
    {
        public override bool IsMatch(ScreenView view) => parts.Any(p => p.IsMatch(view));
    }

    private sealed class Not(ScreenCondition inner) : ScreenCondition
    {
        public override bool IsMatch(ScreenView view) => !inner.IsMatch(view);
    }
}
