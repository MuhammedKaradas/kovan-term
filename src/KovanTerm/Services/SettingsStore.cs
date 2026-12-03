using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using KovanTerm.Models;

namespace KovanTerm.Services;

/// <summary>Reads/writes <see cref="AppSettings"/> as JSON. Default location: <c>%APPDATA%\KovanTerm\settings.json</c>.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string FilePath { get; }

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(AppPaths.DataDirectory, "settings.json");
    }

    /// <summary>The saved settings; defaults if the file is missing or can't be read (settings are never worth a crash).</summary>
    public AppSettings Load() => TryLoad(out var settings) ? settings : new AppSettings();

    /// <summary>
    /// The saved settings (defaults if there's no file yet); <c>false</c> if the file exists but can't be read, for
    /// callers that must fail closed rather than fall back to defaults.
    /// </summary>
    public bool TryLoad(out AppSettings settings)
    {
        settings = new AppSettings();
        if (!File.Exists(FilePath)) return true;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Couldn't read settings, using defaults: {ex.Message}");
            return false;
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Couldn't save settings: {ex.Message}");
        }
    }
}
