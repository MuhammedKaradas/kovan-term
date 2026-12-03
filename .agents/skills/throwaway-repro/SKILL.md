---
name: throwaway-repro
description: Reproduce or verify a Kovan Term bug in the running app without touching the user's data or machine. Use whenever you need to start the app, drive its UI, take screenshots or add a temporary test hook.
---

# Throwaway repro

Run the app the way a test should: in its own data folder, driven only through UI Automation and window messages,
closed like a user would close it, with nothing left behind. All scripts are in `tools/` (see
[CONTRIBUTING.md](../../../CONTRIBUTING.md#test-scripts)); run them from the repo root with
`powershell -NoProfile -ExecutionPolicy Bypass -File tools\<script>.ps1`.

## Hard rules

- **Never** use the user's data: always set `KOVAN_DATA_DIR` to a folder under `%TEMP%`. `%APPDATA%\KovanTerm` is
  theirs. The scripts refuse that folder.
- **Never** send real mouse or keyboard input (`SetCursorPos`, `mouse_event`, `SendInput`, `SendKeys`): it goes to
  whatever window is in front, often not ours. Use UI Automation patterns (Invoke, SelectionItem, Value) and window
  messages only.
- **Never** `Stop-Process` the app: it leaves the terminals' shells running. Close with `CloseMainWindow`
  (`tools\close-app.ps1`).
- Only touch **our** process: the user may have their own Kovan Term open. The scripts pick the `KovanTerm.exe`
  started from this checkout (by path); pass `-ProcessId` otherwise.
- A `TEMP_*` hook is **never** committed.

## Steps

1. **Build** the checkout: `dotnet build -c Release` (an open test window locks the exe; close it first).
2. **Fresh data folder and a minimal workspace.** From PowerShell:
   ```powershell
   Import-Module .\tools\KovanTest.psm1
   $data = New-KovanDataDir "$env:TEMP\kovan-repro"          # emptied every time
   New-KovanWorkspace $data (New-KovanGridNodes -Count 2 -CommandLine 'cmd.exe') -Zoom 1
   $p = Start-Kovan -DataDir $data                             # add -Environment @{ KOVAN_STATUS_LOG = '...' } if useful
   ```
   Keep the workspace as small as the bug allows. A node with a `profileId` gets its command rebuilt from the
   profile on startup; leave `profileId` out when the repro needs a custom command line. For an empty first start,
   skip `New-KovanWorkspace`.
3. **Drive the UI** (wait ~8-10 s after start for the terminals):
   - `tools\uia-invoke.ps1 -List`: button names in the main window.
   - `tools\uia-invoke.ps1 -Name "Close terminal" -Index 0`: press a button.
   - A button that opens a modal dialog blocks the call until the dialog closes, so start it in another process:
     `Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-File',"$PWD\tools\uia-invoke.ps1",'-Name','"New terminal"'`,
     then `tools\new-terminal.ps1 -ProfileName cmd` selects a profile and presses Open.
   - `tools\wins.ps1` lists our top-level windows (dialogs, popups); `tools\childwins.ps1` shows which terminal
     HWNDs are visible (sleeping and snapshot-mode terminals are hidden).
   - Keyboard focus can't be tested reliably: WPF won't give focus to a window that isn't in front.
4. **Look at it**: `tools\shotwin.ps1 -Title "Kovan Term" -Out "$env:TEMP\kovan-test\step1.png"`, then open the PNG.
   Dialogs work the same with their title (`-Title "New terminal"`). PrintWindow captures only that window, even
   when it's covered.
5. **When UI Automation can't reach it**, use a temporary hook (see below).
6. **Close and check for leftovers**:
   ```powershell
   powershell -File tools\close-app.ps1
   powershell -File tools\tree.ps1          # expected: "Orphans started in the last 3 min: none"
   ```
   While the app runs, `tools\tree.ps1` shows its process tree: each terminal's shell under it. Look in
   `<data dir>\crash.log` if the app went down.

## Temporary `TEMP_*` hook

For behavior that needs input you can't send (drag, a key chord, a timing), add code gated on an environment
variable whose name starts with `TEMP_`, usually in the `MainWindow` constructor or a `Loaded` handler:

```csharp
// TEMP_ hook: remove before committing
if (Environment.GetEnvironmentVariable("TEMP_REPRO_ZOOM") is { } z)
    Loaded += (_, _) => Dispatcher.BeginInvoke(() => Editor.ViewportZoom = double.Parse(z), DispatcherPriority.ApplicationIdle);
```

1. Commit or note the file's state first, then add the hook.
2. Build, run with `Start-Kovan -DataDir $data -Environment @{ TEMP_REPRO_ZOOM = '0.5' }`, observe.
3. Restore the file: `git checkout -- <file>` (or `git restore <file>`). Don't edit the hook out by hand.
4. Check: `git grep -n TEMP_ -- src` prints nothing.

## Expected output

A short note with: the build/commit tested, the data folder and workspace used, the steps (script calls), what
happened vs. what was expected, screenshot paths, and the final `tree.ps1` line ("none" orphans). For example:

```
Repro of #123 on 5bd903f (Release), data %TEMP%\kovan-repro, 2 cmd nodes
1. uia-invoke "Close terminal" -Index 0 -> node gone, cmd.exe under KovanTerm gone   (expected)
2. shotwin -> %TEMP%\kovan-test\after-close.png: empty slot keeps its border        (bug)
close-app: closed | tree: Orphans ... none | git grep TEMP_: empty
```
