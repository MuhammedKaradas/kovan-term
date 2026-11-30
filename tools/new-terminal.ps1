# In an open "New terminal" dialog of the KovanTerm started from this checkout, selects a profile by its name and
# presses Open (UI Automation only). Open the dialog first with uia-invoke.ps1 (see the comment there).
#   powershell -File tools\new-terminal.ps1 -ProfileName cmd
param([Parameter(Mandatory)][string]$ProfileName, [int]$ProcessId, [int]$TimeoutSec = 10)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [Windows.Automation.AutomationElement]
$TS = [Windows.Automation.TreeScope]
$CT = [Windows.Automation.ControlType]
function New-Cond($prop, $value) { New-Object Windows.Automation.PropertyCondition($prop, $value) }
$p = Get-KovanProcess -ProcessId $ProcessId
$dlgCond = New-Object Windows.Automation.AndCondition(
    (New-Cond $A::NameProperty 'New terminal'), (New-Cond $A::ProcessIdProperty $p.Id), (New-Cond $A::ControlTypeProperty $CT::Window))
$deadline = (Get-Date).AddSeconds($TimeoutSec)
do {
    $dlg = $A::RootElement.FindFirst($TS::Children, $dlgCond)
    if (-not $dlg) { $dlg = $A::FromHandle($p.MainWindowHandle).FindFirst($TS::Children, $dlgCond) }
    if (-not $dlg) { Start-Sleep -Milliseconds 250 }
} until ($dlg -or (Get-Date) -gt $deadline)
if (-not $dlg) { 'No "New terminal" dialog'; exit 1 }
$items = $dlg.FindAll($TS::Descendants, (New-Cond $A::ControlTypeProperty $CT::ListItem))
$selected = $false
foreach ($item in $items) {
    $match = $item.FindFirst($TS::Descendants, (New-Cond $A::NameProperty $ProfileName))
    if ($match -or $item.Current.Name -eq $ProfileName) {
        $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $selected = $true
        break
    }
}
if (-not $selected) { "Profile '$ProfileName' not in the list"; exit 1 }
Start-Sleep -Milliseconds 300
$open = $dlg.FindFirst($TS::Descendants, (New-Object Windows.Automation.AndCondition(
    (New-Cond $A::NameProperty 'Open'), (New-Cond $A::ControlTypeProperty $CT::Button))))
if (-not $open -or -not $open.Current.IsEnabled) { 'Open button missing or disabled'; exit 1 }
$open.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
"opened: $ProfileName"
