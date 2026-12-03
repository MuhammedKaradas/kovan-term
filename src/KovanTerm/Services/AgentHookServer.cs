using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KovanTerm.Models;

namespace KovanTerm.Services;

/// <summary>
/// Receives Claude Code's HTTP hooks: a minimal HTTP server on 127.0.0.1 with a random port. Each request is
/// <c>POST /hook/&lt;node id&gt;</c> with the hook's JSON input and that node's token (<see cref="TokenFor"/>) in
/// <see cref="TokenHeader"/>.
/// It never answers with a decision, so the agent behaves exactly as without Kovan.
/// A plain socket instead of HttpListener: HttpListener needs a URL reservation (admin) on Windows.
/// </summary>
public sealed class AgentHookServer : IDisposable
{
    public const string TokenHeader = "X-Kovan-Token";
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 1024 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly byte[] OkResponse = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    private static readonly byte[] ForbiddenResponse = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    private static readonly byte[] AcceptedResponse = Encoding.ASCII.GetBytes("HTTP/1.1 202 Accepted\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    private static readonly byte[] MethodNotAllowedResponse = Encoding.ASCII.GetBytes("HTTP/1.1 405 Method Not Allowed\r\nAllow: POST\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
    private static readonly byte[] BadRequestResponse = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();

    /// <summary>Random per run; only hook files written by this run can report.</summary>
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public int Port { get; }

    /// <summary>Raised on a thread-pool thread for every valid hook request.</summary>
    public event Action<Guid, AgentEvent>? EventReceived;

    /// <summary>
    /// A hook event from a Claude Code session started outside Kovan (<see cref="OutsideHook"/>), on a thread-pool
    /// thread. Sessions Kovan started report here too; those are told apart by their session id.
    /// </summary>
    public event Action<AgentEvent>? OutsideEventReceived;

    public const string OutsidePath = "/outside";
    public string OutsideUrl => $"http://127.0.0.1:{Port}{OutsidePath}";

    /// <summary>
    /// Optional JSON to answer a hook with (e.g. <c>additionalContext</c> for <c>UserPromptSubmit</c>); called on a
    /// thread-pool thread, so it must be thread-safe. <c>null</c>: an empty answer, the agent carries on as usual.
    /// </summary>
    public Func<Guid, AgentEvent, string?>? HookResponse { get; set; }

    public const string ReportPath = "/report";
    public string ReportUrl => $"http://127.0.0.1:{Port}{ReportPath}";

    /// <summary>
    /// Applies an agent's own report (<see cref="AgentReport"/>), on a thread-pool thread; returns what happened, which
    /// the reporter gets back. Unset: reports are refused.
    /// </summary>
    public Func<AgentReport, AgentReportOutcome>? ReportHandler { get; set; }

    /// <summary>Handles an MCP request body for a node (thread-pool thread); <c>null</c> = no body (a notification).</summary>
    public Func<Guid, string, CancellationToken, Task<string?>>? McpHandler { get; set; }

    /// <summary>The longest an MCP call may take: the longest mesh wait, plus a margin.</summary>
    public static readonly TimeSpan McpTimeout = Mesh.MeshServer.MaxWait + TimeSpan.FromSeconds(15);

    public AgentHookServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    public string UrlFor(Guid nodeId) => $"http://127.0.0.1:{Port}/hook/{nodeId:D}";

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            _ = Handle(client);
        }
    }

    private async Task Handle(TcpClient client)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            var stream = client.GetStream();
            var request = await ReadRequest(stream, timeout.Token);
            var response = request switch
            {
                null => BadRequestResponse,
                // MCP: the token is in the URL, since not every agent can send custom headers to an MCP server
                // Each node has its own token, so a node can't speak for another one by putting its id in the path
                { } r when ParseMcpPath(r.Path) is var (mcpNode, mcpToken) =>
                    !TokenMatches(mcpToken, TokenFor(mcpNode)) ? ForbiddenResponse
                    : r.Method != "POST" ? MethodNotAllowedResponse
                    : await HandleMcp(mcpNode, r.Body, stream) is { } json ? JsonResponse(json)
                    : AcceptedResponse,
                { Path: OutsidePath } r =>
                    !TokenMatches(r.Token, Token) ? ForbiddenResponse
                    : r.Method == "POST" && ParseEvent(r.Body) is { } e ? RaiseOutside(e)
                    : BadRequestResponse,
                // Reports carry the run token from the endpoint file; the node is found from the reporting process
                { Path: ReportPath } r =>
                    !TokenMatches(r.Token, Token) ? ForbiddenResponse
                    : r.Method == "POST" ? Report(r.Body)
                    : BadRequestResponse,
                { } r when ParsePath(r.Path) is { } nodeId =>
                    !TokenMatches(r.Token, TokenFor(nodeId)) ? ForbiddenResponse
                    : r.Method == "POST" && ParseEvent(r.Body) is { } e ? Raise(nodeId, e)
                    : BadRequestResponse,
                { } r when !TokenMatches(r.Token, Token) => ForbiddenResponse,
                _ => BadRequestResponse,
            };
            // A long MCP call (a wait) used up the read timeout: the answer gets its own
            using var write = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            write.CancelAfter(RequestTimeout);
            await stream.WriteAsync(response, write.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            Debug.WriteLine($"Hook request failed: {ex.Message}");
        }
    }

    /// <summary>
    /// An MCP call may wait (the mesh's <c>node_wait_output</c>, <c>agent_wait</c>) far longer than a hook request:
    /// it gets <see cref="McpTimeout"/>, and holds no thread while it waits.
    /// </summary>
    private async Task<string?> HandleMcp(Guid node, byte[] body, Stream stream)
    {
        if (McpHandler == null) return null;
        using var call = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        call.CancelAfter(McpTimeout);
        // The client sends nothing after its request: the stream ending means it gave up (the agent was interrupted),
        // and a wait it started stops instead of running to its timeout
        using var watch = new CancellationTokenSource();
        _ = WatchDisconnect(stream, call, watch.Token);
        try
        {
            return await McpHandler(node, Encoding.UTF8.GetString(body), call.Token);
        }
        finally
        {
            watch.Cancel();
        }
    }

    private static async Task WatchDisconnect(Stream stream, CancellationTokenSource call, CancellationToken stop)
    {
        try
        {
            var buffer = new byte[1];
            if (await stream.ReadAsync(buffer, stop) == 0) call.Cancel();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The call ended first, or the connection broke (its answer will fail to send anyway)
        }
    }

    private byte[] Raise(Guid nodeId, AgentEvent e)
    {
        EventReceived?.Invoke(nodeId, e);
        return HookResponse?.Invoke(nodeId, e) is { } json ? JsonResponse(json) : OkResponse;
    }

    private byte[] Report(byte[] body)
    {
        var outcome = AgentReport.Parse(body) is { } report && ReportHandler is { } handler ? handler(report) : AgentReportOutcome.Invalid;
        var json = $"{{\"ok\":{(outcome.IsOk() ? "true" : "false")},\"result\":\"{outcome.Code()}\"}}";
        return outcome.IsOk() ? JsonResponse(json)
            : JsonResponse(json, outcome == AgentReportOutcome.Busy ? "503 Service Unavailable" : "400 Bad Request");
    }

    private byte[] RaiseOutside(AgentEvent e)
    {
        OutsideEventReceived?.Invoke(e);
        return OkResponse;
    }

    private static byte[] JsonResponse(string json, string status = "200 OK")
    {
        var body = Encoding.UTF8.GetBytes(json);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        return [.. head, .. body];
    }

    public string McpUrlFor(Guid nodeId) => $"http://127.0.0.1:{Port}/mcp/{nodeId:D}/{TokenFor(nodeId)}";

    /// <summary>
    /// A node's own secret for its hooks and its MCP URL: HMAC-SHA256 of its id, keyed with this run's
    /// <see cref="Token"/>. Knowing another node's id isn't enough to act as it.
    /// </summary>
    public string TokenFor(Guid nodeId) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.ASCII.GetBytes(Token), Encoding.ASCII.GetBytes(nodeId.ToString("D"))));

    /// <summary>Node and token from <c>/mcp/&lt;guid&gt;/&lt;token&gt;</c>; <c>null</c> for anything else.</summary>
    public static (Guid Node, string Token)? ParseMcpPath(string path)
    {
        if (!path.StartsWith("/mcp/", StringComparison.Ordinal)) return null;
        var parts = path["/mcp/".Length..].Split('/', 2);
        return parts.Length == 2 && Guid.TryParse(parts[0], out var id) ? (id, parts[1]) : null;
    }

    private static bool TokenMatches(string? token, string expected) =>
        token != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(expected));

    private sealed record Request(string Method, string Path, string? Token, byte[] Body);

    private static async Task<Request?> ReadRequest(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        var length = 0;
        int headerEnd;
        while ((headerEnd = IndexOfHeaderEnd(buffer, length)) < 0)
        {
            if (length == buffer.Length) return null;
            var n = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (n == 0) return null;
            length += n;
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine is not [var method, var path, _]) return null;

        string? token = null;
        var contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals(TokenHeader, StringComparison.OrdinalIgnoreCase)) token = value;
            else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) && !int.TryParse(value, out contentLength)) return null;
        }
        if (contentLength is < 0 or > MaxBodyBytes) return null;

        var body = new byte[contentLength];
        var already = Math.Min(length - (headerEnd + 4), contentLength);
        Array.Copy(buffer, headerEnd + 4, body, 0, already);
        await stream.ReadExactlyAsync(body.AsMemory(already), ct);
        return new Request(method, path, token, body);
    }

    private static int IndexOfHeaderEnd(byte[] buffer, int length) =>
        buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);

    /// <summary>Node id from <c>/hook/&lt;guid&gt;</c>; <c>null</c> for anything else.</summary>
    public static Guid? ParsePath(string path) =>
        path.StartsWith("/hook/", StringComparison.Ordinal) && Guid.TryParse(path["/hook/".Length..], out var id) ? id : null;

    /// <summary>The fields Kovan uses from a hook's JSON input; <c>null</c> if it isn't one.</summary>
    public static AgentEvent? ParseEvent(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "hook_event_name") is not { } name) return null;
            return new AgentEvent(name, Str(root, "session_id"), Str(root, "tool_name"), Str(root, "notification_type"),
                Str(root, "transcript_path"), Str(root, "agent_id"), Str(root, "agent_type"), Str(root, "cwd"));
        }
        catch (JsonException)
        {
            return null;
        }

        static string? Str(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
