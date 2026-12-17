# 0005: Agents on remote machines over SSH

- **Status:** Accepted; the first step (terminals in remote tmux, saved machines, status from the screen) is in #174
- **Date:** 2026-12-01
- **Related:** #174, #159, #45, #47, [0003](0003-agent-status-via-http-hooks.md)

## Context

Agents often run on another machine: a build server, a GPU box, a cloud VM. The question is whether they can sit
on the canvas next to local ones, with status, Allow/Deny and resume, and survive both Kovan restarts and dropped
connections. WSL nodes already solve most of the "not on this Windows" problem (#45):

- `WslLauncher.BuildCommandLine` runs the program in an interactive login shell, optionally inside a hidden tmux
  session (`tmux -L kovan`, session `kovan-<node id>`, `new-session -A`, no status bar, no prefix key).
- Closing a persistent node asks "Stop it / Leave it running"; at startup `CheckOrphanSessionsAsync` lists sessions no
  node shows and offers to reopen them.
- Claude Code can't reach the `127.0.0.1` hook listener from WSL, so it gets *command* hooks that pipe each event to
  Windows' `curl.exe`, reading URL and token from `<node id>.endpoint` at every call (the port and token change with
  every Kovan run, the agent in tmux doesn't). The agent mesh (MCP) goes through a stdio shell bridge the same way.
- The conversation is resumed by the shell: `ClaudeSessions` emits `$(ls ~/.claude/projects/*/<id>.jsonl … && echo
  --resume || echo --session-id) <id>`, evaluated on the Linux side.
- Codex status comes from OSC 7501 in the terminal output, Gemini CLI's from screen rules; both only read the terminal.

A remote machine differs from a distro in three ways: there is no interop (no `curl.exe`, no `\\wsl.localhost`),
the link can drop while both ends keep running, and the machine may be shared with other users.

## Connection and saved machines

- **Client:** Windows' own OpenSSH (`%SystemRoot%\System32\OpenSSH\ssh.exe`), resolved like `wsl.exe`. Nothing to
  bundle, and it reads the user's `~/.ssh/config`, `known_hosts` and keys.
- **Key auth:** through the Windows OpenSSH agent service (`ssh-agent`). Kovan never sees a key, passphrase or
  password and stores no secret. If the agent isn't running or holds no key, the node's terminal shows ssh's own
  prompt, which still works because it is a real terminal. Settings can show whether the `ssh-agent` service runs.
- **Saved machine:** display name, an ssh destination (a `~/.ssh/config` alias, or `user@host` and port), and an
  optional default folder. Saved in `settings.json`; no credentials.
- **Hidden commands** (list or kill sessions, read transcripts, the status stream) run `ssh.exe -o BatchMode=yes -o
  ConnectTimeout=10`, so they fail instead of waiting on a prompt nobody sees. A new host key is accepted only in a
  visible terminal (the first node, or a "Test connection" button that opens one), never silently.
- Windows' OpenSSH has no `ControlMaster` multiplexing, so each node is its own ssh connection, plus one control
  connection per machine. That is acceptable for the handful of nodes per machine expected here.

## Persistence: remote tmux

The node's command line becomes `ssh.exe -t [-o ServerAliveInterval=15 -o ServerAliveCountMax=3] <dest> -- exec
"${SHELL:-/bin/sh}" -lic '<script>'`, where `<script>` is exactly what WSL builds today: `CommandScript` wrapped in
`TmuxScript`. ssh joins its arguments and hands them to the remote login shell, the same single level of quoting
`wsl.exe --` has, so `ShellQuote` applies unchanged. Remote nodes are always persistent: without tmux a dropped
connection kills the agent (SIGHUP), which is the main thing this feature should prevent.

**Reconnect.** When `ssh.exe` exits with 255 (connection error) instead of the remote command's own exit code, the
node does not end: it shows "Disconnected from <machine>, reconnecting…" and re-runs the same command line with
backoff (2 s, 5 s, 15 s, then every 30 s; a button retries now). `new-session -A` attaches to the session that kept
running; tmux redraws the screen on attach. Each machine reconnects on its own; a machine that is down doesn't hold
up the others or Kovan's startup. Keep-alives detect a dead link in about 45 s instead of a TCP timeout.

**Kovan restart.** Same as WSL: nodes reattach to their sessions; orphan sessions are found per machine with `tmux -L
kovan list-sessions` over the control connection, but only for machines that answer within the timeout.

## Getting status back to Kovan

Screen rules and OSC 7501 read the terminal, so they need nothing new (but see the tmux caveat below). The question
is Claude Code's hooks and the agent mesh, which today are HTTP calls to `127.0.0.1:<port>` with a per-run token.

### Option A: reverse port forward

`ssh -R` on the node's (or the control) connection makes a listener on the remote side that tunnels to Kovan's
`127.0.0.1:<port>`. The remote side keeps WSL's shape: command hooks call `curl` with URL and token from an endpoint
file Kovan writes over ssh at every connect.

- **Security.** A TCP forward (`-R 127.0.0.1:0:127.0.0.1:<port>`) is reachable by every user and process on the
  remote machine, not just the agent. The token stops forged events, but it has to live in a file on that machine
  (mode 600, still readable by root), and the forward also exposes the MCP endpoint, through which a holder of the
  token can read the Board and message other agents, including local ones. A Unix-socket forward (`-R
  /home/me/.kovan/kovan.sock:127.0.0.1:<port>`, created with `StreamLocalBindMask` 0177, called with `curl
  --unix-socket`) limits access to the user's own account, which is much better. Either way an inbound path into
  the Windows machine exists for as long as the connection does; it reaches only the hook listener, not other ports.
- **Reliability.** The forward lives and dies with one ssh connection. While it's down, hooks fail after their
  3 s timeout and Claude carries on; **those events are lost**, so after reconnecting the node's status is whatever
  the last event said until the next one arrives. Servers can turn forwarding off (`AllowTcpForwarding no`,
  `AllowStreamLocalForwarding no`, common on hardened hosts); a stale socket file needs `StreamLocalBindUnlink yes`
  on the server, which Kovan can't set. Requires `curl` on the remote machine.
- **What it gives.** Two-way calls: the hook's answer (the mesh inbox reminder) and the MCP mesh both work.

### Option B: status file read over the same connection

Command hooks append the event to a per-node file on the remote machine (`cat >> ~/.kovan/events/<node id>.jsonl`,
one JSON object per line; nothing to install, not even curl). Kovan reads it through the machine's control
connection: `tail -c +<offset> -F` the node's file, remembering the byte offset.

- **Security.** No listener anywhere, no token on the remote machine, nothing that can reach into Windows. Another
  user could only forge events by writing into the user's home, which they can't without already owning the
  account. The events dir is created mode 700.
- **Reliability.** Events written while disconnected (or while Kovan is closed) stay in the file and are replayed
  from the saved offset on reconnect, so a permission prompt that came up during an outage shows as waiting as soon
  as the link is back. Kovan truncates a file once it has read past it and the node is idle, so files don't grow.
  Works on servers that forbid forwarding. Latency is that of an open `tail -F` (well under a second).
- **What it lacks.** It's one-way: the hook can't receive the inbox reminder, and the MCP mesh can't run over it.

### Comparison

| | A: reverse forward (Unix socket) | B: status file |
|---|---|---|
| Listener exposed | Remote user's socket, tunnel into Kovan | None |
| Secret on the remote machine | Per-run token | None |
| Events during an outage | Lost | Replayed |
| Works with forwarding disabled | No | Yes |
| Needs on the remote machine | tmux, curl | tmux |
| Agent mesh (MCP), hook answers | Yes | No |

## When the connection drops

- **Status.** The node keeps its last status but shows it as stale (dimmed, "disconnected" badge) instead of claiming
  "working". Allow/Deny are hidden, since keys typed now would go nowhere. The Agents panel groups remote agents by
  machine and marks an unreachable machine offline; its waiting agents don't count toward the taskbar badge until the
  status is confirmed again. With B the confirmation is the replayed events; screen rules are read again on attach
  in either case, which recovers waiting prompts the hooks missed.
- **The agent.** It keeps running in tmux. A permission prompt simply waits, so nothing is lost; a long task
  finishes. If the remote machine itself reboots, the session is gone and the next connect starts the command again,
  which resumes the conversation through the same `--resume`/`--session-id` shell snippet WSL uses (Claude Code's
  transcript lives on the remote machine, keyed by the node id). Codex and others resume however their profile says.
- **Kovan-side features that read files** (titles and context size from the transcript, the dormant node's
  conversation preview, Recent, the Changes panel's git) need remote file access. First version: off for remote
  nodes (as several are for WSL today), so remote agents always start when Kovan opens. Later: read transcript
  heads/tails with `ssh … tail -c` over the control connection and run git with `ssh … git -C`.

**tmux caveat (also affects persistent WSL nodes today):** tmux does not pass escape sequences it doesn't know to
the outer terminal, so Codex's OSC 7501 reports probably never reach Kovan from inside a tmux session. This needs a
test on a WSL persistent Codex node; if confirmed, persistent Codex nodes fall back to screen rules (Codex rules
would need to cover working/waiting, not just folder trust), or Codex gets a hook-based report like Claude Code.

## How much of the WSL path is reusable

- **As is:** `TmuxScript`, `CommandScript`, `SessionName`/`NodeOfSession`, `ShellQuote`, the resume snippet in
  `ClaudeSessions`, the close dialog and the orphan-session flow, `BuildWslSettings`'s structure (command hooks that
  read their target from a file at each call, so tmux-kept agents survive Kovan restarts), OSC 7501 parsing, screen
  rules, `AgentStatusReducer`.
- **Needs a seam:** `WslLauncher` mixes "where commands run" with WSL specifics. Extracting a small target
  abstraction (build the interactive command line, run a hidden command, list/kill tmux sessions) with a WSL and an
  SSH implementation lets `MainViewModel` and `TerminalNodeViewModel` treat both the same (`IsWsl`/`Distro` become a
  target).
- **New:** ssh command lines and saved machines, reconnect with backoff and the disconnected state, the per-machine
  control connection and event reader, remote endpoint/settings files written over ssh instead of to the data dir.
- **Not reusable:** `curl.exe` through interop, `\\wsl.localhost` paths, distro boot waiting, `GitRunner`'s
  `wsl.exe --exec`.

Roughly: launching and persistence are mostly reuse, status transport and reconnect are new, file-reading features
are new and can wait.

## Decision

Worth doing, in phases:

1. Remote terminal nodes over Windows' `ssh.exe` with key auth through the OpenSSH agent, always in remote tmux,
   with automatic per-machine reconnect.
2. Claude Code status through **option B** (status file read over the control connection). It needs no listener,
   no secret on a possibly shared machine and nothing beyond tmux, and it's the only option that keeps events from
   an outage, which is exactly when remote status matters. Codex and Gemini CLI use the terminal as they do locally.
3. The agent mesh for remote agents later and opt-in per machine, through **option A** with a Unix-socket forward
   only (never a TCP forward). If the server refuses the forward, the node works without the mesh.

Not in scope: password auth stored by Kovan, bundling an ssh client, agents on machines without tmux (they run, with
the same "stops when it closes" note WSL shows, and no reconnect).

## Consequences

- Remote agents show up with status and survive both Kovan restarts and network drops; the Windows machine never
  accepts a connection from them in the default setup.
- Remote Claude Code nodes don't get the mesh inbox reminder in hook answers until phase 3.
- Some node features (titles, context size, previews, Changes) are missing for remote nodes at first.
- A second kind of non-local node makes the WSL/SSH seam worth extracting now rather than adding more `IsWsl` checks.

## Proposed implementation issues

1. **Extract a shell target abstraction from WslLauncher.** Move command-line building, hidden commands and tmux
   session listing/killing behind one interface with a WSL implementation; replace `IsWsl`/`Distro` checks in the
   view models with the target. No behaviour change; covered by the existing `WslLauncherTests`.
2. **Saved SSH machines in Settings.** Name, ssh destination (config alias or user@host:port), default folder; a
   "Test connection" that opens a visible terminal; shows whether the Windows `ssh-agent` service runs. No secrets
   stored.
3. **Remote terminal nodes in tmux.** SSH target implementation: `ssh.exe -t` with keep-alives, `TmuxScript`
   reused, profiles can run on a machine, persistent by default; orphan sessions listed per reachable machine.
4. **Reconnect and disconnected state.** Detect ssh exit 255, show "Disconnected, reconnecting…", retry with
   backoff per machine; stale status, hidden Allow/Deny, offline machine in the Agents panel, not counted in the
   waiting badge until confirmed.
5. **Claude Code status from a remote event file.** Command hooks appending to `~/.kovan/events/<node id>.jsonl`
   (written over ssh at connect), one control connection per machine tailing them from a saved offset, replay
   after reconnect, truncation when read and idle.
6. **Verify OSC 7501 through tmux.** Test a persistent WSL Codex node; if tmux drops the reports, add Codex
   working/waiting screen rules for persistent nodes (or another report path), which then covers SSH too.
7. **Agents panel grouped by machine.** Remote agents listed under their machine with its connection state;
   local and WSL agents unchanged.
8. **Remote transcripts and git (later).** Titles, context size, previews and Recent from transcripts read with
   `ssh … tail -c`/`head -c`; Changes panel through `ssh … git -C`.
9. **Agent mesh over a Unix-socket reverse forward (later, opt-in).** `-R <remote socket>:127.0.0.1:<port>` on
   the control connection, stdio MCP bridge with `curl --unix-socket`; the node runs without the mesh if the
   server refuses forwarding.
