# Contributing

Thanks for helping. Everyone taking part follows the [code of conduct](CODE_OF_CONDUCT.md); security problems go
through the [security policy](SECURITY.md), not public issues.

## Getting started

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/MuhammedKaradas/kovan-term.git
cd kovan-term
dotnet build
dotnet test
dotnet run --project src/KovanTerm
```

While developing, set `KOVAN_DATA_DIR` to a folder of your own, so your real workspace (`%APPDATA%\KovanTerm`) stays
untouched:

```powershell
$env:KOVAN_DATA_DIR = "$env:TEMP\kovan-dev"; dotnet run --project src/KovanTerm
```

[docs/architecture.md](docs/architecture.md) explains how the app is put together; read its "Terminal layer"
section before changing anything on the canvas. [AGENTS.md](AGENTS.md) lists the environment variables used for
testing (`KOVAN_PERF_SELFTEST`, `KOVAN_STATUS_LOG`…).

Looking for something to do? Issues labeled `good first issue` are a start; for anything bigger, comment on the issue
first so the approach can be agreed before the work.

## Test scripts

`tools/` has PowerShell scripts for testing the app without touching your own data or your mouse and keyboard. They
start the `KovanTerm.exe` built from the checkout they're in (`dotnet build -c Release` first), give it a data folder
under `%TEMP%` (they refuse `%APPDATA%\KovanTerm`), drive it only through UI Automation and close it with
`CloseMainWindow`. When no `-ProcessId` is given, they act on the Kovan Term started from this checkout, never on
another copy you have open. Run them from the repo root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf.ps1 -Count 10 -Tag before
```

| Script | What it does |
|---|---|
| `KovanTest.psm1` | Shared helpers: `New-KovanDataDir`, `New-KovanWorkspace`, `New-KovanGridNodes`, `Start-Kovan`, `Stop-Kovan`, `Get-KovanProcess`, `Get-KovanExe` |
| `perf.ps1 [-Count 10] [-Tag t]` | Workspace with N terminals + `KOVAN_PERF_SELFTEST`; prints frame times and snapshot-mode timings |
| `memory.ps1 [-ProcessId] [-IncludeShells]` | Working set and private memory of the app and its child processes (shells left out by default) |
| `load.ps1 [-Count 20] [-Output ping\|flood] [-Gpu]` | CPU (and GPU 3D) use while N terminals print output |
| `viewport-check.ps1` | Regression check: opening a workspace with overflowing terminals must not move the view (`PASS`/`FAIL`) |
| `shotwin.ps1 -Title t -Out file.png` | Screenshot of one of the app's windows (PrintWindow, works when covered) |
| `uia-invoke.ps1 -Name n [-Index i] [-List]` | Presses a button through UI Automation, or lists the button names |
| `new-terminal.ps1 -ProfileName p` | In an open "New terminal" dialog, picks a profile and presses Open |
| `close-app.ps1` | Closes the app with `CloseMainWindow` and waits |
| `tree.ps1` | The app's process tree; when it's not running, shells/agents left without a parent (leak check) |
| `wins.ps1` / `childwins.ps1` | The app's top-level windows / the terminal HWNDs inside the main window and their visibility |
| `linkcheck.py` | Broken relative links in the Markdown files (`python tools/linkcheck.py`) |

The routines that use them are written as agent skills in [`.agents/skills/`](.agents/skills), plain Markdown that
people can follow too:

- [`throwaway-repro`](.agents/skills/throwaway-repro/SKILL.md): reproduce a bug safely, including the temporary
  `TEMP_*` hook pattern.
- [`perf-check`](.agents/skills/perf-check/SKILL.md): before/after measurements and the table for the PR.
- [`pre-release-audit`](.agents/skills/pre-release-audit/SKILL.md): the checklist before tagging a release.

## Branches

- `main` must always build and run.
- Every change is made on its own branch, tied to an issue:
  - `feature/<issue>-short-name` → `feature/12-save-workspace`
  - `fix/<issue>-short-name` → `fix/31-zoom-flicker`
  - `perf/…`, `docs/…`, `chore/…` for the matching kinds of work
- Branches are merged into `main` through a PR with **squash merge**. The PR title follows the commit
  convention below.
- There's no separate development branch: `main` is what the next release is cut from. Releases are tags
  (`v0.2.0`). A `release/0.2` branch is created only when a fix has to ship for an older version while `main` has
  moved on; the fix goes to `main` first and is cherry-picked there.

## Commit messages

We use [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), in English.

```
<type>(<scope>): <description>

[optional body: why and what]

[optional footer: Closes #12]
```

> Commits before 2026-10-22 were written in Turkish; they're left as they are.

### Types

| Type | When |
|---|---|
| `feat` | New feature |
| `fix` | Bug fix |
| `perf` | Performance improvement |
| `refactor` | Code change that doesn't change behavior |
| `docs` | Documentation only |
| `test` | Adding or fixing tests |
| `build` | Build, dependencies, packaging |
| `ci` | GitHub Actions etc. |
| `chore` | Other maintenance |

### Scopes

`canvas`, `terminal`, `agent`, `voice`, `workspace`, `ui`, `settings`. Leave the scope out if none fits.

### Rules

- The description starts with a lowercase letter, uses the imperative mood ("add", "fix"), has no
  trailing period and is at most 72 characters.
- **Simple change → one line.** A change that alters behavior, isn't self-explanatory or touches
  several parts → explain the *why* and the important details in the body.
- For breaking changes, add `!` after the type and a `BREAKING CHANGE:` footer.
- No attribution trailers in commits (`Co-Authored-By`, "Generated with …", etc.).

### Examples

Simple:

```
fix(canvas): keep the font size from dropping below 4 at the zoom limit
```

```
docs: update the install steps
```

Detailed:

```
perf(canvas): replace terminals with snapshots while panning

The terminal control renders in its own HWND, so every frame it had to
be repositioned and resized, which made panning and zooming stutter.
When a gesture starts, each terminal is captured and the live terminal
is hidden; it comes back 150 ms after the gesture ends.

Closes #5
```

## Issues

- Every issue belongs to a milestone (release) and has at least one `type:` and one `area:` label.
- Feature issues need an **Acceptance criteria** section.

## Pull requests

- Go through the "Before every commit" list in [AGENTS.md](AGENTS.md#before-every-commit); it applies to people too.
- Fill in the PR template; for changes that affect smoothness, include before/after numbers from
  `KOVAN_PERF_SELFTEST` (see the [`perf-check`](.agents/skills/perf-check/SKILL.md) skill).
- `dotnet build -c Release` must have no warnings and `dotnet test` must pass.
- A user-visible change adds a line under `## [Unreleased]` in `CHANGELOG.md`, written for the people who download
  the release.
- CI checks every PR: the build and tests, and a secret scan (gitleaks) over its commits. A token or key that was
  committed must be revoked, not just removed in a later commit.
- Dependabot opens weekly PRs for outdated packages and actions. Updates of the terminal control are tested by hand
  before merging (snapshot mode, process termination); see
  [decision record 0002](docs/decisions/0002-terminal-dependency-risk.md).

## Releasing

Run the [`pre-release-audit`](.agents/skills/pre-release-audit/SKILL.md) checklist first.

1. Update `<Version>` in `src/KovanTerm/KovanTerm.csproj`, rename `## [Unreleased]` in `CHANGELOG.md` to the version
   and date (with a new empty `[Unreleased]` above it), and merge both into `main`.
2. Tag and push:
   ```bash
   git tag v0.1.0
   git push origin v0.1.0
   ```
3. The `Release` workflow runs the tests, builds the two `win-x64` packages (self-contained, and small for winget)
   and creates a **draft** GitHub Release with the zips, their SHA256 files and the version's `CHANGELOG.md` section
   as notes (`tools/changelog-section.ps1`).
4. Review the notes on the Release page and publish it. Then submit the winget manifests (`packaging/winget`). Tags containing `-` (`v0.2.0-beta.1`) are
   marked as pre-releases.

The package doesn't need .NET installed (~60 MB zip). The executable isn't signed, so Windows
SmartScreen may warn on first launch ("More info → Run anyway").
