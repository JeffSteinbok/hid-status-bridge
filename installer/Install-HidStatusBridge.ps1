#requires -Version 7.2
# Called by the Windows installer (HidStatusBridge.iss). It lays out and removes a per-user
# installation by driving the release's own Manage-HidStatusBridge.ps1, so staging, junction
# switching and the scheduled task definition live in exactly one place.
# It never touches the firewall, opens a HID device or writes to one.
[CmdletBinding(DefaultParameterSetName='Install')]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory, ParameterSetName='Install')][string]$Zip,
    [Parameter(Mandatory, ParameterSetName='Install')][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory, ParameterSetName='Install')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [Parameter(ParameterSetName='Install')][ValidateRange(1, 65535)][int]$Port = 8765,
    [Parameter(ParameterSetName='Install')][switch]$Start,
    [Parameter(Mandatory, ParameterSetName='Uninstall')][switch]$Uninstall,
    [Parameter(ParameterSetName='Uninstall')][switch]$PurgeData,
    # Use HidStatusBridge-<name> to test without touching the real task.
    [ValidatePattern('^HidStatusBridge(-[A-Za-z0-9._]+)?$')][string]$TaskName
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows is required.' }
$Root = [IO.Path]::GetFullPath($Root, $PWD.Path)
if ($Root.Contains('%')) { throw 'Avoid environment tokens in the install folder.' }
$versions = Join-Path $Root 'versions'
$current = Join-Path $Root 'current'
$info = Join-Path $Root 'tools\install.json'
$saved = if (Test-Path -LiteralPath $info) { Get-Content -LiteralPath $info -Raw | ConvertFrom-Json }
if (!$TaskName) { $TaskName = if ($saved.TaskName) { $saved.TaskName } else { 'HidStatusBridge' } }
if ($TaskName -notmatch '^HidStatusBridge(-[A-Za-z0-9._]+)?$') { throw 'Invalid task name.' }
$config = Join-Path $Root 'config\bridge.json'
if ((Get-Item -LiteralPath $versions -Force -ErrorAction SilentlyContinue).LinkType) {
    throw 'The versions directory must not be a link.'
}

function Get-Task { Get-ScheduledTask -TaskPath '\' -ErrorAction SilentlyContinue | Where-Object TaskName -eq $TaskName }

# Bridge processes that run from this installation. A disabled task does not stop a running one.
function Get-BridgeProcess {
    foreach ($process in (Get-Process -Name hidstatus,hidstatus-background -ErrorAction SilentlyContinue)) {
        if ($process.Path -and ($process.Path.StartsWith("$Root\", 'OrdinalIgnoreCase'))) { $process }
    }
}

# Disable and stop only this task, then wait until its processes have gone.
function Stop-Bridge {
    Disable-ScheduledTask -TaskName $TaskName | Out-Null
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    $deadline = (Get-Date).AddSeconds(30)
    while (@(Get-BridgeProcess).Count -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    if (@(Get-BridgeProcess).Count) { throw "A bridge from $Root is still running. Stop it and run setup again." }
}

# Delete a junction without following it.
function Remove-Junction([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and $item.LinkType -eq 'Junction') { [IO.Directory]::Delete($item.FullName, $false) }
    elseif ($item) { throw "Refusing to remove $Path because it is not a junction." }
}

if ($Uninstall) {
    $task = Get-Task
    if ($task) {
        $expected = "$current\hidstatus-background.exe"
        if ($task.Actions.Execute -ne $expected) {
            Write-Warning "Task $TaskName runs $($task.Actions.Execute), not this installation. It was left in place."
        } else {
            Stop-Bridge
            Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
            Write-Output "Removed task $TaskName."
        }
    }
    if (@(Get-BridgeProcess).Count) { throw "A bridge from $Root is still running. Stop it and uninstall again." }
    Remove-Junction $current
    foreach ($link in Get-ChildItem -LiteralPath $Root -Force -Directory -Filter '.previous-*') { Remove-Junction $link.FullName }
    if ($PurgeData) {
        foreach ($name in 'config','identity') {
            $folder = Join-Path $Root $name
            if (!(Test-Path -LiteralPath $folder)) { continue }
            $links = @(Get-Item -LiteralPath $folder -Force) + @(Get-ChildItem -LiteralPath $folder -Recurse -Force) |
                Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }
            if ($links) { throw "Refusing to delete $folder because it contains a link." }
            Remove-Item -LiteralPath $folder -Recurse -Force
            Write-Output "Deleted $folder."
        }
    } else {
        Write-Output "Kept settings and identity under $Root."
    }
    return
}

# --- Install or upgrade ---------------------------------------------------------------
$archive = Get-Item -LiteralPath $Zip
New-Item -ItemType Directory (Join-Path $Root 'config'), (Join-Path $Root 'tools'), $versions -Force | Out-Null
$common = @{ Root = $Root; TaskName = $TaskName; Config = $config }

# A first install writes safe settings: loopback, nothing shared until the user selects devices.
if (!(Test-Path -LiteralPath $config)) {
    [ordered]@{ server = [ordered]@{ bindAddress = '127.0.0.1'; port = $Port }; deviceIds = @() } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $config -Encoding utf8
    Write-Output "Created $config. No devices are shared until you add deviceIds."
}

# Stage the new version beside the others using the release's own helper. It verifies the
# checksum and catalog and never overwrites a version. Take only the helper out of the ZIP first.
if (!(Test-Path -LiteralPath (Join-Path $versions $Version))) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $bootstrap = Join-Path ([IO.Path]::GetTempPath()) ('hidstatus-setup-' + [guid]::NewGuid())
    New-Item -ItemType Directory $bootstrap | Out-Null
    try {
        $reader = [IO.Compression.ZipFile]::OpenRead($archive.FullName)
        try {
            $entry = $reader.Entries | Where-Object FullName -eq 'Manage-HidStatusBridge.ps1'
            if (!$entry) { throw 'The bundled ZIP has no Manage-HidStatusBridge.ps1.' }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, "$bootstrap\Manage-HidStatusBridge.ps1")
        } finally { $reader.Dispose() }
        & "$bootstrap\Manage-HidStatusBridge.ps1" @common -Zip $archive.FullName -Sha256 $Sha256 | Out-Host
    } finally {
        Remove-Item -LiteralPath $bootstrap -Recurse -Force -ErrorAction SilentlyContinue
    }
} else {
    Write-Output "Version $Version is already staged. It is not overwritten."
}
$manage = Join-Path $versions "$Version\Manage-HidStatusBridge.ps1"

$link = Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
$old = if ($link) {
    if ($link.LinkType -ne 'Junction' -or (Split-Path $link.LinkTarget) -ne $versions) { throw "$current is not a junction into $versions." }
    Split-Path $link.LinkTarget -Leaf
} else { 'none' }
$task = Get-Task
$wasDisabled = $task -and $task.State -eq 'Disabled'
$wasRunning = ($task -and $task.State -eq 'Running') -or @(Get-BridgeProcess).Count
$stopped = $false
try {
    if ($old -ne $Version) {
        if ($task) { Stop-Bridge; $stopped = $true }
        elseif (@(Get-BridgeProcess).Count) { throw "A bridge from $Root is running without the $TaskName task. Stop it and run setup again." }
        & $manage @common -Activate $Version -ExpectedCurrent $old | Out-Host
    } else {
        Write-Output "Version $Version is already current."
    }
    if (!$task) {
        & $manage @common -Register | Out-Host
        $task = Get-Task
    }
} finally {
    # Put a task we disabled back, even on failure, so the bridge is not left off.
    if ($stopped -and !$wasDisabled) { Enable-ScheduledTask -TaskName $TaskName | Out-Null }
}
[ordered]@{ TaskName = $TaskName; Version = $Version; Config = $config } |
    ConvertTo-Json | Set-Content -LiteralPath $info -Encoding utf8
$task = Get-Task
if ($task.State -ne 'Disabled' -and ($Start -or $wasRunning)) {
    Start-ScheduledTask -TaskName $TaskName
    Write-Output "Started task $TaskName."
}
Write-Output "Installed $Version (previous: $old). Previous versions stay under $versions for rollback."
