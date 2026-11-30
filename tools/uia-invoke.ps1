# Presses a button in the KovanTerm window through UI Automation (InvokePattern; no mouse input). -Index picks
# among buttons with the same name (e.g. "Close terminal" on every node); -List (or no -Name) prints the button
# names instead. A button that opens a modal dialog blocks Invoke until the dialog closes, so start it in another
# process:
#   Start-Process powershell -WindowStyle Hidden -ArgumentList '-NoProfile','-File',"$PWD\tools\uia-invoke.ps1",'-Name','"New terminal"'
#   powershell -File tools\uia-invoke.ps1 -Name "Close terminal" -Index 0
param([string]$Name, [int]$Index = 0, [switch]$List, [int]$ProcessId)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [Windows.Automation.AutomationElement]
$p = Get-KovanProcess -ProcessId $ProcessId
$root = $A::FromHandle($p.MainWindowHandle)
$isButton = New-Object Windows.Automation.PropertyCondition($A::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
if ($List -or -not $Name) {
    $root.FindAll([Windows.Automation.TreeScope]::Descendants, $isButton) | ForEach-Object { $_.Current.Name } |
        Where-Object { $_ } | Group-Object | ForEach-Object { '{0} x{1}' -f $_.Name, $_.Count }
    return
}
$byName = New-Object Windows.Automation.PropertyCondition($A::NameProperty, $Name)
$buttons = $root.FindAll([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition($isButton, $byName)))
if ($Index -ge $buttons.Count) { "Button '$Name' #$Index not found ($($buttons.Count) found)"; exit 1 }
"invoking '$Name' #$Index of $($buttons.Count)"
$buttons[$Index].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
'done'
