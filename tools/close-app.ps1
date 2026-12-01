# Closes the KovanTerm started from this checkout with CloseMainWindow (as if the user closed it) and waits.
# Never Stop-Process: a killed app leaves its terminals' shells running.
#   powershell -File tools\close-app.ps1 [-ProcessId 1234]
param([int]$ProcessId, [int]$TimeoutSec = 15)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
$p = Get-KovanProcess -ProcessId $ProcessId
if (Stop-Kovan $p ($TimeoutSec * 1000)) { "KovanTerm#$($p.Id) closed" } else { exit 1 }
