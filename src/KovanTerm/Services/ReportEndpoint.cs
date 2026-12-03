using System.IO;

namespace KovanTerm.Services;

/// <summary>
/// Where agents' integrations send their reports while Kovan runs: a file with the report URL and the per-run token,
/// named by <c>KOVAN_ENDPOINT</c>. A file rather than variables, so the token isn't copied into every process's
/// environment, and a stale address isn't used after Kovan restarts.
/// </summary>
public sealed class ReportEndpoint(string? path = null)
{
    public string Path { get; } = path ?? System.IO.Path.Combine(AppPaths.DataDirectory, "kovan.endpoint");

    private string? _written;

    public void Write(string url, string token)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            _written = $"{url}\n{token}\n";
            File.WriteAllText(Path, _written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Couldn't write the report endpoint: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes the file if it's still the one this run wrote: a second Kovan started on the same data folder may have
    /// replaced it, and its terminals still need it.
    /// </summary>
    public void Delete()
    {
        try
        {
            if (_written != null && File.Exists(Path) && File.ReadAllText(Path) == _written) File.Delete(Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
