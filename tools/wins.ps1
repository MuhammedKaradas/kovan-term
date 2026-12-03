# All top-level windows (with a title) of a process, hidden ones included, with visibility and position. Useful to
# find dialogs and popups. Default: the KovanTerm started from this checkout.
#   powershell -File tools\wins.ps1 [-ProcessId 1234]
param([int]$ProcessId)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public class KovanWins { public delegate bool CB(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(CB cb, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int L,T,R,B; }
public static List<string> List(uint pid) { var res = new List<string>(); EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); RECT r; GetWindowRect(h, out r); if (sb.Length > 0) res.Add(string.Format("{0} visible={1} rect={2},{3},{4},{5}", sb, IsWindowVisible(h), r.L, r.T, r.R, r.B)); } return true; }, IntPtr.Zero); return res; } }
"@
$id = if ($ProcessId) { $ProcessId } else { (Get-KovanProcess).Id }
[KovanWins]::List([uint32]$id)
