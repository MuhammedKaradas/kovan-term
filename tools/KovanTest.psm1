# Shared helpers for the test scripts in tools/. The scripts import it themselves:
#   Import-Module "$PSScriptRoot\KovanTest.psm1" -Force
# Everything here only starts processes from this checkout, uses a separate data folder and closes windows with
# CloseMainWindow: no real mouse/keyboard input, no Stop-Process.

$script:RepoRoot = Split-Path $PSScriptRoot -Parent

function Get-KovanRepoRoot { $script:RepoRoot }

function Get-KovanDefaultDataDir { Join-Path $env:TEMP 'kovan-test-data' }

function Get-KovanOutDir {
    # Logs and screenshots go here unless a script gets -OutDir
    $dir = Join-Path $env:TEMP 'kovan-test'
    New-Item -ItemType Directory -Force $dir | Out-Null
    $dir
}

function Get-KovanExe {
    # The newest KovanTerm.exe built from this checkout (Release by default)
    param([string]$Configuration = 'Release')
    $bin = Join-Path $script:RepoRoot "src\KovanTerm\bin\$Configuration"
    $exe = Get-ChildItem $bin -Filter KovanTerm.exe -Recurse -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $exe) { throw "KovanTerm.exe not found under $bin. Build it first: dotnet build -c $Configuration" }
    $exe.FullName
}

function Get-KovanProcess {
    # With -ProcessId, that process. Otherwise the KovanTerm processes started from this checkout (never the
    # user's own copy, which may be open at the same time).
    param([int]$ProcessId, [switch]$All)
    if ($ProcessId) { return Get-Process -Id $ProcessId -ErrorAction Stop }
    $procs = @(Get-Process KovanTerm -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($script:RepoRoot, [StringComparison]::OrdinalIgnoreCase) })
    if ($All) { return $procs }
    $p = $procs | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
    if (-not $p) { throw "No KovanTerm window started from $($script:RepoRoot). Start one, or pass -ProcessId." }
    $p
}

function Assert-KovanTestDataDir {
    # Refuses the user's real data folder
    param([string]$Path)
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $real = [IO.Path]::GetFullPath((Join-Path $env:APPDATA 'KovanTerm')).TrimEnd('\')
    if ($full.StartsWith($real, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to use $full as a test data folder: it's the real Kovan Term data."
    }
    $full
}

function New-KovanDataDir {
    # Empties (or creates) a test data folder and returns its full path
    param([string]$Path = (Get-KovanDefaultDataDir))
    # Only a folder under %TEMP%, or one this module made before (it has the marker file), is emptied: a mistyped
    # -DataDir must not wipe a real folder
    $full = Assert-KovanTestDataDir $Path
    $marker = Join-Path $full '.kovan-test-data'
    $temp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
    if (Test-Path $full) {
        $ours = $full.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path $marker)
        $empty = -not (Get-ChildItem -Force $full | Select-Object -First 1)
        if (-not $ours -and -not $empty) {
            throw "Refusing to empty $full`: it isn't under %TEMP% and wasn't made by these scripts. Use an empty or new folder."
        }
        Remove-Item -Recurse -Force $full
    }
    New-Item -ItemType Directory -Force $full | Out-Null
    New-Item -ItemType File -Force $marker | Out-Null
    $full
}

function New-KovanGridNodes {
    # N terminal nodes in a grid. Without -ProfileId the command line is used as it is; with one, the app rebuilds
    # the command from the profile on startup.
    param(
        [int]$Count,
        [string]$CommandLine = 'cmd.exe',
        [string]$ProfileId,
        [string]$TitlePrefix = 'term',
        [int]$Columns = 4
    )
    for ($i = 0; $i -lt $Count; $i++) {
        $node = [ordered]@{
            id = [guid]::NewGuid().ToString()
            title = "$TitlePrefix $i"
            commandLine = $CommandLine
            x = 40 + ($i % $Columns) * 600
            y = 40 + [math]::Floor($i / $Columns) * 420
            width = 560
            height = 340
        }
        if ($ProfileId) { $node.profileId = $ProfileId }
        [pscustomobject]$node
    }
}

function New-KovanWorkspace {
    # Writes <data dir>\workspace.json with the given nodes and viewport
    param([string]$DataDir, [object[]]$Nodes = @(), [double]$Zoom = 1, [double]$X = 0, [double]$Y = 0)
    $ws = [ordered]@{
        version = 1
        viewport = [ordered]@{ zoom = $Zoom; x = $X; y = $Y }
        nodes = @($Nodes)
    }
    $path = Join-Path $DataDir 'workspace.json'
    [IO.File]::WriteAllText($path, ($ws | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $false))
    $path
}

function Start-Kovan {
    # Starts the app with KOVAN_DATA_DIR and any extra environment variables; returns the process
    param([string]$DataDir, [string]$Exe = (Get-KovanExe), [hashtable]$Environment = @{})
    $DataDir = Assert-KovanTestDataDir $DataDir
    $vars = @{ KOVAN_DATA_DIR = $DataDir } + $Environment
    $saved = @{}
    foreach ($k in $vars.Keys) {
        $saved[$k] = [Environment]::GetEnvironmentVariable($k)
        [Environment]::SetEnvironmentVariable($k, $vars[$k])
    }
    try { Start-Process $Exe -PassThru }
    finally { foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) } }
}

function Stop-Kovan {
    # Closes the main window like the user would; never kills (that would leave the shells running)
    param([Diagnostics.Process]$Process, [int]$TimeoutMs = 15000)
    if ($Process.HasExited) { return $true }
    $Process.CloseMainWindow() | Out-Null
    if (-not $Process.WaitForExit($TimeoutMs)) {
        Write-Warning "KovanTerm #$($Process.Id) didn't exit within $($TimeoutMs / 1000) s (a dialog may be open)."
        return $false
    }
    $true
}

Export-ModuleMember -Function *
