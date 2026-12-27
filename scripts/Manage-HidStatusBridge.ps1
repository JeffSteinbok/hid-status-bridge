#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Plan')]
param(
    [string]$Root = "$env:LOCALAPPDATA\HidStatusBridge",
    [Parameter(Mandatory, ParameterSetName='Stage')][string]$Zip,
    [Parameter(Mandatory, ParameterSetName='Stage')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [Parameter(Mandatory, ParameterSetName='Activate')][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Activate,
    [Parameter(Mandatory, ParameterSetName='Activate')][ValidatePattern('^(none|\d+\.\d+\.\d+)$')][string]$ExpectedCurrent,
    [Parameter(Mandatory, ParameterSetName='Register')][switch]$Register,
    [string]$Config
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Windows is required.' }
$Root = [IO.Path]::GetFullPath($Root, $PWD.Path)
$versions = Join-Path $Root 'versions'
$current = Join-Path $Root 'current'
if (!$Config) { $Config = Join-Path $Root 'config\bridge.json' }
$Config = [IO.Path]::GetFullPath($Config, $PWD.Path)
$name = 'HidStatusBridge'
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

if (!(Test-Path -LiteralPath $Config -PathType Leaf)) { throw 'Supply an external configuration file.' }
if ($Config.StartsWith("$current\", 'OrdinalIgnoreCase') -or $Config.StartsWith("$versions\", 'OrdinalIgnoreCase')) {
    throw 'Keep configuration outside current and versions.'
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
    if ($previous) { [IO.Directory]::Move($current, $saved) }
    try { [IO.Directory]::Move($next, $current) }
    catch {
        if ($previous) { [IO.Directory]::Move($saved, $current) }
        throw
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
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
$action = New-ScheduledTaskAction -Execute "$current\hidstatus-background.exe" -WorkingDirectory $current `
    -Argument ('serve --wait-for-address --watchdog --config "' + $Config + '"')
$plan = New-ScheduledTask -Action $action -Settings $settings -Trigger $trigger -Principal $principal
if (!$Register) { return $plan }
$link = Get-Item -LiteralPath $current
if ($link.LinkType -ne 'Junction' -or (Split-Path $link.LinkTarget) -ne $versions -or
    (Split-Path $link.LinkTarget -Leaf) -ne (Assert-BridgePackage $current)) {
    throw 'Activate a version first.'
}
& "$current\hidstatus.exe" check-config --config $Config
if ($LASTEXITCODE) { throw 'Configuration check failed.' }
Register-ScheduledTask -TaskName $name -InputObject $plan
