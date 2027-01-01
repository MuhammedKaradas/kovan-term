# Changelog

User-visible changes in each release. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
and versions follow [Semantic Versioning](https://semver.org/). The release workflow uses a version's section as its
GitHub release notes, so write it for the people who download it.

## [Unreleased]

### Added

- A GitHub Copilot CLI profile. Copilot already reported working / needs you / done to Kovan; now its node also keeps
  its conversation across restarts, and its folder trust prompt shows as needs you (#172).
- Terminals on other machines over SSH: add a machine in Settings and it gets a shell, a Claude Code and a Codex
  profile. The program runs in a tmux session on that machine, so it keeps running when the connection drops or Kovan
  closes, and the node attaches to it again next time. Kovan stores no password or key (#174).
- Codex shows as needs you when it has queued questions for you above its prompt box; it reported nothing for them, so
  the node kept saying working or idle.

### Changed

- "N waiting" goes to the agent that has waited longest first, instead of the top-left one.
- Closing the current terminal makes the nearest one current, so the Changes panel keeps showing something.

### Fixed

- A frame could stall for 30 ms (up to a few hundred on a busy machine) during the first zoom or pan after opening:
  the first garbage collection now runs while the canvas is idle (#170).

## [0.1.0] - 2026-12-08

The first release: AI coding agents side by side in real terminals on an infinite canvas, on Windows.

### Canvas and terminals

- An infinite canvas with real terminals (Windows Terminal's control and ConPTY) that you move, resize and zoom.
  Snapshots stand in for terminals while the canvas moves, so panning and zooming stay smooth, and terminals outside
  the view sleep while their programs keep running.
- Several workspaces as tabs; agents keep running on hidden ones. The workspace is saved and comes back on start.
- Group frames that move their contents, Markdown notes and web previews next to the terminals.
- Keyboard shortcuts and moving between terminals, find in a terminal, clear its scrollback, more color schemes, a
  color per project.
- Drop files on a terminal to type their paths; web links open in a preview next to the terminal.
- WSL: agents run inside your distros, kept alive in hidden tmux sessions, with their changes and status shown like
  Windows ones.
- A Windows 11 look with light and dark themes, and colour-blind friendly status colours.

### Agents

- Profiles for Claude Code (also on DeepSeek or a local Ollama), Codex, Cursor CLI, Antigravity, OpenCode, Qwen
  Code, Gemini CLI and your own, with environment variables and API keys kept in Credential Manager.
- Each agent's status (working, needs you, done) from Claude Code's hooks, the agents' own reports or their screen,
  with Allow/Deny on the node, a status light on the screen's edge, Windows notifications and a badge on the taskbar
  button.
- Resume each node's conversation, reopen recent Claude Code conversations, and see Claude Code sessions started
  outside Kovan.
- Start an agent in its own git worktree, then merge it back or open a pull request and follow its checks.
- The agent mesh: agents message each other, share a task board and file leases, and open, read and wait on other
  terminals.
- Send one prompt to several agents, or give a Board task to an agent and let the card follow its status.

### Panels

- Home: what needs you and this week's work, on one screen.
- Agents: every agent's status, context and subagents, projects with a waiting agent first, and the Claude, Codex and
  DeepSeek plan limits.
- Changes: the current terminal's git diff with line notes and files marked as viewed.
- Tools: the agents' MCP servers, plugins, skills and hooks.
- Statistics: time, tokens and commits by day, project and model, with a picture to share.

### And

- Voice: dictate into the current terminal with local Whisper, and voice commands in Turkish and English.
- Keeps Windows awake while agents work.
- Tells you when a newer release is out (nothing is downloaded by itself).
- Optionally, updated agent status rules between releases (Settings → About, off by default): when an agent CLI
  changes its prompts, the fix reaches you without a new Kovan. Only the reviewed rules file from this repository, and
  only data.
- Opt-in crash reports and usage statistics, both off until you turn them on.
- Packages: a self-contained zip, a small zip that needs the .NET 10 Desktop Runtime, and winget manifests.

[Unreleased]: https://github.com/MuhammedKaradas/kovan-term/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/MuhammedKaradas/kovan-term/releases/tag/v0.1.0
