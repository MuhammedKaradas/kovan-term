# Agents that open, read and wait on terminals

Agents on the canvas can do more than message each other (the agent mesh): they can open a helper terminal next to
themselves, read another terminal's output and wait for something to happen there. An agent can start a dev server,
wait until it prints `ready`, run its end-to-end tests against it and close it again, all without taking your
keyboard focus or moving the canvas.

The tools come from the same `kovan` MCP server as the rest of the mesh, so every agent Kovan gives the mesh to
(Claude Code and Codex, on Windows and in WSL) has them.

## Tools

| Tool | What it does |
|---|---|
| `node_list` | The terminals the agent can reach, with each agent's status, which ones it opened and which it may type into. |
| `node_spawn` | Opens a terminal to the right of the agent (or the nearest free spot) on the agent's workspace: a shell, by default PowerShell 7, Windows PowerShell or cmd (the first installed), or any non-WSL profile by id or name. `command` is typed into the shell once it's up; `folder` is the agent's own folder or one inside it or inside its repository. The new node doesn't become the current one and nothing focuses it, so the canvas doesn't move (#35). Returns its name. |
| `node_run` | Types into a terminal. A shell gets the text and Enter; an agent gets it as one paste, then Enter. `interrupt: true` presses Ctrl+C first. Control characters in the text are dropped, so an agent can't send escape sequences. |
| `node_read` | The last lines (default 40, at most 200) of a terminal's output, with colors and cursor moves taken out. `screen: true` reads exactly what the screen shows (through UI Automation), which suits full-screen programs such as agents. |
| `node_wait_output` | Waits until the output has a line matching `pattern` (text, case-insensitive, or a .NET regular expression with `regex: true`). It looks at the output since the agent last typed into that terminal, or since it opened, so a line printed just before the call still counts; `new_only: true` waits for new output only. |
| `agent_wait` | Waits until another agent is `idle` (its turn ended), `blocked` (it waits for its user: a permission, a question) or `either`, as Kovan's status tracking sees it (hooks, OSC 7501, screen rules), not a guess from its screen. Right after an agent typed into it, it first waits up to 15 s for it to start working, so the moment before it picks the prompt up doesn't count as idle. |
| `node_close` | Closes a terminal the agent opened and stops its process. |

Waits take `timeout_seconds` (default 30, at most 300). On a timeout the agent gets a plain answer (and, for output,
the terminal's last lines), not an error. A wait holds no thread: it sleeps on the output arriving or on a status
change. Keep it under the agent's own tool-call timeout (Codex gives an MCP call 60 s unless configured otherwise).
At most 16 waits run at once across all agents; more are refused. A wait stops early if the agent's connection closes
(the agent was interrupted). A pattern is matched once over the whole output with one 250 ms budget; a pattern that
runs out of it is answered with an error instead of being tried again.

## What an agent may do

- **Reach:** terminals on its own workspace that are in its project (the same folder, or the same repository for a
  worktree) or in the same group frame, plus the ones it opened. Nothing on other workspaces.
- **Read and wait on:** agents and the terminals it opened. Your own shells only with **Settings → Agents → Let
  agents read your own terminals** (off by default: a shell's scrollback can hold secrets such as `cat .env`).
- **Type:** only into terminals it opened. **Settings → Agents → Let agents type into terminals they didn't open**
  allows typing into the other terminals it reaches too (your shells, other agents). Never into itself.
- **Close:** only terminals it opened. Closing one an agent opened asks nothing.
- **Open:** at most 4 terminals at a time per agent (`meshMaxOpenNodes` in `settings.json`), counting what the
  agents it opened opened in turn, and at most 16 for all agents together; not from WSL agents and not WSL profiles
  yet. Titles are cleaned to one line of printable text.
- **Never fewer prompts:** a node an agent opens never gets Kovan's "without permission prompts" flag, even in a folder
  you trust (also after a restart), and an agent that asks for permissions can't open a profile whose own arguments
  skip them (`--dangerously-skip-permissions`, Codex's bypass, `--yolo`…). An agent can still type any command into
  a shell it opened: that is what the tools are for, so it's the agent's own permission rules that gate it.
- **Everything off:** **Settings → Agents → Let agents open and read terminals**.

A terminal an agent opened shows a robot icon in its header; its tooltip names the agent. That is saved with the
workspace, so after a restart the same agent (same node) can still drive and close it.

An agent's own permission rules still apply to the MCP calls themselves (Claude Code asks before an MCP tool runs
unless it's allowed). The server's instructions and the skill file tell agents not to use a terminal to get around
their permissions; Kovan can't enforce that beyond the rules above.

## The skill file

Kovan ships a short skill file that tells an agent how to use these tools, and to do nothing unless `KOVAN_ENV=1` is
set and the `kovan` tools are there: [`src/KovanTerm/Resources/kovan-skill.md`](../src/KovanTerm/Resources/kovan-skill.md),
copied next to `KovanTerm.exe` as `kovan-skill.md`. Put it in an agent's skills folder (for Claude Code,
`~/.claude/skills/kovan-canvas/SKILL.md`) or paste it into a project's agent instructions. The MCP server's own
instructions already tell connected agents the essentials.

## How it works

- `MeshServer` (MeshServer.Nodes.cs) holds the rules and the waits; it reaches the canvas only through `IMeshCanvas`,
  which `MainViewModel` implements on the UI thread. The rules are unit-tested with an in-memory canvas.
- Each terminal's recent output is kept in a `NodeOutput`: the last 32k characters of raw output (about 64 KB per
  terminal), appended on the terminal's reader thread. Escape sequences are only taken out when an agent reads it.
- The hook server gives an MCP call up to 5 min 15 s (the longest wait plus a margin) instead of the 5 s a hook gets.
  The WSL stdio bridge's curl waits longer than that, and answers a request with a JSON-RPC error when Kovan doesn't
  answer, so the agent never waits on a missing reply.
- Each node has its own secret in its MCP URL and hook header: HMAC-SHA256 of its id keyed with the run's random
  token. Another node's id in the path with your own secret is refused, so an agent can't act as another one just by
  knowing its id. The secrets still sit in per-node files in Kovan's data folder (and in Codex's command line), which
  any program running as you can read: this stops casual impersonation, not a determined local process.
- The node tools' settings are read when Kovan starts and when Settings saves; if `settings.json` can't be read they
  are off.
