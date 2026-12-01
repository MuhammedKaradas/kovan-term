# Regression check for #35: opening a workspace whose terminals stick out of the window must not scroll the view
# by itself. Starts with two overflowing terminals, closes after a few seconds and compares the saved viewport.
#   powershell -File tools\viewport-check.ps1
param([string]$Exe, [string]$DataDir, [int]$WaitSec = 9)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
if (-not $Exe) { $Exe = Get-KovanExe }
if (-not $DataDir) { $DataDir = Get-KovanDefaultDataDir }
$data = New-KovanDataDir $DataDir
$nodes = @(
    [pscustomobject]@{ id = '11111111-1111-1111-1111-111111111111'; profileId = 'cmd'; title = 'overflow right'
                       commandLine = 'cmd.exe'; x = 1100; y = 40; width = 560; height = 340 }
    [pscustomobject]@{ id = '22222222-2222-2222-2222-222222222222'; profileId = 'cmd'; title = 'overflow bottom'
                       commandLine = 'cmd.exe'; x = 40; y = 640; width = 560; height = 340 }
)
$ws = New-KovanWorkspace $data $nodes -Zoom 1
$p = Start-Kovan -DataDir $data -Exe $Exe
Start-Sleep $WaitSec
if (-not (Stop-Kovan $p)) { exit 1 }
$v = (Get-Content $ws -Raw | ConvertFrom-Json).viewport
"saved viewport: zoom $($v.zoom), x $($v.x), y $($v.y)"
if ($v.zoom -eq 1 -and $v.x -eq 0 -and $v.y -eq 0) { 'PASS' } else { 'FAIL: the view moved on startup'; exit 1 }
