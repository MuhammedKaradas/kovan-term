---
name: perf-check
description: Before/after measurement of smoothness, memory and CPU for a Kovan Term change, with the table that goes in the PR. Use for any change that may affect the canvas, the terminals, rendering, timers or background work.
---

# Perf check

Smoothness and low memory are the point of Kovan Term, so a change that can affect them is measured on the same
machine before and after, and the numbers go in the PR. Everything runs in a separate data folder under `%TEMP%`
with no mouse or keyboard input; the scripts close the app with `CloseMainWindow`.

## When

Anything touching the canvas (zoom, pan, drag, snapshot mode, sleeping terminals), the terminal control, node
templates and styles, timers, polling, background services or startup. When unsure, measure.

## Steps

1. **Baseline build.** Measure `main` (or the commit before your change) first. With uncommitted work, use a second
   worktree for the baseline instead of stashing:
   ```powershell
   git worktree add ..\kovan-baseline origin/main
   dotnet build ..\kovan-baseline -c Release
   ```
   The scripts take `-Exe` to point at the other build:
   `-Exe ..\kovan-baseline\src\KovanTerm\bin\Release\net10.0-windows\KovanTerm.exe`.
2. **Your build:** `dotnet build -c Release`. Always Release; Debug numbers mean nothing.
3. **Quiet machine:** close heavy apps, laptop on power, nothing else of ours running (`tools\tree.ps1` says "not
   running").
4. **Smoothness**, 10 terminals, twice each (the first run warms disk caches; keep the second, or both if they
   differ by more than ~2 fps):
   ```powershell
   powershell -File tools\perf.ps1 -Count 10 -Tag before -Exe <baseline exe>
   powershell -File tools\perf.ps1 -Count 10 -Tag after
   ```
   Each run prints the `KOVAN_PERF_SELFTEST` log (also in `%TEMP%\kovan-test\perf-<tag>-<n>.txt`): per phase (zoom,
   pan, zoom again, zoom then snap) the snapshot-mode enter/exit times and `frames: N | avg … (~fps) | p95 … |
   worst … | over 33 ms N`, then `gc: gen0 … paused … ms` (garbage collections during the step) and
   `slow frames:` for any frame over 100 ms. Expected on a typical machine: ~59 fps, worst frame 33-45 ms.
5. **Memory**, 4 terminals: start the app with 4 cmd nodes, wait ~15 s, measure, close:
   ```powershell
   Import-Module .\tools\KovanTest.psm1
   $d = New-KovanDataDir; New-KovanWorkspace $d (New-KovanGridNodes -Count 4 -ProfileId cmd) | Out-Null
   $p = Start-Kovan -DataDir $d   # for the baseline: Start-Kovan -DataDir $d -Exe <baseline exe>
   Start-Sleep 15
   powershell -File tools\memory.ps1 -ProcessId $p.Id; Stop-Kovan $p
   ```
   `memory.ps1` sums KovanTerm and its children without the shells/agents (`-IncludeShells` to add them). Reference:
   ~215 MB working set for 4 terminals.
6. **CPU/GPU under load**, when the change touches output handling or rendering:
   `powershell -File tools\load.ps1 -Count 20 -Output flood -Gpu` (before and after). Idle CPU: `-Output ping`.
7. **Clean up:** `tools\tree.ps1` shows no orphans; `git worktree remove ..\kovan-baseline`.

## Expected output (PR table)

Put this in the PR description, with the machine in one line. Mark a regression clearly and explain it or fix it.

```markdown
Measured with `tools/perf.ps1 -Count 10` (Release, 2 runs each) and `tools/memory.ps1` (4 cmd terminals).
Machine: <CPU>, <GPU>, <resolution and scale>, Windows <version>.

| | before | after |
|---|---|---|
| zoom: avg fps / p95 / worst | 59 / 16.7 / 45 ms | 59 / 16.7 / 33 ms |
| pan: avg fps / p95 / worst | 59 / 16.7 / 33 ms | 59 / 16.7 / 33 ms |
| zoom again: avg fps / worst | 59 / 33 ms | 59 / 33 ms |
| enter snapshot mode (zoom) | 2.8 ms | 2.6 ms |
| back to live terminals (zoom) | 2.4 ms | 2.3 ms |
| memory, 4 terminals (working set / private) | 215 / 179 MB | 214 / 178 MB |
| CPU, 20 terminals flood (% of one core) | 12.0% | 11.4% |
```

Leave out rows that don't apply, but keep the smoothness rows for any canvas change.
