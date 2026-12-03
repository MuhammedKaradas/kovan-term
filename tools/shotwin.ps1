# Screenshot of one window of the KovanTerm processes started from this checkout, by its exact title, with
# PrintWindow (only that window, even when it's covered; nothing on the screen is touched).
#   powershell -File tools\shotwin.ps1 -Title "Kovan Term" -Out $env:TEMP\kovan-test\main.png
param([Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][string]$Out, [int]$ProcessId)
$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public class KovanShot { public delegate bool CB(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(CB cb, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
public struct RECT { public int L,T,R,B; }
public static IntPtr Find(uint[] pids, string title) { IntPtr found = IntPtr.Zero; EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (Array.IndexOf(pids, p) >= 0 && IsWindowVisible(h)) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); if (sb.ToString() == title) { found = h; return false; } } return true; }, IntPtr.Zero); return found; } }
"@
[KovanShot]::SetProcessDPIAware() | Out-Null
$pids = if ($ProcessId) { [uint32[]]@($ProcessId) } else { [uint32[]]@(Get-KovanProcess -All | ForEach-Object Id) }
if (-not $pids) { 'No KovanTerm started from this checkout'; exit 1 }
$h = [KovanShot]::Find($pids, $Title)
if ($h -eq [IntPtr]::Zero) { "No window titled '$Title'"; exit 1 }
$r = New-Object KovanShot+RECT
[KovanShot]::GetWindowRect($h, [ref]$r) | Out-Null
$bmp = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
[KovanShot]::PrintWindow($h, $hdc, 2) | Out-Null   # PW_RENDERFULLCONTENT: includes the DirectX terminals
$g.ReleaseHdc($hdc); $g.Dispose()
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$bmp.Save($Out); $bmp.Dispose()
"$($r.R - $r.L)x$($r.B - $r.T) -> $Out"
