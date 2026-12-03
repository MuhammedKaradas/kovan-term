---
name: pre-release-audit
description: Checklist to run before tagging a Kovan Term release (vX.Y.Z) - build, tests, leftover test hooks, performance against the last release, packages on a clean profile, first-start flows and docs. Produces a pass/fail report. Use when asked to prepare, check or cut a release.
---

# Pre-release audit

Run this on the commit that will be tagged (normally `main` after the `<Version>` bump in
`src/KovanTerm/KovanTerm.csproj`). Every app run uses a data folder under `%TEMP%`, no real mouse/keyboard input,
and `CloseMainWindow`; see the `throwaway-repro` skill for the rules and `tools/` scripts. Don't tag or publish
anything yourself: the report goes to the maintainer, who tags.

## Checklist

### 1. Build and tests
- `git status` is clean and `HEAD` is the commit to release; `<Version>` matches the planned tag.
- `dotnet build -c Release` has **no warnings**.
- `dotnet test` passes (note the test count).
- `git grep -n TEMP_ -- src` prints nothing (no temporary test hooks left).
- `python tools/linkcheck.py` reports `broken links: 0`.

### 2. Performance against the last release
- Build the previous tag in a second worktree: `git worktree add ..\kovan-prev <last tag>` and
  `dotnet build ..\kovan-prev -c Release`.
- Run the `perf-check` skill with the previous release as "before": `tools\perf.ps1 -Count 10` and memory with
  4 terminals (`tools\memory.ps1`), both builds on this machine.
- Pass: no fps drop beyond run-to-run noise (~2 fps), worst frame not clearly higher, memory within ~5% (or the
  increase is explained by a feature in this release).
- `tools\viewport-check.ps1` prints `PASS`.

### 3. Packages on a clean user profile
- Push the tag only after this audit. To test the packages before that, take the zip from the `Release` workflow's
  artifact on the version-bump PR (it runs on PRs that touch `KovanTerm.csproj`), or publish locally the way
  `.github/workflows/release.yml` does.
- Use a clean profile: Windows Sandbox (preferred) or a fresh local user account. Not the maintainer's profile.
- Self-contained zip (`KovanTerm-<v>-win-x64.zip`): unpack, start `KovanTerm.exe`; the window opens without .NET
  installed.
- Small zip / winget: in `packaging/winget`, fill in the manifests as its README says, then
  `winget validate --manifest packaging/winget` and `winget install --manifest packaging/winget`; `kovan` starts the
  app and the .NET 10 Desktop Runtime dependency is installed.
- SHA256 files match the zips (`Get-FileHash`).

### 4. First start and core flows (on the clean profile, or an empty `KOVAN_DATA_DIR`)
- First start: PowerShell node + Welcome note, no trust prompt, no crash (`<data dir>\crash.log` absent).
- New terminal: the dialog opens, a profile opens a working node (`tools\uia-invoke.ps1` +
  `tools\new-terminal.ps1`, or by hand in the Sandbox).
- Restore workspace: close with `CloseMainWindow`, start again, the nodes, positions and zoom come back.
- Update notice: with an older build installed, the update button appears once the new release is published (check
  after publishing if it can't be checked before).
- After closing, `tools\tree.ps1` reports no orphans.

### 5. Docs
- Release notes (the draft GitHub Release, and `CHANGELOG.md` if the repo has one) cover the user-visible changes
  since the last tag: `git log --oneline <last tag>..HEAD`.
- README screenshots (`docs/images/`) match the current UI; `README.md` and `README.tr.md` describe the same features.
- `docs/roadmap.md` and the milestone reflect what ships.

## Expected output

A report with one line per item, pass/fail/skipped and the evidence (number, command output or reason), and the
blockers at the top:

```
Pre-release audit for v0.2.0 at 5bd903f
Blockers: none

PASS  build Release, 0 warnings
PASS  dotnet test: 512 passed
PASS  git grep TEMP_ -- src: empty
PASS  linkcheck: 0 broken
PASS  perf 10 terminals: zoom 59 fps / worst 45 ms (v0.1.0: 59 / 45)
PASS  memory 4 terminals: 216 MB (v0.1.0: 212 MB)
PASS  viewport-check: PASS
PASS  self-contained zip starts in Windows Sandbox
SKIP  winget install: manifests need the published release hash
PASS  first start, New terminal, restore workspace
SKIP  update notice: check after publishing
FAIL  README screenshot board.png shows the old toolbar
```
