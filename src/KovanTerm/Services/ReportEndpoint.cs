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

    public void Write(string url, string token)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, $"{url}\n{token}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Couldn't write the report endpoint: {ex.Message}");
        }
    }

    public void Delete()
    {
        try { File.Delete(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
