using KovanTerm.Models;

namespace KovanTerm.Services.Mesh;

/// <summary>A terminal on the canvas, as the mesh's node tools see it.</summary>
/// <param name="Name">Unique display name, e.g. "npm run dev (a1b2)" (the same form as <see cref="MeshAgent.Name"/>).</param>
/// <param name="ProjectKey">The project the terminal works in (its repository for a worktree), normalized; <c>null</c> without a folder.</param>
/// <param name="Folder">Its working folder.</param>
/// <param name="GroupId">The group frame it sits in, if any.</param>
/// <param name="IsAgent">An AI agent runs in it (rather than a shell or another program).</param>
/// <param name="OpenedBy">The agent that opened it with <c>node_spawn</c>; <c>null</c> for terminals the user opened.</param>
/// <param name="IsWsl">Runs in WSL (folders are Linux paths).</param>
/// <param name="CanTakeInput">Its program is running (not waiting to start, not failed to start).</param>
public sealed record MeshNode(Guid Id, string Name, Guid WorkspaceId, string? ProjectKey, string? Folder, Guid? GroupId,
    bool IsAgent, NodeStatus Status, Guid? OpenedBy, bool IsWsl = false, bool CanTakeInput = true);

/// <summary>What <c>node_spawn</c> asked for.</summary>
/// <param name="Profile">A profile's id or name (e.g. "powershell", "Claude Code"); <c>null</c>: the default shell.</param>
/// <param name="Command">Typed into the new shell once it's up, e.g. <c>npm run dev</c>.</param>
/// <param name="Folder">Absolute working folder, already checked by the server.</param>
/// <param name="Title">The node's name; <c>null</c>: the command or the profile's name.</param>
public sealed record MeshSpawn(string? Profile, string? Command, string Folder, string? Title);

/// <summary>The user's settings for the node tools (Settings → Agents).</summary>
/// <param name="Enabled">Agents may open, drive and close terminals at all.</param>
/// <param name="WriteToAnyNode">Agents may type into terminals they didn't open (in their project or group).</param>
/// <param name="MaxOpenNodes">
/// How many terminals one agent may have open at once, counting the ones those opened in turn (a chain of agents
/// opening agents shares one allowance).
/// </param>
/// <param name="ReadAnyTerminal">
/// Agents may read and wait on the user's own terminals (shells) in their project or group, not only on agents and on
/// what they opened. Off by default: a shell's scrollback can hold secrets (<c>cat .env</c>).
/// </param>
public sealed record MeshNodePolicy(bool Enabled = true, bool WriteToAnyNode = false, int MaxOpenNodes = MeshNodePolicy.DefaultMaxOpenNodes,
    bool ReadAnyTerminal = false)
{
    public const int DefaultMaxOpenNodes = 4;
    /// <summary>All agents together never have more open than this.</summary>
    public const int MaxAgentOpenedNodes = 16;

    /// <summary>Everything off: used when the settings can't be read.</summary>
    public static MeshNodePolicy Off { get; } = new(Enabled: false);
}

/// <summary>
/// The canvas, for the mesh's node tools (<see cref="MeshServer"/>). The app's implementation runs the changes on the
/// UI thread; every member can be called from any thread. The server decides what an agent may do; this only does it.
/// </summary>
public interface IMeshCanvas
{
    /// <summary>The terminals on every workspace (not notes, previews or groups), a snapshot.</summary>
    IReadOnlyList<MeshNode> Nodes { get; }

    MeshNodePolicy Policy { get; }

    /// <summary>
    /// Opens a terminal next to <paramref name="caller"/>, on its workspace, marked as opened by it. Doesn't take focus,
    /// select it or move the canvas. Throws <see cref="MeshException"/> if it can't (unknown profile…).
    /// </summary>
    Task<MeshNode> SpawnAsync(MeshNode caller, MeshSpawn request);

    /// <summary>Types text into the node's terminal, as if the user had; <c>false</c> if it has no running terminal.</summary>
    Task<bool> WriteAsync(Guid node, string text);

    /// <summary>The node's visible screen as text; <c>null</c> if it can't be read (not shown yet, closed).</summary>
    Task<string?> ReadScreenAsync(Guid node);

    /// <summary>The node's recent output; <c>null</c> until its terminal has started.</summary>
    NodeOutput? OutputOf(Guid node);

    /// <summary>Closes the node without asking (only nodes an agent opened get here) and stops its process.</summary>
    Task CloseAsync(Guid node);

    /// <summary>Raised on any thread when nodes come and go or a status changes.</summary>
    event Action? Changed;
}
