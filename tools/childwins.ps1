# Child windows of the KovanTerm main window, grouped by class name and visibility. Terminals are HWNDs of their
# own: sleeping ones (outside the viewport) and the ones replaced by snapshots should show up as invisible.
#   powershell -File tools\childwins.ps1 [-ProcessId 1234]
param([int]$ProcessId)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public class KovanChildWins { public delegate bool CB(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, CB cb, IntPtr l);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
public static List<string> List(IntPtr root) { var r = new List<string>(); EnumChildWindows(root, (h, l) => { var sb = new StringBuilder(256); GetClassName(h, sb, 256); r.Add(sb + " visible=" + IsWindowVisible(h)); return true; }, IntPtr.Zero); return r; } }
"@
$p = Get-KovanProcess -ProcessId $ProcessId
[KovanChildWins]::List($p.MainWindowHandle) | Group-Object | Select-Object Count, Name | Format-Table -AutoSize
