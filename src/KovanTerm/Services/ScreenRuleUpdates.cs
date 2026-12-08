using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace KovanTerm.Services;

/// <summary>
/// Opt-in updates of the built-in screen rule pack (<c>kovan</c>) between releases. The only source is the pack file in
/// this repository's <c>main</c> branch over HTTPS: the same file a release embeds, reviewed in pull requests and
/// checked against captured screens by CI. A newer, valid copy is written to <c>&lt;data dir&gt;\screen-rules\kovan.json</c>,
/// where <see cref="ScreenRules.Load"/> already prefers a higher version over the built-in one. Rules are data (status
/// from screen text), never code; see docs/decisions/0006-plugins-data-packs-first.md.
/// </summary>
public static class ScreenRuleUpdates
{
    public static string SourceUrl =>
        $"https://raw.githubusercontent.com/{UpdateCheck.Repository}/main/src/KovanTerm/Resources/screen-rules.json";

    /// <summary>The built-in pack is a few KB; anything this big isn't it.</summary>
    public const int MaxBytes = 512 * 1024;

    /// <summary>How often a long-running Kovan asks again.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    /// <summary>How soon to ask again after a fetch failed (offline at startup).</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(15);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MaxBytes };
        // Only the app's name and version, like the update check
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KovanTerm", UpdateCheck.CurrentVersion));
        return http;
    }

    /// <summary>The pack file's text, or <c>null</c> when offline, refused, too big or anything else went wrong.</summary>
    public static async Task<string?> FetchAsync()
    {
        try
        {
            using var response = await Http.GetAsync(SourceUrl).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength > MaxBytes) return null;
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>What <see cref="Install"/> did: the version written, or why nothing was.</summary>
    public sealed record Result(int? Installed, string Message);

    /// <summary>
    /// Writes <paramref name="json"/> as the <c>kovan</c> pack if it's a newer version than <paramref name="haveVersion"/>
    /// that this Kovan fully understands. A pack with any rule this Kovan would skip is refused as a whole: the reviewed
    /// file has none, so a skipped rule means it needs a newer Kovan or isn't the reviewed file.
    /// </summary>
    public static Result Install(string json, int haveVersion, string packFolder)
    {
        if (json.Length > MaxBytes) return new(null, "too big");
        ScreenRulePack pack;
        var warnings = new List<string>();
        try
        {
            pack = ScreenRules.ParsePack(json, "", warnings);
        }
        catch (JsonException ex)
        {
            return new(null, $"not a rule file: {ex.Message}");
        }
        if (!string.Equals(pack.Pack, ScreenRules.BuiltInPack, StringComparison.OrdinalIgnoreCase))
            return new(null, $"pack '{pack.Pack}' isn't '{ScreenRules.BuiltInPack}'");
        if (pack.Version <= haveVersion) return new(null, $"v{pack.Version}, have v{haveVersion}: up to date");
        if (pack.MinEngineVersion > ScreenRules.EngineVersion)
            return new(null, $"v{pack.Version} needs a newer Kovan (rule engine {pack.MinEngineVersion})");
        if (warnings.Count > 0) return new(null, $"v{pack.Version} has rules this Kovan can't read ({warnings[0]})");
        if (pack.Rules.Count == 0) return new(null, $"v{pack.Version} has no rules");

        try
        {
            Directory.CreateDirectory(packFolder);
            var target = Path.Combine(packFolder, ScreenRules.BuiltInPack + ".json");
            // Written next to it and moved over it, so a crash mid-write never leaves half a file to load
            var temp = target + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(null, $"couldn't write it: {ex.Message}");
        }
        return new(pack.Version, $"installed v{pack.Version} (had v{haveVersion})");
    }
}
