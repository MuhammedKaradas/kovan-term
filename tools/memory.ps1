# Memory of a KovanTerm process and its whole child tree, without the shells and agents running in the terminals
# (they'd be the same in any terminal app). Default: the window started from this checkout.
#   powershell -File tools\memory.ps1 [-ProcessId 1234] [-IncludeShells]
param([int]$ProcessId, [switch]$IncludeShells)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
$root = Get-KovanProcess -ProcessId $ProcessId
$all = Get-CimInstance Win32_Process
$shells = 'cmd', 'powershell', 'pwsh', 'claude', 'node', 'codex', 'wsl', 'bash'
function Get-Tree($id) { $id; $all | Where-Object ParentProcessId -eq $id | ForEach-Object { Get-Tree $_.ProcessId } }
$procs = Get-Tree $root.Id | ForEach-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue } |
    Where-Object { $IncludeShells -or $shells -notcontains $_.ProcessName }
'{0} processes | working set {1:N0} MB | private {2:N0} MB' -f @($procs).Count,
    (($procs | Measure-Object WorkingSet64 -Sum).Sum / 1MB), (($procs | Measure-Object PrivateMemorySize64 -Sum).Sum / 1MB)
