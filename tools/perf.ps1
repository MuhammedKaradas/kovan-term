# Smoothness self-test: a workspace with N cmd terminals in a separate data folder, run with KOVAN_PERF_SELFTEST
# (programmatic zoom/pan, no input). Prints the log; run it before and after a change and compare.
#   powershell -File tools\perf.ps1 -Count 10 -Tag before
param(
    [int]$Count = 10,
    [string]$Tag = 'run',
    [string]$Exe,
    [string]$DataDir,
    [string]$OutDir,
    [int]$TimeoutSec = 90
)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
if (-not $Exe) { $Exe = Get-KovanExe }
if (-not $OutDir) { $OutDir = Get-KovanOutDir }
if (-not $DataDir) { $DataDir = Get-KovanDefaultDataDir }
$data = New-KovanDataDir $DataDir
New-KovanWorkspace $data (New-KovanGridNodes -Count $Count -ProfileId cmd -TitlePrefix cmd) -Zoom 0.6 | Out-Null
$log = Join-Path $OutDir "perf-$Tag-$Count.txt"
Remove-Item $log -ErrorAction SilentlyContinue
$p = Start-Kovan -DataDir $data -Exe $Exe -Environment @{ KOVAN_PERF_SELFTEST = $log }
if (-not $p.WaitForExit($TimeoutSec * 1000)) {
    'TIMEOUT: the self-test did not close the window'
    Stop-Kovan $p | Out-Null
}
if (-not (Test-Path $log)) { "No log written: $log"; exit 1 }
"# $Count terminals, tag '$Tag' ($log)"
Get-Content $log -Encoding UTF8 | Where-Object { $_.Trim() }
