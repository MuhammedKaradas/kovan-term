# Roadmap

See the [issues](https://github.com/MuhammedKaradas/kovan-term/issues) on GitHub for the live status. This document
explains the big picture and why things are ordered the way they are.

## Done: 0.1.0, the first release

The four planned stages all shipped in [0.1.0](https://github.com/MuhammedKaradas/kovan-term/releases/tag/v0.1.0)
(the full list is in the [changelog](../CHANGELOG.md)):

| Stage | What it brought |
|---|---|
| Foundation | MVVM, saving and restoring the workspace, profiles, resizable nodes, snapshot mode, sleeping off-screen terminals, keyboard shortcuts, the Windows 11 look ([#1–#9, #25](https://github.com/MuhammedKaradas/kovan-term/milestone/1?closed=1)) |
| Agent awareness | Agent status from hooks, OSC 7501 reports and screen rules; notifications; answering permission prompts from outside the terminal; resuming sessions; usage and quota ([#10–#14](https://github.com/MuhammedKaradas/kovan-term/milestone/2?closed=1)) |
| Workspace | Notes, a task board, web previews, git worktrees, groups and workspaces ([#15–#19](https://github.com/MuhammedKaradas/kovan-term/milestone/3?closed=1)) |
| Voice | Local dictation with Whisper and voice commands ([#20, #21](https://github.com/MuhammedKaradas/kovan-term/milestone/4?closed=1)) |

Along the way: one prompt sent to several agents, Windows notifications, agents inside WSL, an agent mesh (messages,
a task board and file leases between agents), and the Changes panel.

## Next

| # | Item |
|---|---|
| [#103](https://github.com/MuhammedKaradas/kovan-term/issues/103) | Fix what manual testing finds |
| [#106](https://github.com/MuhammedKaradas/kovan-term/issues/106) | Distribution: winget (submitted), signed releases (SignPath Foundation, applied), maybe the Microsoft Store |
| [#172](https://github.com/MuhammedKaradas/kovan-term/issues/172) | Status for more agents (Amp, Cline, Copilot CLI…) from their screens |
| [#174](https://github.com/MuhammedKaradas/kovan-term/issues/174) | Terminals and agents on other machines over SSH: the first step is in; reconnecting, hook events and the Changes panel follow |
| [#158](https://github.com/MuhammedKaradas/kovan-term/issues/158) | Research: keep terminals running in a background process, so an update or a crash doesn't end agents' work |

## Why this order

1. **What people hit first:** bugs found by using it every day and an easy, trusted install come before new features.
2. **Agents change their screens often:** rules that can be updated between releases keep status right without
   waiting for a new version.
3. **Smoothness is measured in every release:** being lightweight is the reason this project exists. New node types
   must work with snapshot mode.
