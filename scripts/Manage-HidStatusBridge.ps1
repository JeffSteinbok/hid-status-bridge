#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Plan')]
param(
    [string]$Root = "$env:LOCALAPPDATA\HidStatusBridge",
    [Parameter(Mandatory, ParameterSetName='Stage')][string]$Zip,
    [Parameter(Mandatory, ParameterSetName='Stage')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [Parameter(Mandatory, ParameterSetName='Activate')][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Activate,
    [Parameter(Mandatory, ParameterSetName='Activate')][ValidatePattern('^(none|\d+\.\d+\.\d+)$')][string]$ExpectedCurrent,
    [Parameter(Mandatory, ParameterSetName='Register')][switch]$Register,
    [Parameter(Mandatory, ParameterSetName='Backup')][switch]$Backup,
    [Parameter(ParameterSetName='Backup')][string[]]$Launcher = @(),
    [Parameter(Mandatory, ParameterSetName='Restore')][string]$Restore,
    # Use a separate name such as HidStatusBridge-Test to validate without touching the production task.
    [ValidatePattern('^HidStatusBridge(-[A-Za-z0-9._]+)?$')][string]$TaskName = 'HidStatusBridge',
    [string]$Config
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows is required.' }
$Root = [IO.Path]::GetFullPath($Root, $PWD.Path)
$versions = Join-Path $Root 'versions'
$current = Join-Path $Root 'current'
if (!$Config) { $Config = Join-Path $Root 'config\bridge.json' }
$Config = [IO.Path]::GetFullPath($Config, $PWD.Path)
$name = $TaskName
if ($Root.Contains('%') -or $Config.Contains('%')) { throw 'Avoid environment tokens in task paths.' }
if ((Get-Item -LiteralPath $versions -Force -ErrorAction SilentlyContinue).LinkType) {
    throw 'The versions directory must not be a link.'
}

function Assert-BridgePackage([string]$Directory) {
    foreach ($file in 'hidstatus.exe','hidstatus-background.exe','StartHidStatusBridge.vbs','schemas/config.schema.json') {
        if (!(Test-Path -LiteralPath (Join-Path $Directory $file) -PathType Leaf)) { throw "Missing $file" }
    }
    $cli = Join-Path $Directory 'hidstatus.exe'
    $version = & $cli version
    if ($LASTEXITCODE -or $version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid bridge version.' }
    & $cli validate | Out-Host
    if ($LASTEXITCODE) { throw 'Invalid bundled catalog.' }
    return $version
}

if ($Zip) {
    # Extract a verified archive into a new sibling. Never overwrite an installed version.
    $archive = Get-Item -LiteralPath $Zip
    if ((Get-FileHash -LiteralPath $archive.FullName -Algorithm SHA256).Hash -ne $Sha256) {
        throw 'ZIP checksum mismatch.'
    }
    $stage = Join-Path $versions ('.stage-' + [guid]::NewGuid())
    Expand-Archive -LiteralPath $archive.FullName -DestinationPath $stage
    $version = Assert-BridgePackage $stage
    [IO.Directory]::Move($stage, (Join-Path $versions $version))
    Write-Output "Staged $version. No task or junction changed."
    return
}

function Get-Sha256([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

if ($Restore) {
    # Verify every saved file before changing anything. Never delete a backup or overwrite a launcher.
    $folder = [IO.Path]::GetFullPath($Restore, $PWD.Path)
    $manifest = Get-Content -LiteralPath (Join-Path $folder 'manifest.json') -Raw | ConvertFrom-Json
    $entries = @($manifest.Launchers) + @($manifest.Settings) | Where-Object { $_ }
    foreach ($entry in $entries) {
        $saved = Join-Path $folder $entry.Saved
        if (!(Test-Path -LiteralPath $saved -PathType Leaf) -or (Get-Sha256 $saved) -ne $entry.Sha256) {
            throw "Backup file is missing or changed: $($entry.Saved)"
        }
    }
    foreach ($entry in @($manifest.Launchers) | Where-Object { $_ }) {
        if ((Test-Path -LiteralPath $entry.Path) -and (Get-Sha256 $entry.Path) -ne $entry.Sha256) {
            throw "A different launcher already exists at $($entry.Path). Move it first."
        }
    }
    if (@($manifest.Launchers).Count) {
        $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $name
        if ($task -and $task.State -ne 'Disabled') { throw 'Disable the task before restoring old launchers.' }
    }
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    foreach ($entry in $entries) {
        $saved = Join-Path $folder $entry.Saved
        if (Test-Path -LiteralPath $entry.Path) {
            if ((Get-Sha256 $entry.Path) -eq $entry.Sha256) { continue }
            # Keep the file being replaced beside it so no data is lost.
            [IO.File]::Move($entry.Path, "$($entry.Path).replaced-$stamp")
        }
        [IO.Directory]::CreateDirectory((Split-Path $entry.Path)) | Out-Null
        Copy-Item -LiteralPath $saved -Destination $entry.Path
    }
    Write-Output "Restored $(@($manifest.Launchers).Count) launchers and $(@($manifest.Settings).Count) setting files. Backup kept at $folder."
    Write-Output "Task and junction unchanged. Previous version was $($manifest.PreviousVersion). Use -Activate for the version."
    return
}

if (!(Test-Path -LiteralPath $Config -PathType Leaf)) { throw 'Supply an external configuration file.' }
if ($Config.StartsWith("$current\", 'OrdinalIgnoreCase') -or $Config.StartsWith("$versions\", 'OrdinalIgnoreCase')) {
    throw 'Keep configuration outside current and versions.'
}
if ($Backup) {
    # Copy only. Nothing is stopped, replaced or deleted, and each backup folder is new.
    $configDir = Split-Path $Config
    if ("$versions\".StartsWith("$configDir\", 'OrdinalIgnoreCase')) { throw 'Keep configuration in its own folder.' }
    $folder = Join-Path $Root ("backups\$(Get-Date -Format 'yyyyMMdd-HHmmss')-$([guid]::NewGuid().ToString('N').Substring(0, 6))")
    [IO.Directory]::CreateDirectory($folder) | Out-Null
    function Save-File([string]$Path, [string]$Group, [string]$Name) {
        $item = Get-Item -LiteralPath $Path -Force
        if ($item.LinkType) { throw "Links cannot be backed up: $Path" }
        $relative = Join-Path $Group $Name
        [IO.Directory]::CreateDirectory((Split-Path (Join-Path $folder $relative))) | Out-Null
        Copy-Item -LiteralPath $Path -Destination (Join-Path $folder $relative)
        [pscustomobject]@{ Path = $item.FullName; Saved = $relative; Sha256 = Get-Sha256 $item.FullName }
    }
    $settingsFiles = foreach ($file in Get-ChildItem -LiteralPath $configDir -Recurse -File -Force) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Links cannot be backed up: $($file.FullName)" }
        Save-File $file.FullName 'settings' ([IO.Path]::GetRelativePath($configDir, $file.FullName))
    }
    $launcherFiles = foreach ($path in $Launcher) {
        $path = [IO.Path]::GetFullPath($path, $PWD.Path)
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing launcher: $path" }
        Save-File $path 'launchers' ('{0}-{1}' -f ([guid]::NewGuid().ToString('N').Substring(0, 6)), (Split-Path $path -Leaf))
    }
    $link = Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
    $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $name
    if ($task) { Export-ScheduledTask -TaskName $name | Set-Content -LiteralPath (Join-Path $folder 'task.xml') -Encoding utf8 }
    [pscustomobject]@{
        Created = (Get-Date).ToString('o'); Task = $name; PreviousVersion = if ($link) { Split-Path $link.LinkTarget -Leaf } else { 'none' }
        Launchers = @($launcherFiles); Settings = @($settingsFiles)
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $folder 'manifest.json') -Encoding utf8
    Write-Output "Backup saved at $folder"
    return
}
if ($Activate) {
    $target = Join-Path $versions $Activate
    if ((Get-Item -LiteralPath $target).LinkType -or (Assert-BridgePackage $target) -ne $Activate) {
        throw 'Version directory mismatch.'
    }
    & "$target\hidstatus.exe" check-config --config $Config
    if ($LASTEXITCODE) { throw 'Configuration check failed.' }
    $previous = Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
    if ($ExpectedCurrent -eq 'none') {
        if ($previous) { throw 'Expected a first install.' }
    } elseif (!$previous -or $previous.LinkType -ne 'Junction' -or
              $previous.LinkTarget -ne (Join-Path $versions $ExpectedCurrent)) {
        throw 'Unexpected current junction. Check the active version.'
    }
    if ($Activate -eq $ExpectedCurrent) { throw 'Already current.' }
    $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -eq $name
    if ($task -and $task.State -ne 'Disabled') { throw 'Disable the task and stop the bridge before switching.' }
    if ($previous) {
        # Disabling a task alone does not stop an already running instance.
        $locations = @($current, $previous.LinkTarget)
        foreach ($process in (Get-Process -Name hidstatus,hidstatus-background -ErrorAction SilentlyContinue)) {
            if ($process.Path -and (Split-Path $process.Path) -in $locations) {
                throw 'Stop the running bridge before switching.'
            }
        }
    }
    $next = Join-Path $Root ('.next-' + [guid]::NewGuid())
    $saved = Join-Path $Root ('.previous-' + [guid]::NewGuid())
    New-Item -ItemType Junction -Path $next -Target $target | Out-Null
    if ((Get-Item -LiteralPath $next).LinkTarget -ne $target) { throw 'Junction verification failed.' }
    try {
        if ($previous) { [IO.Directory]::Move($current, $saved) }
        [IO.Directory]::Move($next, $current)
    }
    catch {
        # Put the old junction back. Report both failures so no recovery path is hidden.
        if ($previous -and !(Test-Path -LiteralPath $current) -and (Test-Path -LiteralPath $saved)) {
            [IO.Directory]::Move($saved, $current)
        }
        throw
    }
    finally {
        # Remove an unused staging junction without touching its target.
        $leftover = Get-Item -LiteralPath $next -Force -ErrorAction SilentlyContinue
        if ($leftover.LinkType -eq 'Junction') { [IO.Directory]::Delete($next, $false) }
    }
    Write-Output "Current version is $Activate. No process started."
    if ($previous) { Write-Output "Previous junction preserved at $saved" }
    return
}

# Default to an in-memory preview. Register only on request and never replace an existing task.
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$principal = New-ScheduledTaskPrincipal -UserId $sid -LogonType Interactive -RunLevel Limited
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $sid
$trigger.Delay = 'PT30S'
$trigger.Repetition = (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)).Repetition
# The logon repetition alone does not re-arm after a manual start and does not restart a killed bridge.
# A separate time trigger that repeats indefinitely keeps starting a missing instance (IgnoreNew skips a running one).
$repeat = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$action = New-ScheduledTaskAction -Execute "$current\hidstatus-background.exe" -WorkingDirectory $current `
    -Argument ('serve --wait-for-address --watchdog --config "' + $Config + '"')
$plan = New-ScheduledTask -Action $action -Settings $settings -Trigger @($trigger, $repeat) -Principal $principal
if (!$Register) { return $plan }
$link = Get-Item -LiteralPath $current
if ($link.LinkType -ne 'Junction' -or (Split-Path $link.LinkTarget) -ne $versions -or
    (Split-Path $link.LinkTarget -Leaf) -ne (Assert-BridgePackage $current)) {
    throw 'Activate a version first.'
}
& "$current\hidstatus.exe" check-config --config $Config
if ($LASTEXITCODE) { throw 'Configuration check failed.' }
Register-ScheduledTask -TaskName $name -InputObject $plan
