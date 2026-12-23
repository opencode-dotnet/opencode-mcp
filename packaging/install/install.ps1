function Invoke-OpenCodeMcpInstaller {
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Version,
    [string]$InstallDir,
    [switch]$AddToPath,
    [switch]$Uninstall,
    [string]$AssetDir
)

Set-StrictMode -Off
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Given = $PSBoundParameters
$FromFile = [bool]{}.File
$Prefix = 'opencode-mcp: '

function Write-InstallerMessage($Message) { Write-Output ($Prefix + $Message) }
# A message with our prefix is a refusal. Every other error is a failed operation, and the phase names it.
function Deny-Installation($Message) { throw ($Prefix + $Message) }
function Get-InstallerPath($Value, $Option) {
    if ([string]::IsNullOrEmpty($Value) -or $Value.IndexOfAny([char[]]"`r`n") -ge 0) { Deny-Installation "Option requires a value: $Option." }
    try { $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Value) } catch { Deny-Installation "Install collision: $Value." }
    if ($full -ceq [IO.Path]::GetPathRoot($full)) { $full } else { $full.TrimEnd('\', '/') }
}
# Virus scanners hold new files for a moment. So an operation on our own files runs again for up to 10 seconds
# while Windows says that a file is in use or denies the access.
function Invoke-InstallerOperation([scriptblock]$Operation) {
    for ($try = 1; ; $try++) {
        try { & $Operation; return }
        catch {
            if ($try -eq 20 -or $_.Exception.GetBaseException().HResult -notin @(-2147024864, -2147024891)) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}
function Invoke-InstallerMove($From, $To) { Invoke-InstallerOperation { [IO.Directory]::Move($From, $To) } }
function Invoke-InstallerDelete([string[]]$Paths) {
    foreach ($path in $Paths) { Invoke-InstallerOperation { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force } } }
}
# Windows moves the folder of a running program too. So the program is opened alone first, which fails while the server runs.
function Invoke-InstallerMoveAway {
    if ([IO.File]::Exists($command)) {
        try { Invoke-InstallerOperation { [IO.File]::Open($command, 'Open', 'ReadWrite', 'None').Dispose() } }
        catch { if ($_.Exception.GetBaseException().HResult -eq -2147024864) { Deny-Installation 'The installed server is in use. Close the program that runs it, then try again.' }; throw }
    }
    Invoke-InstallerDelete $previous
    if (Test-Path -LiteralPath $current) { Invoke-InstallerMove $current $previous }
}
# Leaves the installed version and our records, whatever this run or a stopped one left beside them.
function Invoke-InstallerTidy {
    Invoke-InstallerDelete @(Get-ChildItem -LiteralPath $own -Force | Where-Object { $_.Name -notin @('owner', 'path.record') } | ForEach-Object { $_.FullName })
}
# The owner record goes last, so that the next run can finish a removal that was stopped.
function Invoke-InstallerRemoval {
    if (Test-Path -LiteralPath $own) { Invoke-InstallerTidy; Invoke-InstallerDelete $own }
    if ($created -and (Test-Path -LiteralPath $install) -and -not @(Get-ChildItem -LiteralPath $install -Force).Count) { Invoke-InstallerDelete $install }
}
# The PATH of the user as it is written in the registry, with its entries that are not ours and the number of ours.
function Get-InstallerUserPath {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Environment')
    try {
        $value = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $kind = if ($null -eq $value) { [Microsoft.Win32.RegistryValueKind]::ExpandString } else { $key.GetValueKind('Path') }
    } finally { $key.Dispose() }
    if ("$kind" -notin @('String', 'ExpandString')) { Deny-Installation 'PATH ownership is ambiguous: user-Path.' }
    $entries = @(([string]$value).Split(';'))
    @{ Value = $value; Kind = $kind; Others = @($entries -ine $current); Ours = @($entries -ieq $current).Count }
}
function Invoke-InstallerPathWrite($Value, $Kind) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Environment')
    try { if ($null -eq $Value) { $key.DeleteValue('Path', $false) } else { $key.SetValue('Path', $Value, $Kind) } } finally { $key.Dispose() }
    # Removing a user variable that does not exist changes nothing, and .NET then tells the open windows that the environment changed.
    try { [Environment]::SetEnvironmentVariable('OPENCODE_MCP_INSTALLER', [NullString]::Value, 'User') } catch { Write-Verbose $_.Exception.GetBaseException().Message }
}
# Our recorded entry must be there once. If it is gone, there is nothing to remove.
function Test-InstallerPathOwned {
    if (-not [IO.File]::Exists($record)) { return $false }
    $ours = (Get-InstallerUserPath).Ours
    if ($ours -gt 1) { Deny-Installation 'PATH ownership is ambiguous: user-Path.' }
    $ours -eq 1
}
function Invoke-InstallerDownload($Name, $Target) {
    if ($Given.ContainsKey('AssetDir')) { [IO.File]::Copy((Join-Path $AssetDir $Name), $Target); return }
    if ([Net.ServicePointManager]::SecurityProtocol -ne [Net.SecurityProtocolType]::SystemDefault) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    }
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/opencode-dotnet/opencode-mcp/releases/download/v$Version/$Name" -OutFile $Target
}

$OpenCodeMcpReleaseVersion = '0.1.0-preview.3'
$phase = 'staging'; $code = 0; $failure = @(); $started = $false; $activated = $false
try {
    if ($Uninstall -and ($Given.ContainsKey('Version') -or $Given.ContainsKey('AssetDir') -or $Given.ContainsKey('AddToPath'))) { Deny-Installation 'Uninstall accepts only the installation directory.' }
    if (-not $Given.ContainsKey('Version')) { $Version = $OpenCodeMcpReleaseVersion }
    $number = '(0|[1-9][0-9]*)'; $word = '(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
    if ($Version -cnotmatch "\A$number\.$number\.$number(-$word(\.$word)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z") { Deny-Installation 'Version must be an exact SemVer 2.0.0 value without a leading v.' }
    if ($env:OS -cne 'Windows_NT') { Deny-Installation "Unsupported platform: $([Environment]::OSVersion.Platform)/$env:PROCESSOR_ARCHITECTURE." }
    if (-not [Environment]::Is64BitProcess) { Deny-Installation 'A 64-bit operating system and shell process are required.' }
    $architecture = (Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment' -Name PROCESSOR_ARCHITECTURE).PROCESSOR_ARCHITECTURE
    switch ($architecture) { 'AMD64' { $rid = 'win-x64' } 'ARM64' { $rid = 'win-arm64' } default { Deny-Installation "Unsupported platform: Windows/$architecture." } }

    if (-not $Given.ContainsKey('InstallDir')) { $InstallDir = Join-Path $env:LOCALAPPDATA 'Programs/opencode-mcp' }
    if ($Given.ContainsKey('AssetDir')) { $AssetDir = Get-InstallerPath $AssetDir '-AssetDir' }
    $install = Get-InstallerPath $InstallDir '-InstallDir'
    $current = Join-Path $install 'current'; $command = Join-Path $current 'opencode-mcp.exe'
    $own = Join-Path $install '.opencode-mcp'; $owner = Join-Path $own 'owner'; $record = Join-Path $own 'path.record'
    $previous = Join-Path $own 'previous'; $staging = Join-Path $own 'staging'
    if ($AddToPath -and $install.Contains(';')) { Deny-Installation 'PATH ownership is ambiguous: user-Path.' }
    $created = -not (Test-Path -LiteralPath $install)
    if (-not $created) {
        $item = Get-Item -LiteralPath $install -Force
        if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Deny-Installation "Install collision: $install." }
    }
    # A folder with our owner record is ours: 'current' and '.opencode-mcp' as a whole. Without the record both are foreign.
    $owned = [IO.File]::Exists($owner)
    if ($owned) {
        $lines = @([IO.File]::ReadAllLines($owner))
        if ($lines[0] -cne 'opencode-mcp' -or $lines[1] -ine $install) { Deny-Installation "Install collision: $own." }
        $created = $lines[2] -ceq '1'
    } else {
        if ((Test-Path -LiteralPath $own) -and @(Get-ChildItem -LiteralPath $own -Force).Count) { Deny-Installation "Install collision: $own." }
        if (Test-Path -LiteralPath $current) { Deny-Installation "Install collision: $current." }
    }
    if ($Uninstall) {
        if (-not $owned) { Write-InstallerMessage "No owned installation: $install" }
        else {
            $pathOwned = Test-InstallerPathOwned
            $phase = 'uninstall'
            Invoke-InstallerMoveAway
            $phase = 'path'
            if ($pathOwned) {
                $path = Get-InstallerUserPath
                $value = $path.Others -join ';'
                if ($value -ceq '' -and [IO.File]::ReadAllLines($record)[1] -ceq 'absent') { $value = $null }
                Invoke-InstallerPathWrite $value $path.Kind
            }
            $phase = 'cleanup'
            Invoke-InstallerRemoval
            Write-InstallerMessage "Uninstalled opencode-mcp: $install"
        }
    } else {
        foreach ($name in 'Get-FileHash', 'Invoke-WebRequest') {
            if (-not (Get-Command $name -ErrorAction SilentlyContinue)) { Deny-Installation "Required command is unavailable: $name." }
        }
        foreach ($found in @(Get-Command opencode-mcp -All -ErrorAction SilentlyContinue)) {
            if ($found.Source -ine $command) { Deny-Installation "Install collision: $($found.Source)." }
        }
        $addPath = -not (Test-InstallerPathOwned) -and $AddToPath -and (Get-InstallerUserPath).Ours -eq 0
        $started = $true
        [void][IO.Directory]::CreateDirectory($own)
        if (-not $owned) { [IO.File]::WriteAllLines($owner, @('opencode-mcp', $install, [string][int]$created)) }
        Invoke-InstallerDelete $staging
        [void][IO.Directory]::CreateDirectory($staging)

        $phase = 'download'
        $archive = "opencode-mcp-$Version-$rid.zip"
        $sums = Join-Path $staging 'SHA256SUMS'
        Invoke-InstallerDownload 'SHA256SUMS' $sums
        $entry = @([IO.File]::ReadAllLines($sums) | Where-Object { $_.EndsWith("  $archive", [StringComparison]::Ordinal) })
        if ($entry.Count -ne 1 -or $entry[0] -cnotmatch ('\A[0-9a-f]{64}  ' + [regex]::Escape($archive) + '\z')) { Deny-Installation "Invalid checksum entry: $archive." }
        $marker = Join-Path $current '.installed'
        $result = 'Already installed'
        if (-not ([IO.File]::Exists($command) -and [IO.File]::Exists($marker) -and [IO.File]::ReadAllText($marker) -ceq $entry[0])) {
            $result = 'Installed'
            $file = Join-Path $staging $archive; $payload = Join-Path $staging 'payload'
            Invoke-InstallerDownload $archive $file
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ine $entry[0].Substring(0, 64)) { Deny-Installation "SHA-256 mismatch: $archive." }
            $phase = 'staging'
            # Windows PowerShell's Expand-Archive hides the cause when an archive with folders is damaged.
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            [IO.Compression.ZipFile]::ExtractToDirectory($file, $payload)
            if (-not [IO.File]::Exists((Join-Path $payload 'opencode-mcp.exe'))) { throw 'The archive has no opencode-mcp.exe.' }
            [IO.File]::WriteAllText((Join-Path $payload '.installed'), $entry[0])
            $phase = 'activation'
            Invoke-InstallerMoveAway
            try { Invoke-InstallerMove $payload $current } catch { if (Test-Path -LiteralPath $previous) { Invoke-InstallerMove $previous $current }; throw }
        }
        $activated = $true
        Write-InstallerMessage "$result $Version ($rid): $command"
        if ($addPath) {
            # The record comes first: a record without its entry is harmless, an entry without its record would stay forever.
            try {
                $path = Get-InstallerUserPath
                $before = if ($null -eq $path.Value) { 'absent' } else { 'present' }
                [IO.File]::WriteAllLines($record, @($current, $before))
                Invoke-InstallerPathWrite $(if ([string]::IsNullOrEmpty($path.Value)) { $current } else { $path.Value + ';' + $current }) $path.Kind
            } catch { [IO.File]::Delete($record); Write-Verbose $_.Exception.GetBaseException().Message; Deny-Installation 'The server is installed, but PATH could not be changed.' }
            Write-InstallerMessage 'PATH updated for future login sessions.'
        } else { Write-InstallerMessage 'PATH unchanged.' }
    }
} catch {
    $cause = $_.Exception.GetBaseException(); $refused = $cause.Message.StartsWith($Prefix, [StringComparison]::Ordinal)
    Write-Verbose ('{0}: {1}' -f $cause.GetType().FullName, ($cause.Message -replace '[\r\n]+', ' '))
    $code = if ($refused -and -not $activated) { 2 } else { 1 }
    $failure = @(if ($refused) { $cause.Message } else { $Prefix + "Installation failed during $phase." })
}
if ($started) {
    # Without 'current' nothing is removed from an owned folder: 'previous' can be the only copy.
    try { if (Test-Path -LiteralPath $current) { Invoke-InstallerTidy } elseif (-not $owned) { Invoke-InstallerRemoval } }
    catch { Write-Verbose $_.Exception.GetBaseException().Message; $code = [Math]::Max($code, 1); $failure += $Prefix + "Cleanup failed; retained owned directory: $own." }
}
if ($code -ne 0 -and -not $FromFile) { throw ($failure -join "`n") }
foreach ($line in $failure) { [Console]::Error.WriteLine($line) }
if ($FromFile) { exit $code }
}
# PowerShell binds the arguments of a script text, but gives '-Switch:$value' in $args as two values. This puts those together again.
function Invoke-OpenCodeMcpInstallerEntry([object[]]$Arguments) {
    $pairs = @{}
    $others = @(for ($i = 0; $i -lt $Arguments.Count; $i++) {
        $name = if ($null -ne $Arguments[$i]) { $Arguments[$i].PSObject.Properties['<CommandParameterName>'] }
        if ($name -and ([string]$Arguments[$i]).EndsWith(':')) { $i++; $pairs[$name.Value] = $Arguments[$i] } else { , $Arguments[$i] }
    })
    Invoke-OpenCodeMcpInstaller @others @pairs
}
Invoke-OpenCodeMcpInstallerEntry $args
