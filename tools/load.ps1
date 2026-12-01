# CPU (and optionally GPU 3D) use of KovanTerm while N terminals print output. Starts its own copy in a separate
# data folder, warms up, samples for -Seconds, then closes it with CloseMainWindow.
#   powershell -File tools\load.ps1 -Count 20 -Output flood -Gpu
param(
    [int]$Count = 20,
    [double]$Zoom = 1,
    [int]$Seconds = 30,
    [ValidateSet('ping', 'flood')][string]$Output = 'ping',
    [switch]$Gpu,
    [int]$WarmupSec = 12,
    [string]$Exe,
    [string]$DataDir
)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
if (-not $Exe) { $Exe = Get-KovanExe }
if (-not $DataDir) { $DataDir = Get-KovanDefaultDataDir }
$command = if ($Output -eq 'ping') { 'cmd.exe /k ping -t localhost' }
           else { 'cmd.exe /k for /L %i in (1,1,100000000) do @echo line %i heavy output test' }
$data = New-KovanDataDir $DataDir
$nodes = New-KovanGridNodes -Count $Count -CommandLine $command -TitlePrefix $Output -Columns 5
New-KovanWorkspace $data $nodes -Zoom $Zoom | Out-Null
$p = Start-Kovan -DataDir $data -Exe $Exe
try {
    Start-Sleep $WarmupSec
    $p.Refresh(); $t0 = $p.TotalProcessorTime
    $gpuText = ''
    if ($Gpu) {
        $counter = "\GPU Engine(pid_$($p.Id)*engtype_3D)\Utilization Percentage"
        $s = Get-Counter -Counter $counter -SampleInterval 1 -MaxSamples $Seconds -ErrorAction SilentlyContinue
        $vals = $s.CounterSamples | Group-Object Timestamp | ForEach-Object { ($_.Group | Measure-Object CookedValue -Sum).Sum }
        if ($vals) {
            $gpuText = ' | GPU 3D avg {0:N2}%, max {1:N2}%' -f ($vals | Measure-Object -Average).Average, ($vals | Measure-Object -Maximum).Maximum
        } else { $gpuText = ' | GPU counter not available' }
    } else { Start-Sleep $Seconds }
    $p.Refresh(); $cpu = ($p.TotalProcessorTime - $t0).TotalMilliseconds
    '{0} terminals ({1}), zoom {2}: CPU {3:N0} ms in {4} s (avg {5:N1}% of one core), working set {6:N0} MB{7}' -f `
        $Count, $Output, $Zoom, $cpu, $Seconds, ($cpu / ($Seconds * 10)), ($p.WorkingSet64 / 1MB), $gpuText
} finally { Stop-Kovan $p | Out-Null }
