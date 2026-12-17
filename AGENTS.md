# AGENTS.md

Context and rules for any AI coding agent working in this repo, whatever model or provider runs it. This is the one
source of truth: Codex, OpenCode, Cursor, GitHub Copilot and others read it directly; `CLAUDE.md`, `GEMINI.md` and
`QWEN.md` only import it (`@AGENTS.md`). Change the rules here, never in those files. Human contributors: the same
rules are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Project

**Kovan Term**: a lightweight, Windows-only desktop app that runs several AI coding agents (Claude
Code, Codex, Gemini CLI…) side by side in real terminals on an infinite canvas. Low RAM usage and
smoothness compared to Electron-based alternatives (OpenCove, TermCanvas) are the main goals.

## Tech

- .NET 10, WPF (`net10.0-windows`)
- Canvas: [Nodify](https://github.com/miroiu/nodify)
- Terminal: [EasyWindowsTerminalControl](https://github.com/mitchcapper/EasyWindowsTerminalControl)
  (Windows Terminal's native control + ConPTY)

## Commands

```bash
dotnet build                        # build
dotnet run --project src/KovanTerm  # run
dotnet build -c Release             # use Release when measuring performance
dotnet test                         # unit tests (tests/KovanTerm.Tests)
```

### When running the app

Read and follow the matching skill file before you start; they are plain Markdown, so any agent can use them even if
it doesn't load skills by itself (the scripts they call are in `tools/`, documented in `CONTRIBUTING.md`):

- [`.agents/skills/throwaway-repro/SKILL.md`](.agents/skills/throwaway-repro/SKILL.md): starting and driving the app,
  reproducing bugs, taking screenshots.
- [`.agents/skills/perf-check/SKILL.md`](.agents/skills/perf-check/SKILL.md): before/after smoothness and memory
  measurements.
- [`.agents/skills/pre-release-audit/SKILL.md`](.agents/skills/pre-release-audit/SKILL.md): before a release.
The non-negotiables, in short:

- **Always** set `KOVAN_DATA_DIR` to a folder under `%TEMP%`; never touch the user's `%APPDATA%\KovanTerm`.
- **No real mouse/keyboard input** (SetCursorPos, mouse_event, SendInput): only UI Automation patterns and window
  messages.
- Close the app with `CloseMainWindow`, never `Stop-Process`, and only our own process (the user may have theirs
  open).
- Never commit a `TEMP_*` test hook (`git grep -n TEMP_ -- src` must be empty).
- Measure before and after any change that can affect smoothness or memory; put the table in the PR.

Environment variables:

- `KOVAN_DATA_DIR=<folder>`: separate folder for the workspace and profiles.
- `KOVAN_PERF_SELFTEST=<log file>`: 8 s after startup, zooms/pans programmatically, writes frame times
  and snapshot-mode timings to the file, then closes the window (`tools/perf.ps1` sets it up).
- `KOVAN_STATUS_LOG=<log file>`: appends every agent status event (hooks, OSC 7501 reports, Allow/Deny)
  and the resulting node status. Use it to debug agent integrations. Dictation adds a line per use
  (audio length, time taken, memory, text).
- `KOVAN_SSH_CONFIG=<file>`: ssh reads this file instead of `~/.ssh/config` (`ssh -F`), so a test can reach a
  throwaway server with its own key and known-hosts file without touching the user's.
- `KOVAN_DICTATION_WAV=<wav file>`: dictation "records" this file instead of the microphone (16-bit PCM,
  any rate). Windows' voices can make one (`Windows.Media.SpeechSynthesis`; Turkish needs the tr-TR voice).
- `<data dir>\crash.log`: unhandled exceptions are appended here before the app goes down.
- A test workspace node with a `profileId` gets its command rebuilt from the profile on startup; leave
  `profileId` out when a test needs a custom command line.

## Architecture notes (important)

- The terminal control is an **HwndHost**: it renders with DirectX in its own HWND. Therefore
  - it is **not scaled** by WPF `ScaleTransform`/zoom → the font size is changed with `SetTheme` on zoom;
  - WPF content **can't be drawn on top of it** (airspace). Keep this in mind when designing popups,
    tooltips etc. over terminals;
  - while panning/zooming/dragging, live terminals are hidden and replaced with snapshots taken by
    `TerminalSnapshot` ("snapshot mode"). Snapshots are cached in the background (only for terminals
    whose output changed). 150 ms after the movement ends, the live terminals come back. Measure with
    `KOVAN_PERF_SELFTEST` for any change that could affect this.
- Terminals outside the viewport sleep (HWND hidden, process keeps running).
- Details: `docs/architecture.md`; rationale for decisions: `docs/decisions/`.

## Rules

- **Commit messages**: Conventional Commits, in **English**. Details and examples in `CONTRIBUTING.md`.
  - **No attribution** in commits or PR descriptions: no `Co-Authored-By`, "Generated with …" or
    similar lines from any tool or model.
  - One line is enough for small changes; for changes that alter behavior or need justification,
    explain the *why* in the body.
- Code comments, user-facing text and docs are in English. Turkish lives only in `README.tr.md`.
- Follow the existing code style; `.editorconfig` applies.
- Check the license of any new dependency first (must be compatible: MIT/Apache/BSD).
- Put measurements (RAM, smoothness) in the PR description for performance-related changes.
- The roadmap lives in `docs/roadmap.md` and the GitHub milestones; close issues from the commit/PR
  (`Closes #12`).

## Before every commit

Every change, however small, goes through this list. Say in the commit or PR what you skipped and why.

1. **Build and test:** `dotnet build -c Release` with no warnings, then `dotnet test -c Release --no-build`. Both must
   pass; don't commit on red. A change in behavior comes with a test that fails without it (screen rules come with a
   captured fixture in `tests/KovanTerm.Tests/ScreenFixtures/`).
2. **Docs follow the code**, in the same commit:
   - `README.md` **and** `README.tr.md` together, when a feature, requirement or install step changes.
   - `docs/` for the area you touched (`profiles.md`, `screen-rules.md`, `shortcuts.md`, `architecture.md`…).
   - `docs/privacy.md` when Kovan connects somewhere new or sends something new.
   - `CHANGELOG.md` under `## [Unreleased]` for anything a user would notice.
   - `docs/roadmap.md` when an issue listed there is closed or a new big item starts.
   - This file, for a new environment variable, test hook or rule.
3. **Smoothness and memory:** if the canvas, terminals or snapshot mode changed, measure before and after
   (`perf-check` skill) and put the numbers in the PR.
4. **Review:** read your own diff before committing (`git diff --staged`): no `TEMP_` hooks, debug output, personal
   paths, secrets or real user data. Larger or risky changes go through a PR and get a code review before merging;
   fix what it finds or say why not.
5. **Commit message:** see Rules above, and close the issue from it (`Closes #12`).
