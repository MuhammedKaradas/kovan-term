# 0007: Keeping terminals alive in a background host process

- **Status:** Deferred (go later, with a gate; see Decision)
- **Date:** 2026-12-01
- **Related:** #158, #13, #30, #45, [0002](0002-terminal-dependency-risk.md), [0003](0003-agent-status-via-http-hooks.md)

## Context

Every pseudo-console is owned by the Kovan process. `WindowsTerminalSurface` wraps `EasyTerminalControl`, whose
`TermPTY` creates the pseudo-console and the program in the UI process. When that process ends (the window is
closed, an update replaces it, it crashes), the pseudo-console handles close, `OpenConsole.exe` exits and every agent
turn in progress dies with it. Resume (#13) brings the conversation back, not the running turn. WSL nodes can already
survive in a hidden tmux session (#45); Windows nodes can't.

The question (#158): can a separate process (`KovanHost`) own the pseudo-consoles and keep each session's screen,
with the UI attaching over a named pipe? What does it cost, and what does it break?

## Can the terminal control render a stream fed by another process?

Yes, but not through `EasyTerminalControl` itself. Checked against the pinned packages (EasyWindowsTerminalControl
1.0.38, CI.Microsoft.Terminal.Wpf 1.25.260303002) by reflection:

- `EasyTerminalControl` always drives a `TermPTY`. Its start path (`TermInit`, `StartTerm`) is private and
  `TermPTY.Start(...)` (which creates the pseudo-console and the process) isn't virtual. `ConPTYTerm` can be swapped,
  but only for another `TermPTY`, i.e. another local pseudo-console. Its "detach and re-attach" feature moves a live
  `TermPTY` between controls **in the same process**.
- Underneath, Windows Terminal's `TerminalControl` (`Microsoft.Terminal.Wpf`) takes any
  `ITerminalConnection`: `Start()`, `WriteInput(string)`, `Resize(rows, cols)`, `Close()` and a `TerminalOutput`
  event. `TermPTY` is just one implementation of it.
- Verified in the replay spike below: a `TerminalControl` with a fake `ITerminalConnection` that has no pseudo-console
  behind it renders whatever is raised on `TerminalOutput`.

So the remote case is a second `ITerminalSurface` (#30) built on `TerminalControl` plus a `PipeTerminalConnection`,
not a new rendering backend. It has to redo the little that `EasyTerminalControl` adds on top: theme and font
(`SetTheme`), win32-input-mode, input capture flags, read-only. `TerminalHost.CreateSurface` picks the surface per
node. Everything that works on the rendered control stays as it is: snapshots (`PrintWindow` of the UI's HWND), the
UI Automation screen reader, link reading, search, clipping, sleeping.

## Proposed architecture

```
Kovan (UI)                                     KovanHost (no window, per user and logon session)
 TerminalControl ← PipeTerminalConnection ═══╗  ┌ session 1: pseudo-console → OpenConsole → cmd → claude
 TerminalControl ← PipeTerminalConnection ═══╬══╡ session 2: …     + output tail buffer, modes, size
 (one pipe, multiplexed frames)              ║  └ …
```

- **Host:** a small console-less .NET exe with its own ConPTY wrapper (the pseudo-console part of `TermPTY` is a few
  hundred lines; the host should not load WPF). It owns the pseudo-consoles, the processes, and per session: the
  size, a tail of raw output (ring buffer, e.g. 1-2 MB), and the terminal modes seen in that output (alternate screen,
  bracketed paste, mouse modes, cursor visibility, win32-input-mode).
- **Protocol:** one pipe per UI connection, length-prefixed frames `[type][session][length][payload]`: `Hello`
  (protocol version, capabilities), `Open`/`Attach`/`Detach`/`Kill`, `Input`, `Output`, `Resize`, `Exited`,
  `List`. Output is forwarded as **raw bytes** from the pseudo-console's pipe; the host never decodes or parses VT.
- **Attach / replay:** the UI creates a fresh control, the host sends a reset, the saved modes, then the output tail
  cut at a safe boundary (not inside an escape sequence), then live output. After attaching, the host nudges the size
  (resize by one row and back) so full-screen programs repaint themselves, the way a tmux reattach does. A headless
  VT emulator in the host (an exact screen like tmux keeps) was considered and rejected for now: it parses every byte
  twice, and VT parsing is already most of the CPU with many busy terminals (architecture.md, sleeping terminals).

## Measurements

Throwaway spikes, not committed. Ryzen 7 5800X3D, Windows 11 Pro 26200, .NET 10, Release builds, ConPTY from the
pinned `Microsoft.Windows.Console.ConPTY` 1.24 package (so `OpenConsole.exe`). Two runs of each configuration;
ranges below cover both.

**Spike 1, host + pipe (console app).** `bench direct 10` opens 10 `cmd.exe /k prompt $G` sessions with `TermPTY`
in-process. `bench pipe 10` starts a host process that owns the same 10 `TermPTY` sessions and talks to the bench over
one `NamedPipeServerStream` (`PipeOptions.CurrentUserOnly | Asynchronous`, byte mode, multiplexed frames). The
benchmark's std handles are cleared first; an inherited redirected stdout makes children bypass the pseudo-console.

| | In-process (today) | Through host + pipe |
|---|---|---|
| Keystroke echo, median (400 × `a` + DEL over 10 sessions) | 0.074-0.077 ms | 0.193-0.231 ms |
| Keystroke echo, p90 | 0.12-0.13 ms | 0.25-0.39 ms |
| Bare pipe round trip, 1 B / 4 KB / 64 KB | – | 0.067-0.075 / 0.088-0.103 / 0.13-0.18 ms median |
| Process owning 10 idle sessions, private / working set | +6 MB / +13 MB over the bare process | host 7 → 14 MB / 25 → 41 MB |
| 10 × `OpenConsole` + `cmd`, private / working set | 84 MB / 165 MB | 80-83 MB / 162 MB |
| Flood: 10 sessions × 20,000 lines at once (35 MB) | 3.6 s wall, 1.2-1.3 s CPU | 3.6-4.1 s wall, 15-17 s CPU (host + receiver) |

- **Latency:** the pipe adds ~0.12-0.15 ms per keystroke round trip, ~1 % of a 60 Hz frame. Both modes show p99
  around 15 ms; that's the same in-process too (timer/scheduling noise), not the pipe.
- **Memory:** the host costs a ~7 MB private / ~25 MB working-set baseline plus ~0.7 MB private per session; the
  UI process sheds about the same per-session amount. The output tail adds its size per session (1 MB × 10 = 10 MB).
  `OpenConsole` + the shell dominate either way.
- **Throughput:** the pipe doesn't slow output down (wall time is set by ConPTY), but **the spike's forwarding is
  expensive**: `TermPTY` raises ~200,000 small chunks (~175 B) for that flood, and forwarding each as a frame
  (UTF-16 → UTF-8, a frame per chunk, a reader thread per side) took ~12× the CPU of reading in-process. Coalescing
  writes cut the number of pipe writes in half but not the CPU. This is the spike's design, not a property of pipes
  (the bare round trips above are cheap), but a usable host must forward raw bytes in large reads; **that hasn't been
  built or measured yet**. Real agents print far less than this flood, but a build log or a test run can come close.
- **Pipe ACL:** the DACL `CurrentUserOnly` produced, read back with `GetAccessControl()`:
  `D:(A;;0x1f019f;;;S-1-5-21-…-1001)`: one allow entry for the current user, nothing for Everyone, Administrators or
  SYSTEM.

**Spike 2, replay cost (WPF app).** A `TerminalControl` with a fake `ITerminalConnection` in a 1000 × 620 window;
after a full reset, N bytes are raised on `TerminalOutput` in 16 KB chunks (the size `TermPTY` reads) on the UI
thread, which is how long the UI thread is blocked. Data is synthetic: "plain log" is colored compiler-warning lines;
"TUI frames" moves up over a 20-line region and redraws it with 24-bit colors, like an agent's spinner. The fake
connection never received a `Resize`, so the control parsed at its default size.

| Replayed | Plain log | TUI frames |
|---|---|---|
| 64 KB | 1.4 ms | 1.2 ms |
| 256 KB | 4.4 ms | 3.5 ms |
| 1 MB | 8.9 ms | 13.9 ms |
| 4 MB | 26.4 ms | 56.0 ms |

Replaying a 1 MB tail costs ~10-15 ms per terminal, so reattaching 10 terminals at once is ~0.1-0.15 s of UI thread
if done in one go; spread over dispatcher idle time it isn't noticeable. Working set grew 2-8 MB per replay (the
control's buffer).

**Not measured:**
- Frame time with 10 nodes (`KOVAN_PERF_SELFTEST`) through a host. There's no host-backed surface in the app to
  measure. Reasoned: rendering, snapshots and sleeping don't change (same control, same HWND, output arriving on a
  background thread as `TermPTY`'s does today), so the expected difference is the forwarding CPU above, which competes
  with the UI only under heavy output.
- Replay fidelity with real agents (Claude Code, Codex) after a mid-turn reattach, and whether ConPTY itself can be
  made to repaint on attach.
- Optimized raw-byte forwarding CPU.

## Answers to the issue's questions

**Snapshot mode and sleeping nodes.** Unchanged: both work on the UI's HWND, which still exists. The snapshot cache's
dirty flag comes from `ITerminalSurface.Output`, which the pipe surface raises the same way. A later option is to
detach sleeping (off-screen) terminals completely, freeing the control while the host buffers; waking would then cost
one replay (above). Not part of the first version.

**Agent status after a reattach.** Hooks are the catch. Claude Code nodes on Windows get HTTP hooks and the mesh MCP
URL with the port and token of that Kovan run (0003). An agent that outlives the UI would keep posting to a dead
port. Survivors need what WSL nodes already have: an endpoint read at every call (command hooks reading
`<node id>.endpoint`, at the cost of a process per event), or a port and token that stay the same across runs (saved in
the data folder, reused when free). The second is cheaper and should be tried first.

**Lifetime.**
- The UI starts the host on demand, the first time a node is opened with "keep running"; the host is not a child of
  the UI's job, so it survives it.
- The host exits when it has no sessions and no UI for 30 s, on "Quit and stop agents", or at logoff.
- While no UI is attached and sessions run, the host shows a tray icon ("2 agents running": Open Kovan, Stop all),
  reusing the `Shell_NotifyIcon` approach of `TrayNotifier`. With a UI attached the UI owns notifications.
- No start with Windows: pseudo-consoles don't survive a reboot anyway, and Resume (#13) covers that.
- Opt-in per node, like WSL's "Keep running when Kovan closes", so the default behavior (closing Kovan stops its
  agents) doesn't change. A global default can come later.

**Updates and protocol versioning.**
- Kovan ships as a zip (self-contained, or the small one winget installs as portable); updating replaces files in
  place. A running host would lock its exe, so the UI copies the host into
  `%LOCALAPPDATA%\KovanTerm\host\<host version>\` and runs it from there.
- `Hello` carries a protocol version: major for breaking changes, capability flags for additive ones. The pipe name
  includes the major version (`KovanHost-<user SID>-<session id>-v<major>`).
- A new UI that speaks a newer major starts a new host for new sessions and keeps talking to the old one through an
  N-1 client until its sessions end. Sessions can't be handed between hosts.
- The host stays small and dull on purpose, so its protocol rarely changes.

**Security.**
- The pipe's DACL holds only the current user (measured above). `CurrentUserOnly` on the client also checks that the
  pipe's owner is the current user, which stops another user from squatting the name. The host should also create
  the pipe with `FILE_FLAG_FIRST_PIPE_INSTANCE`, so it fails if the name already exists (not checked whether .NET
  sets it for a single instance).
- Remote clients: add an explicit deny entry for `NETWORK` (S-1-5-2), or create the pipe with
  `PIPE_REJECT_REMOTE_CLIENTS`. Whether .NET sets the latter wasn't checked.
- Low-integrity and AppContainer processes should get no access: the DACL has no `ALL APPLICATION PACKAGES` entry,
  and the pipe should carry the host's medium integrity label. To be verified in step 3.
- What the pipe grants (start any command, type into any session) is no more than any process of the same user can
  already do, so it doesn't cross a privilege boundary.
- An elevated Kovan and a non-elevated host don't match on owner; the elevated UI would start its own host.

## Decision

**Go later.** The approach is feasible: the terminal control renders from another process's output through
`ITerminalConnection`, the pipe adds ~0.15 ms per keystroke, the host costs ~7 MB private, replay of a 1 MB tail
takes ~10-15 ms, and snapshot mode and sleeping are unaffected. It isn't scheduled now because three things are
unproven and each could change the design:

1. Forwarding CPU under heavy output. The spike cost ~12× in-process.
2. Replay fidelity for agents in the middle of a turn.
3. Agent hooks and the mesh after the UI restarts.

Gate: step 1 below must bring the flood's forwarding CPU to at most 2× in-process. Otherwise the record is revisited.

### Steps, when picked up

1. **Raw-byte forwarding benchmark:** a host with its own ConPTY wrapper (no WPF) forwarding raw output bytes in
   large reads, re-run against the flood above. Must pass the gate.
2. **`PipeTerminalConnection` + `RemoteTerminalSurface`** on `TerminalControl`, with an in-process loopback
   transport so it can run in tests and in `KOVAN_PERF_SELFTEST` without a host. Measure frame time with 10 nodes
   against `WindowsTerminalSurface`.
3. **KovanHost v1:** sessions, tail buffer and mode tracking, the protocol with `Hello` and versioning, the pipe ACL
   (with the network deny), started from a versioned copy, exiting when idle.
4. **Stable hook endpoint:** keep the port and token across runs (or route hooks through the host) so surviving
   agents keep reporting status and reaching the mesh.
5. **UI:** "Keep running when Kovan closes" for Windows nodes (shared with WSL's), reattach on startup like the tmux
   sessions, close-node question, the host's tray icon. Test replay by hand with Claude Code and Codex mid-turn.
6. **Later, optional:** detach sleeping terminals to save UI memory; a crash in the UI reattaching automatically.

## Consequences

- No change now. Windows agents still stop with Kovan; WSL users can use tmux nodes.
- When built, the per-node opt-in keeps today's behavior as the default, and the terminal layer gains a second
  `ITerminalSurface`, which also exercises the abstraction 0002 relies on.
- A second long-lived process to version, update and support, and a protocol that must stay compatible across
  releases.
