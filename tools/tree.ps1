# Process tree of the KovanTerm started from this checkout (leak check: every terminal's shell should be under it
# and go away with it). When it isn't running, lists shells/agents started in the last -Minutes whose parent is
# gone: after closing the app that list should say "none".
#   powershell -File tools\tree.ps1 [-ProcessId 1234] [-Minutes 3]
param([int]$ProcessId, [int]$Minutes = 3)
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
$all = Get-CimInstance Win32_Process
$root = if ($ProcessId) { Get-Process -Id $ProcessId -ErrorAction SilentlyContinue }
        else { Get-KovanProcess -All | Select-Object -First 1 }
if (-not $root) {
    'KovanTerm (this checkout) is not running.'
    $ids = @{}
    $all | ForEach-Object { $ids[[int]$_.ProcessId] = $true }
    $since = (Get-Date).AddMinutes(-$Minutes)
    $names = 'cmd.exe', 'powershell.exe', 'pwsh.exe', 'conhost.exe', 'OpenConsole.exe', 'KovanLaunch.exe',
             'claude.exe', 'node.exe', 'codex.exe', 'wsl.exe'
    $orphans = $all | Where-Object { $names -contains $_.Name -and -not $ids[[int]$_.ParentProcessId] -and $_.CreationDate -gt $since }
    $list = if ($orphans) { ($orphans | ForEach-Object { "$($_.Name)#$($_.ProcessId)" }) -join ', ' } else { 'none' }
    "Orphans started in the last $Minutes min: $list"
    return
}
"KovanTerm#$($root.Id)"
function Show-Kids($id, $depth) {
    $all | Where-Object ParentProcessId -eq $id | ForEach-Object {
        ('  ' * $depth) + "$($_.Name)#$($_.ProcessId)"
        Show-Kids $_.ProcessId ($depth + 1)
    }
}
Show-Kids $root.Id 1
