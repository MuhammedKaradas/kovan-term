# Prints one version's section of CHANGELOG.md, without its "## [x.y.z]" heading; nothing if there is none.
# The release workflow uses it as the GitHub release notes.
#   pwsh -File tools\changelog-section.ps1 -Version 0.1.0
param([Parameter(Mandatory)][string]$Version, [string]$Path = (Join-Path $PSScriptRoot '..\CHANGELOG.md'))
$ErrorActionPreference = 'Stop'
$lines = Get-Content $Path -Encoding utf8
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^## \[(.+?)\]') {
        if ($start -ge 0) { $end = $i; break }
        if ($Matches[1] -eq $Version) { $start = $i + 1 }
    }
}
if ($start -lt 0) { return }
if (-not $end) { $end = $lines.Count }
# Link definitions at the end of the file ("[0.1.0]: https://…") aren't part of the last section
$section = $lines[$start..($end - 1)] | Where-Object { $_ -notmatch '^\[[^\]]+\]: ' }
($section -join "`n").Trim()
