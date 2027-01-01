<p align="center"><img src="docs/images/logo.png" alt="" width="96"></p>

<h1 align="center">Kovan Term</h1>

<p align="center"><b>English</b> · <a href="README.tr.md">Türkçe</a></p>

A lightweight Windows app that runs AI coding agents (Claude Code, Codex, Antigravity…) side by side on
an **infinite canvas**, each in its own **real terminal**.

> ⚠️ Early days: 0.1.0 is the first release, so expect rough edges. What's next: [docs/roadmap.md](docs/roadmap.md)

![Four agents on the canvas: two Claude Code nodes, OpenCode and Codex](docs/images/canvas.png)

<sub>Two Claude Code agents, OpenCode and Codex working on one small project. All four wait for your approval: Allow and Deny are on their title bars and in the Agents panel.</sub>

## Why?

Juggling several agents across terminal tabs is hard. Electron-based canvas apps (OpenCove, TermCanvas)
solve this but are heavy. Kovan Term goes after the same idea with native .NET/WPF and Windows
Terminal's GPU-accelerated terminal control, keeping resource usage low: 4 terminals use ~190 MB of RAM,
about 3.5× less than an xterm.js-in-WebView2 equivalent
([measurement](docs/decisions/0002-terminal-dependency-risk.md)).

## Features

- Infinite canvas you can pan and zoom
- Real terminals as draggable, resizable nodes on the canvas
- Profiles: PowerShell, cmd, Claude Code (also on DeepSeek or a local Ollama), Codex, Antigravity, Cursor CLI, OpenCode, Qwen Code, GitHub Copilot CLI, Gemini CLI, plus your own ([docs/profiles.md](docs/profiles.md))
- WSL: a shell, Claude Code, Codex and Antigravity for each installed distro, started in a Linux directory
- Other machines over SSH: a shell, Claude Code and Codex on a build server or a cloud VM, in a tmux session there that keeps running when the connection drops or Kovan closes ([docs/profiles.md](docs/profiles.md#machines-reached-over-ssh))
- Pick a working directory; right-click the canvas for "New terminal here"
- Send one prompt to several agents at once, e.g. to compare Claude Code, Codex and Antigravity on the same task
- Agents can open a helper terminal next to them (a dev server, a test run) without taking your focus, read other terminals and wait for output or for another agent ([docs/agent-node-tools.md](docs/agent-node-tools.md))
- Windows notifications when an agent needs you or finishes while you're in another app; click to go to it
- Optionally, Claude Code sessions you started elsewhere (VS Code, Windows Terminal) in the Agents panel, with a notification when one needs you ([docs/outside-sessions.md](docs/outside-sessions.md))
- Drop files or screenshots on a terminal to give their paths to the agent
- Home: who needs you and who's at work on every workspace, today's and this week's work, plan limits, pull requests and open tasks on one screen (`Ctrl+Shift+J`)
- Tools: the MCP servers, plugins, skills, subagents, commands and hooks Claude Code and Codex have set up, in one window (`Ctrl+Shift+U`)
- Statistics: time and tokens by day, project and model, from Claude Code's and Codex's own session files
- Several workspaces (e.g. one per project) as tabs; agents on hidden ones keep running and show when they wait
- The workspace is saved automatically and restored on startup
- Dictation: speak to type into a terminal, transcribed on your computer with Whisper (`Ctrl+Shift+Space`)
- Voice commands in Turkish and English: "go to the waiting agent", "tell Claude to run the tests" (`Ctrl+Shift+K`)
- Find in a terminal (`Ctrl+Shift+H`) and clear its scrollback (`Ctrl+Shift+L`)
- Keyboard shortcuts: switch between terminals, fit all, zoom to a terminal ([docs/shortcuts.md](docs/shortcuts.md))
- Smooth panning and zooming with "snapshot mode"; off-screen terminals sleep
- Windows 11 look (Mica, Fluent controls) with light, dark or follow-Windows themes, and terminal color schemes such as Dracula, Nord, Tokyo Night and Catppuccin

## Screenshots

| | |
|---|---|
| ![Changes panel](docs/images/changes.png) | ![Board](docs/images/board.png) |
| **Changes**: what the agents changed in the selected project, as a diff | **Board**: tasks for the agents, which they pick up and mark done themselves |
| ![Statistics window](docs/images/statistics.png) | ![Light theme](docs/images/light.png) |
| **Statistics**: time, tokens and commits by day, project and model | The light theme |

## Requirements

- Windows 10 1903+ / Windows 11
- The CLIs for the agents you want to use (e.g. `claude`) on your `PATH`

## Install

Download `KovanTerm-<version>-win-x64.zip` from the
[Releases](https://github.com/MuhammedKaradas/kovan-term/releases) page, extract it to a folder and run
`KovanTerm.exe`. No .NET installation needed. The executable isn't signed yet, so if SmartScreen warns
you, choose "More info → Run anyway".

With the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) installed,
`KovanTerm-<version>-win-x64-small.zip` (~6 MB instead of ~62 MB) works the same.

When it opens, Kovan asks GitHub whether a newer release exists and shows a button if one does; nothing is
downloaded or installed for you. Turn it off in Settings → About. There you can also let Kovan fetch updated agent
status rules between releases (off by default): a data file from this repository, not code
([docs/screen-rules.md](docs/screen-rules.md#updates-between-releases)).

Release builds also ask once whether to send crash reports and usage statistics; both are off unless you agree. A
crash report has the error and versions only, with paths and names removed
([docs/crash-reports.md](docs/crash-reports.md) lists every field). Usage statistics are daily counts from a fixed
list of events such as "a Codex node was opened" ([docs/usage-stats.md](docs/usage-stats.md) lists them all).

## Run from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/MuhammedKaradas/kovan-term.git
cd kovan-term
dotnet run --project src/KovanTerm -c Release
```

## Documentation

- [Architecture](docs/architecture.md)
- [Profiles](docs/profiles.md)
- [Keyboard shortcuts](docs/shortcuts.md)
- [Roadmap](docs/roadmap.md)
- [Architecture decision records](docs/decisions/)
- [Contributing](CONTRIBUTING.md): how to build, test and send a change
- [Code of conduct](CODE_OF_CONDUCT.md)
- [Security policy](SECURITY.md): report vulnerabilities privately
- [Privacy](docs/privacy.md): every connection Kovan makes, and how to turn it off

## Acknowledgements

Kovan Term began as a lightweight, Windows-native take on canvas-based agent apps. As it grew, it learned a great
deal from **[omux](https://github.com/onurozcan/omux)** by Onur Özcan ([onurozcan](https://github.com/onurozcan)): a native macOS
app (SwiftUI) that runs Claude Code and Codex sessions side by side, each on its own branch. Thank you for building it
in the open.

On a Mac you can use omux itself. On Linux, [omux for Linux](https://github.com/radioheavy/omux-linux) by
İsmail Oktay Dak ([radioheavy](https://github.com/radioheavy)) brings the same app there (GTK 4, Rust). Kovan Term isn't a port: it's
a canvas of its own for Windows that learned from omux.

Many of Kovan Term's features follow omux's lead, among them:
- reading Codex's status from its OSC 7501 reports, and answering permission prompts from outside the terminal;
- the Changes panel with notes sent to the agent;
- a worktree's pull request status, and its failed checks sent to the agent;
- notifications, the status light and keeping the computer awake;
- naming terminals after their conversation, and dropping files on a terminal;
- statistics of time and tokens.

The code is Kovan Term's own (C#/WPF), but how several of these work was learned from omux's source (MIT).

Where it goes its own way:
- an infinite canvas with notes, groups, web previews and workspaces;
- dictation and voice commands;
- an agent mesh with messages, a task board and file leases, where agents can also open, read and wait on terminals;
- agents inside WSL;
- one prompt sent to several agents.

## Code signing policy

Kovan Term's release files are built from this repository by the [Release workflow](.github/workflows/release.yml) on
GitHub Actions. Signing them through the [SignPath Foundation](https://signpath.org) is being set up; until then
releases (including 0.1.0) are unsigned, and each release's `.sha256` files let you check what you downloaded.

- Committers and reviewers: [MuhammedKaradas](https://github.com/MuhammedKaradas)
- Approvers: [MuhammedKaradas](https://github.com/MuhammedKaradas)
- Privacy: [docs/privacy.md](docs/privacy.md). This program will not transfer any information to other networked
  systems unless specifically requested by the user or the person installing or operating it, except as listed there,
  and each of those can be turned off.

## License

[MIT](LICENSE)
