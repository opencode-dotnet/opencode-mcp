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
$Options = $PSBoundParameters
$FileInvocation = [bool]{}.File

function Write-InstallerMessage($Message) { Write-Output ('opencode-mcp: ' + $Message) }
function Write-InstallerFailure($Failure) {
    $cause = $Failure.Exception.GetBaseException()
    if ($cause.Data.Contains('OpenCodeMcpInstaller.Logged')) { return }
    $cause.Data['OpenCodeMcpInstaller.Logged'] = $true
    Write-Verbose ('{0}: {1}' -f $cause.GetType().FullName, ($cause.Message -replace '[\r\n]+', ' '))
}
function Test-InstallerVersion($Value) {
    if ($Value -cnotmatch '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-([0-9A-Za-z-]+)(\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z') { return $false }
    $core = ($Value -split '\+')[0]
    if ($core.Contains('-')) {
        foreach ($identifier in $core.Substring($core.IndexOf('-') + 1).Split('.')) {
            if ($identifier -cmatch '^0[0-9]+$') { return $false }
        }
    }
    return $true
}
function Get-InstallerPath($Value, $Option) {
    if ([string]::IsNullOrEmpty($Value) -or $Value.IndexOfAny([char[]]"`r`n") -ge 0) { $state.Refused = $true; throw "opencode-mcp: Option requires a value: $Option." }
    try {
        $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Value)
        if ($full -ceq [IO.Path]::GetPathRoot($full)) { $full } else { $full.TrimEnd('\', '/') }
    }
    catch { Write-InstallerFailure $_; $state.Refused = $true; throw "opencode-mcp: Install collision: $Value." }
}
function Get-InstallerHash($Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant() }
function Get-InstallerInventory($Directory) {
    $entries = @(Get-ChildItem -LiteralPath $Directory -Recurse -Force | ForEach-Object {
        $relative = $_.FullName.Substring($Directory.Length + 1).Replace('\', '/')
        if (($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $state.Refused = $true; throw "opencode-mcp: Installed files differ from the ownership record: $relative." }
        if ($_.PSIsContainer) { 'directory  ' + $relative }
        else { (Get-InstallerHash $_.FullName) + '  ' + $relative }
    })
    [Array]::Sort($entries, [StringComparer]::Ordinal)
    $entries
}
function Get-InstallerRecord($Name) {
    $path = Join-Path $state.Private $Name
    if (-not [IO.File]::Exists($path) -or ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Private)." }
    [IO.File]::ReadAllLines($path)
}
function Test-InstallerPayload($Payload = (Join-Path $state.Install 'current')) {
    $inventory = @(Get-InstallerRecord 'inventory')
    if (-not [IO.Directory]::Exists($payload) -or ((Get-Item -LiteralPath $payload -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { $state.Refused = $true; throw 'opencode-mcp: Installed files differ from the ownership record: current.' }
    foreach ($entry in $inventory) {
        $parts = $entry -split '  ', 2
        if ($parts.Count -ne 2 -or [IO.Path]::IsPathRooted($parts[1]) -or $parts[1] -match '(^|[\\/])\.\.([\\/]|$)') { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Private)." }
        $path = Join-Path $payload $parts[1]
        if (-not (Test-Path -LiteralPath $path) -or ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { $state.Refused = $true; throw "opencode-mcp: Installed files differ from the ownership record: $($parts[1])." }
        if ($parts[0] -ceq 'directory') {
            if (-not [IO.Directory]::Exists($path)) { $state.Refused = $true; throw "opencode-mcp: Installed files differ from the ownership record: $($parts[1])." }
        } elseif (-not [IO.File]::Exists($path) -or (Get-InstallerHash $path) -cne $parts[0]) {
            $state.Refused = $true
            throw "opencode-mcp: Installed files differ from the ownership record: $($parts[1])."
        }
    }
    $actual = @(Get-InstallerInventory $payload)
    if (($actual -join "`n") -cne ($inventory -join "`n")) {
        $extra = @($actual | Where-Object { $inventory -cnotcontains $_ })
        $relative = if ($extra.Count) { ($extra[0] -split '  ', 2)[1] } else { 'inventory' }
        $state.Refused = $true
        throw "opencode-mcp: Installed files differ from the ownership record: $relative."
    }
}
function Test-InstallerRemovingPayloadComplete($Payload) {
    $inventory = @(Get-InstallerRecord 'inventory')
    if (-not $inventory.Count) { $state.Refused = $true; throw 'Invalid inventory.' }
    $paths = @(); $previous = $null
    foreach ($entry in $inventory) {
        $parts = $entry -split '  ', 2
        if ($entry -cnotmatch '\A(directory|[0-9a-f]{64})  [^\r\n]+\z' -or [string]::CompareOrdinal($previous, $entry) -ge 0 -or $paths -ccontains $parts[1]) {
            $state.Refused = $true; throw 'Invalid inventory.'
        }
        foreach ($component in $parts[1].Split('/')) {
            if ($component -in @('', '.', '..') -or $component.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) { $state.Refused = $true; throw 'Invalid inventory.' }
        }
        $parent = $parts[1]
        while ($parent.Contains('/')) {
            $parent = $parent.Substring(0, $parent.LastIndexOf('/'))
            if ($inventory -cnotcontains ('directory  ' + $parent)) { $state.Refused = $true; throw 'Invalid inventory.' }
        }
        $paths += $parts[1]; $previous = $entry
    }
    $actual = @(Get-InstallerInventory $Payload)
    if (@($actual | Where-Object { $inventory -cnotcontains $_ }).Count) { $state.Refused = $true; throw 'Invalid payload.' }
    return $actual.Count -eq $inventory.Count
}
function Get-InstallerSelection {
    $selection = @(Get-InstallerRecord 'current')
    if ($selection.Count -notin @(2,3) -or -not (Test-InstallerVersion $selection[0]) -or $selection[1] -notin @('win-x64','win-arm64') -or ($selection.Count -eq 3 -and $selection[2] -cnotmatch '\A[0-9a-f]{64}\z')) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Private)." }
    $state.OldVersion = $selection[0]; $state.OldRid = $selection[1]
    $state.OldArchiveHash = if ($selection.Count -eq 3) { $selection[2] } else { $null }
}
function Get-InstallerOwnership {
    if (-not (Test-Path -LiteralPath $state.Private)) {
        return
    }
    if (((Get-Item -LiteralPath $state.Private -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Private)." }
    $owner = @(Get-InstallerRecord 'owner')
    if ($owner.Count -ne 3 -or $owner[0] -cne 'opencode-mcp' -or -not [string]::Equals($owner[1], $state.Install, [StringComparison]::OrdinalIgnoreCase) -or $owner[2] -notin @('0','1')) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Private)." }
    $state.Created = $owner[2] -ceq '1'
    $current = Join-Path $state.Install 'current'
    $present = Test-Path -LiteralPath $current
    $leftovers = @(); $removing = @()
    foreach ($entry in Get-ChildItem -LiteralPath $state.Private -Force) {
        if ($entry.Name -cin @('owner','current','inventory','path.record')) { continue }
        if ($entry.PSIsContainer -and -not ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            if ($present -and $entry.Name -cmatch '\A(staging|previous|temporary|removing)-[0-9a-f]{32}\z') { $leftovers += $entry; continue }
            if (-not $present -and $entry.Name -cmatch '\Aremoving-[0-9a-f]{32}\z') { $removing += $entry; continue }
        }
        $state.Refused = $true; throw "opencode-mcp: Installed files differ from the ownership record: .opencode-mcp/$($entry.Name)."
    }
    if ($removing.Count -gt 1) { $state.Refused = $true; throw "opencode-mcp: Installed files differ from the ownership record: .opencode-mcp/$($removing[0].Name)." }
    if (-not $present) {
        if ($removing.Count -eq 1) {
            try { Get-InstallerSelection; $complete = Test-InstallerRemovingPayloadComplete $removing[0].FullName }
            catch {
                if (-not $state.Refused) { throw }
                Write-InstallerFailure $_
                throw "opencode-mcp: Installed files differ from the ownership record: .opencode-mcp/$($removing[0].Name)."
            }
            if ($complete) { Invoke-InstallerOperation { [IO.Directory]::Move($removing[0].FullName, $current) } }
            else {
                $record = @(Get-InstallerPathRecord)
                if ($record.Count) {
                    $path = Get-InstallerUserPath
                    if (@(([string]$path.Value).Split(';') | Where-Object { [string]::Equals($_, $record[0], [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) { Get-InstallerPathOwnership }
                }
                Invoke-InstallerOperation { [IO.Directory]::Delete($removing[0].FullName, $true) }
                $removing = @()
            }
        }
        $record = @(Get-InstallerPathRecord)
        if ($record.Count) {
            $path = Get-InstallerUserPath
            if (@(([string]$path.Value).Split(';') | Where-Object { [string]::Equals($_, $record[0], [StringComparison]::OrdinalIgnoreCase) }).Count -eq 0) {
                Invoke-InstallerOperation { [IO.File]::Delete((Join-Path $state.Private 'path.record')) }
            }
        }
        if ($removing.Count -eq 0) {
            Get-InstallerPathOwnership
            Invoke-InstallerPathRemoval
            $state.PathOwned = $false; $state.PathOriginallyAbsent = $null
            Invoke-InstallerRecordRemoval
            Invoke-InstallerOperation { [IO.Directory]::Delete($state.Private) }
            if ($state.Created -and [IO.Directory]::GetFileSystemEntries($state.Install).Length -eq 0) { Invoke-InstallerOperation { [IO.Directory]::Delete($state.Install) } }
            return
        }
    }
    Get-InstallerSelection
    Test-InstallerPayload
    Get-InstallerPathOwnership
    foreach ($entry in $leftovers) { Invoke-InstallerOperation { [IO.Directory]::Delete($entry.FullName, $true) } }
    $state.Owned = $true
}
function Get-InstallerUserPath {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $false)
    try {
        if ($null -eq $key) { return @{ Value = $null; Kind = [Microsoft.Win32.RegistryValueKind]::ExpandString } }
        $value = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        $kind = if ($null -ne $value) { $key.GetValueKind('Path') } else { [Microsoft.Win32.RegistryValueKind]::ExpandString }
        if ($kind -notin @([Microsoft.Win32.RegistryValueKind]::String, [Microsoft.Win32.RegistryValueKind]::ExpandString)) { $state.Refused = $true; throw 'opencode-mcp: PATH ownership is ambiguous: user-Path.' }
        @{ Value = $value; Kind = $kind }
    } finally { if ($null -ne $key) { $key.Dispose() } }
}
function Invoke-InstallerPathBroadcast {
    if (-not ('OpenCodeMcpInstaller.NativeMethods' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace OpenCodeMcpInstaller {
    public static class NativeMethods {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr window, uint message,
            UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
    }
}
'@
    }
    $result = [UIntPtr]::Zero
    [void][OpenCodeMcpInstaller.NativeMethods]::SendMessageTimeout([IntPtr]0xffff, 0x1a, [UIntPtr]::Zero, 'Environment', 2, 5000, [ref]$result)
}
function Invoke-InstallerPathWrite($Value, $Kind) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Environment')
    try {
        if ($null -eq $Value) { $key.DeleteValue('Path', $false) }
        else { $key.SetValue('Path', $Value, $Kind) }
    } finally { $key.Dispose() }
    try { Invoke-InstallerPathBroadcast } catch { Write-InstallerFailure $_; return } # Notification is best-effort after the registry write.
}
function Get-InstallerPathRecord {
    if (-not (Test-Path -LiteralPath (Join-Path $state.Private 'path.record'))) { return }
    $record = @(Get-InstallerRecord 'path.record')
    $token = Join-Path $state.Install 'current'
    if ($record.Count -ne 2 -or -not [string]::Equals($record[0], $token, [StringComparison]::OrdinalIgnoreCase) -or $record[1] -notin @('absent','present')) { $state.Refused = $true; throw 'opencode-mcp: PATH ownership is ambiguous: user-Path.' }
    $record
}
function Get-InstallerPathOwnership {
    $state.PathOwned = $false
    $record = @(Get-InstallerPathRecord)
    if (-not $record.Count) { return }
    $token = $record[0]
    $current = Get-InstallerUserPath
    $tokens = @(([string]$current.Value).Split(';'))
    if (@($tokens | Where-Object { [string]::Equals($_, $token, [StringComparison]::OrdinalIgnoreCase) }).Count -ne 1) { $state.Refused = $true; throw 'opencode-mcp: PATH ownership is ambiguous: user-Path.' }
    $state.PathOwned = $true
    $state.PathOriginallyAbsent = $record[1] -ceq 'absent'
}
function Invoke-InstallerPathRemoval {
    if (-not $state.PathOwned) { return }
    Get-InstallerPathOwnership
    $current = Get-InstallerUserPath
    $token = Join-Path $state.Install 'current'
    $tokens = @(([string]$current.Value).Split(';'))
    $remaining = @($tokens | Where-Object { -not [string]::Equals($_, $token, [StringComparison]::OrdinalIgnoreCase) })
    $value = $remaining -join ';'
    if ($state.PathOriginallyAbsent -and $value -ceq '') { $value = $null }
    Invoke-InstallerPathWrite $value $current.Kind
}
function Invoke-InstallerPathAddition {
    if (-not $state.AddPath -or $state.PathOwned) { return }
    $token = Join-Path $state.Install 'current'
    $current = Get-InstallerUserPath
    if (@(([string]$current.Value).Split(';') | Where-Object { $_ -ieq $token }).Count -gt 0) { return }
    $state.PathOriginallyAbsent = $null -eq $current.Value
    $value = if ([string]::IsNullOrEmpty($current.Value)) { $token } else { $current.Value + ';' + $token }
    Invoke-InstallerPathWrite $value $current.Kind
    # Rollback owns the PATH token only once the registry write has succeeded.
    $state.PathWritten = $true
    $absent = if ($state.PathOriginallyAbsent) { 'absent' } else { 'present' }
    [IO.File]::WriteAllLines((Join-Path $state.Work 'path.record'), @($token, $absent), (New-Object Text.UTF8Encoding $false))
    $state.PathOwned = $true
    $state.PathChanged = $true
}
function Invoke-InstallerRecordReplace($Source, $Destination) {
    Invoke-InstallerOperation {
        # $null binds as an empty backup filename, not a null string, on both runtimes.
        if ([IO.File]::Exists($Destination)) { [IO.File]::Replace($Source, $Destination, [NullString]::Value) }
        else { [IO.File]::Move($Source, $Destination) }
    }
}
function Test-InstallerCommandRunning {
    $unreadable = 0
    $running = @(foreach ($process in Get-Process) {
        try {
            $path = $process.Path
            if (-not $path) { $unreadable++ }
            if ($path -and [string]::Equals($path, $state.Command, [StringComparison]::OrdinalIgnoreCase)) { $process.Id }
        } catch { Write-InstallerFailure $_; continue } # Unreadable system/other-user processes are not installed-command matches.
        finally { $process.Dispose() }
    })
    if ($unreadable -gt 0) { Write-Verbose "Executable path unavailable for $unreadable process(es); not installed-command matches." }
    if ($running.Count -gt 0) { throw 'Installed command is running.' }
}
function Test-InstallerCommandAccess {
    Test-InstallerCommandRunning
    Invoke-InstallerOperation {
        try {
            $handle = [IO.File]::Open($state.Command, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
            $handle.Dispose()
        } catch {
            if ($_.Exception.GetBaseException().HResult -eq -2147024864) { Test-InstallerCommandRunning }
            throw
        }
    }
}
function Invoke-InstallerOperation([scriptblock]$Operation) {
    while ($true) {
        try {
            & $Operation
            return
        } catch {
            Write-InstallerFailure $_
            $cause = $_.Exception.GetBaseException()
            if (($cause -isnot [IO.IOException] -and $cause -isnot [UnauthorizedAccessException]) -or $cause.HResult -notin @(-2147024864, -2147024891)) { throw }
            if (-not $state.RetryDeadline) { $state.RetryDeadline = [datetime]::UtcNow.AddSeconds(30) }
            $remaining = ($state.RetryDeadline - [datetime]::UtcNow).TotalMilliseconds
            if ($remaining -le 0) { throw }
            Start-Sleep -Milliseconds ([Math]::Min(200, $remaining))
            if ([datetime]::UtcNow -ge $state.RetryDeadline) { throw }
        }
    }
}
function Invoke-InstallerCleanup {
    if (-not $state.Work) { return }
    $state.RetryDeadline = $null
    $errors = @()
    $retained = $state.Private
    $restoreRecords = $true
    if (-not $state.Success) {
        if ($state.PathWritten) {
            try {
                # Reverse only our inserted token from the latest raw value.
                $current = Get-InstallerUserPath
                $token = Join-Path $state.Install 'current'
                $tokens = @(([string]$current.Value).Split(';'))
                if (@($tokens | Where-Object { [string]::Equals($_, $token, [StringComparison]::OrdinalIgnoreCase) }).Count -ne 1) { throw 'PATH rollback ownership is ambiguous.' }
                $value = @($tokens | Where-Object { -not [string]::Equals($_, $token, [StringComparison]::OrdinalIgnoreCase) }) -join ';'
                if ($state.PathOriginallyAbsent -and $value -ceq '') { $value = $null }
                Invoke-InstallerPathWrite $value $current.Kind
                # A PATH-only completion has no record backups: drop only the path.record it published.
                $published = Join-Path $state.Private 'path.record'
                if ($state.PathRecordPublished -and [IO.File]::Exists($published)) { Invoke-InstallerOperation { [IO.File]::Delete($published) } }
            } catch { Write-InstallerFailure $_; $errors += $_ }
        }
        if ($state.Activated -and [IO.Directory]::Exists((Join-Path $state.Install 'current'))) {
            try {
                $state.Staging = Join-Path $state.Private ('removing-' + [guid]::NewGuid().ToString('N'))
                Invoke-InstallerOperation { [IO.Directory]::Move((Join-Path $state.Install 'current'), $state.Staging) }
            } catch { Write-InstallerFailure $_; $errors += $_; $restoreRecords = $false }
        }
        if ($restoreRecords -and $state.Previous -and [IO.Directory]::Exists($state.Previous)) {
            try { Invoke-InstallerOperation { [IO.Directory]::Move($state.Previous, (Join-Path $state.Install 'current')) } } catch { Write-InstallerFailure $_; $errors += $_; $restoreRecords = $false }
        }
        if ($state.RecordsStarted -and $restoreRecords) {
            foreach ($name in @('owner','current','inventory','path.record')) {
                try {
                    $backup = Join-Path $state.Work ('old-' + $name)
                    $destination = Join-Path $state.Private $name
                    if ([IO.File]::Exists($backup)) { Invoke-InstallerRecordReplace $backup $destination }
                    elseif ([IO.File]::Exists($destination)) { Invoke-InstallerOperation { [IO.File]::Delete($destination) } }
                } catch { Write-InstallerFailure $_; $errors += $_ }
            }
        }
    }
    if ($state.Staging -and [IO.Directory]::Exists($state.Staging)) {
        try { Invoke-InstallerOperation { [IO.Directory]::Delete($state.Staging, $true) } } catch { Write-InstallerFailure $_; $errors += $_ }
    }
    if ($errors.Count -eq 0 -and $state.Work -and [IO.Directory]::Exists($state.Work)) {
        try { Invoke-InstallerOperation { [IO.Directory]::Delete($state.Work, $true) } } catch { Write-InstallerFailure $_; $errors += $_ }
    }
    if (-not $state.Success -and -not $state.Owned) {
        foreach ($directory in @($state.Private, $state.Install)) {
            if (($directory -ceq $state.Install -and -not $state.Created) -or -not [IO.Directory]::Exists($directory)) { continue }
            try { if ([IO.Directory]::GetFileSystemEntries($directory).Length -eq 0) { Invoke-InstallerOperation { [IO.Directory]::Delete($directory) } } } catch { Write-InstallerFailure $_; $errors += $_; $retained = $directory }
        }
    }
    if ($errors.Count -gt 0) { 'opencode-mcp: Cleanup failed; retained owned directory: ' + $retained + '.' }
}
function Invoke-InstallerDownload($Name, $Destination) {
    if ($state.Source) {
        if ($Destination) { [IO.File]::Copy((Join-Path $state.Source $Name), $Destination) }
        else { [IO.File]::ReadAllText((Join-Path $state.Source $Name)) }
    } else {
        if ([Net.ServicePointManager]::SecurityProtocol -ne [Net.SecurityProtocolType]::SystemDefault -and ([Net.ServicePointManager]::SecurityProtocol -band [Net.SecurityProtocolType]::Tls12) -eq 0) {
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        }
        $url = 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v' + $state.Version + '/' + $Name
        if ($Destination) { Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $Destination }
        else {
            $content = (Invoke-WebRequest -UseBasicParsing -Uri $url).Content
            if ($content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($content) } else { $content }
        }
    }
}
function Invoke-InstallerInstall {
    $archive = 'opencode-mcp-' + $state.Version + '-' + $state.Rid + '.zip'
    $state.Phase = 'download'
    $checksums = Invoke-InstallerDownload 'SHA256SUMS'
    $entries = @($checksums -split '\r?\n' | Where-Object { $_.EndsWith('  ' + $archive, [StringComparison]::Ordinal) })
    if ($entries.Count -ne 1 -or $entries[0] -cnotmatch ('\A[0-9a-f]{64}  ' + [regex]::Escape($archive) + '\z')) { $state.Refused = $true; throw "opencode-mcp: Invalid checksum entry: $archive." }
    $archiveHash = $entries[0].Substring(0, 64)
    if ($state.Owned -and $state.OldVersion -ceq $state.Version -and $state.OldRid -ceq $state.Rid -and $state.OldArchiveHash -ceq $archiveHash) {
        if ($state.AddPath -and -not $state.PathOwned) {
            $token = Join-Path $state.Install 'current'
            $currentPath = Get-InstallerUserPath
            if (@(([string]$currentPath.Value).Split(';') | Where-Object { $_ -ieq $token }).Count -eq 0) {
                $state.Phase = 'path'
                $state.Work = Join-Path $state.Private ('temporary-' + [guid]::NewGuid().ToString('N'))
                [IO.Directory]::CreateDirectory($state.Work) | Out-Null
                Invoke-InstallerPathAddition
                $pathRecord = Join-Path $state.Work 'path.record'
                $state.PathRecordPublished = $true
                if ([IO.File]::Exists($pathRecord)) { Invoke-InstallerRecordReplace $pathRecord (Join-Path $state.Private 'path.record') }
            }
        }
        $state.Success = $true
        $state.Message = "Already installed $($state.Version) ($($state.Rid)): $($state.Command)"
        $state.PathMessage = if ($state.PathChanged) { 'PATH updated for future login sessions.' } else { 'PATH unchanged.' }
        return
    }
    $state.Phase = 'staging'
    $state.Work = Join-Path $state.Private ('temporary-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($state.Work) | Out-Null
    foreach ($name in @('owner','current','inventory','path.record')) {
        $record = Join-Path $state.Private $name
        if ([IO.File]::Exists($record)) { [IO.File]::Copy($record, (Join-Path $state.Work ('old-' + $name))) }
    }
    $state.Phase = 'download'
    Invoke-InstallerDownload $archive (Join-Path $state.Work $archive)
    if ((Get-InstallerHash (Join-Path $state.Work $archive)) -cne $archiveHash) { $state.Refused = $true; throw "opencode-mcp: SHA-256 mismatch: $archive." }
    $state.Phase = 'staging'
    $staging = Join-Path $state.Private ('staging-' + [guid]::NewGuid().ToString('N'))
    $state.Staging = $staging
    # Windows PowerShell's Expand-Archive hides the cause when an archive with folders is damaged.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $state.Work $archive), $staging)
    if (-not [IO.File]::Exists((Join-Path $staging 'opencode-mcp.exe'))) { throw 'Native command is absent.' }
    $inventory = @(Get-InstallerInventory $staging)
    if (($inventory -join "`n") -cne (@(Get-InstallerInventory $staging) -join "`n")) { throw 'Staged inventory changed.' }
    $same = $state.Owned -and $state.OldVersion -ceq $state.Version -and $state.OldRid -ceq $state.Rid
    if ($same -and ($inventory -join "`n") -cne (@(Get-InstallerRecord 'inventory') -join "`n")) { $state.Refused = $true; throw 'opencode-mcp: Installed files differ from the ownership record: inventory.' }
    $state.Phase = 'activation'
    if ($state.Owned) { Test-InstallerCommandAccess }
    if (-not $same) {
        $current = Join-Path $state.Install 'current'
        if ($state.Owned) {
            $previous = Join-Path $state.Private ('previous-' + [guid]::NewGuid().ToString('N'))
            $state.Previous = $previous
            Invoke-InstallerOperation { [IO.Directory]::Move($current, $previous) }
        }
        $state.Activated = $true
        Invoke-InstallerOperation { [IO.Directory]::Move($staging, $current) }
        $state.Staging = $null
    }
    $encoding = New-Object Text.UTF8Encoding $false
    $created = if ($state.Created) { '1' } else { '0' }
    [IO.File]::WriteAllLines((Join-Path $state.Work 'owner'), @('opencode-mcp', $state.Install, $created), $encoding)
    [IO.File]::WriteAllLines((Join-Path $state.Work 'current'), @($state.Version, $state.Rid, $archiveHash), $encoding)
    [IO.File]::WriteAllLines((Join-Path $state.Work 'inventory'), $inventory, $encoding)
    $state.RecordsStarted = $true
    foreach ($name in @('owner','current','inventory')) {
        $source = Join-Path $state.Work $name
        if ([IO.File]::Exists($source)) { Invoke-InstallerRecordReplace $source (Join-Path $state.Private $name) }
    }
    $state.Phase = 'path'
    Invoke-InstallerPathAddition
    $pathRecord = Join-Path $state.Work 'path.record'
    if ([IO.File]::Exists($pathRecord)) { Invoke-InstallerRecordReplace $pathRecord (Join-Path $state.Private 'path.record') }
    $state.Success = $true
    $state.Phase = 'cleanup'
    if ($state.Previous) { $state.Retained = $state.Private; Invoke-InstallerOperation { [IO.Directory]::Delete($state.Previous, $true) }; $state.Previous = $null }
    $state.Message = "Installed $($state.Version) ($($state.Rid)): $($state.Command)"
    $state.PathMessage = if ($state.PathChanged) { 'PATH updated for future login sessions.' } else { 'PATH unchanged.' }
}
function Invoke-InstallerRecordRemoval {
    foreach ($name in @('path.record','inventory','current','owner')) { Invoke-InstallerOperation { [IO.File]::Delete((Join-Path $state.Private $name)) } }
}
function Invoke-InstallerUninstall {
    if (-not $state.Owned) { $state.Message = "No owned installation: $($state.Install)"; $state.Success = $true; return }
    $state.Phase = 'uninstall'
    $current = Join-Path $state.Install 'current'
    $removing = Join-Path $state.Private ('removing-' + [guid]::NewGuid().ToString('N'))
    Test-InstallerCommandAccess
    Invoke-InstallerOperation { [IO.Directory]::Move($current, $removing) }
    $state.Phase = 'path'
    try { Invoke-InstallerPathRemoval }
    catch {
        Write-InstallerFailure $_
        $state.Refused = $false
        try { Invoke-InstallerOperation { [IO.Directory]::Move($removing, $current) } }
        catch { Write-InstallerFailure $_; $state.Removing = $removing }
        throw
    }
    $state.Success = $true
    $state.Phase = 'cleanup'
    $state.Retained = $state.Private
    Invoke-InstallerOperation { [IO.Directory]::Delete($removing, $true) }
    Invoke-InstallerRecordRemoval
    $state.Retained = $state.Private
    if ([IO.Directory]::GetFileSystemEntries($state.Private).Length -eq 0) { Invoke-InstallerOperation { [IO.Directory]::Delete($state.Private) } }
    $state.Retained = $state.Install
    if ($state.Created -and [IO.Directory]::GetFileSystemEntries($state.Install).Length -eq 0) { Invoke-InstallerOperation { [IO.Directory]::Delete($state.Install) } }
    $state.Success = $true
    $state.Message = "Uninstalled opencode-mcp: $($state.Install)"
}
$OpenCodeMcpReleaseVersion = '0.1.0-preview.3'
    $state = @{
        Phase = 'staging'; Success = $false; Owned = $false; Created = $false; Refused = $false
        Activated = $false; RecordsStarted = $false; Previous = $null; Work = $null; Staging = $null
        PathWritten = $false; PathChanged = $false; PathOwned = $false; Private = $null; Install = $null
    }
    $failure = $null; $code = 0; $cleanup = @()
    try {
        if ($Options.ContainsKey('Uninstall') -and $Options.Uninstall -and ($Options.ContainsKey('Version') -or $Options.ContainsKey('AssetDir') -or $Options.ContainsKey('AddToPath'))) { $state.Refused = $true; throw 'opencode-mcp: Uninstall accepts only the installation directory.' }
        $state.Version = if ($Options.ContainsKey('Version')) { $Options.Version } else { $OpenCodeMcpReleaseVersion }
        if (-not (Test-InstallerVersion $state.Version)) { $state.Refused = $true; throw 'opencode-mcp: Version must be an exact SemVer 2.0.0 value without a leading v.' }
        if ($env:OS -cne 'Windows_NT') { $state.Refused = $true; throw "opencode-mcp: Unsupported platform: $([Environment]::OSVersion.Platform)/$env:PROCESSOR_ARCHITECTURE." }
        if (-not [Environment]::Is64BitProcess) { $state.Refused = $true; throw 'opencode-mcp: A 64-bit operating system and shell process are required.' }
        $architecture = (Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment' -Name PROCESSOR_ARCHITECTURE).PROCESSOR_ARCHITECTURE
        switch ($architecture) {
            'AMD64' { $state.Rid = 'win-x64' }
            'ARM64' { $state.Rid = 'win-arm64' }
            default { $state.Refused = $true; throw "opencode-mcp: Unsupported platform: Windows/$architecture." }
        }
        if (-not $Options.Uninstall) {
            if (-not (Get-Command Get-FileHash -ErrorAction SilentlyContinue)) { $state.Refused = $true; throw 'opencode-mcp: Required command is unavailable: Get-FileHash.' }
            if (-not $Options.ContainsKey('AssetDir') -and -not (Get-Command Invoke-WebRequest -ErrorAction SilentlyContinue)) { $state.Refused = $true; throw 'opencode-mcp: Required command is unavailable: Invoke-WebRequest.' }
        }
        $directory = if ($Options.ContainsKey('InstallDir')) { $Options.InstallDir } else { Join-Path $env:LOCALAPPDATA 'Programs/opencode-mcp' }
        $state.Install = Get-InstallerPath $directory '-InstallDir'
        $state.Private = Join-Path $state.Install '.opencode-mcp'
        $state.Command = Join-Path $state.Install 'current/opencode-mcp.exe'
        $state.AddPath = $Options.ContainsKey('AddToPath') -and $Options.AddToPath
        $state.Source = if ($Options.ContainsKey('AssetDir')) { Get-InstallerPath $Options.AssetDir '-AssetDir' } else { $null }
        if ($state.AddPath -and $state.Install.Contains(';')) { $state.Refused = $true; throw 'opencode-mcp: PATH ownership is ambiguous: user-Path.' }
        if (Test-Path -LiteralPath $state.Install) {
            $item = Get-Item -LiteralPath $state.Install -Force
            if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($state.Install)." }
            $state.Install = Get-InstallerPath $item.FullName '-InstallDir'
            $state.Private = Join-Path $state.Install '.opencode-mcp'
            $state.Command = Join-Path $state.Install 'current/opencode-mcp.exe'
        }
        $state.Created = -not [IO.Directory]::Exists($state.Install)
        Get-InstallerOwnership
        if ($Options.Uninstall) { Invoke-InstallerUninstall }
        else {
            if (-not $state.Owned -and (Test-Path -LiteralPath (Join-Path $state.Install 'current'))) { $state.Refused = $true; throw "opencode-mcp: Install collision: $(Join-Path $state.Install 'current')." }
            $resolved = @(Get-Command opencode-mcp -All -ErrorAction SilentlyContinue)
            foreach ($command in $resolved) {
                if (-not $state.Owned -or $command.Source -ine $state.Command) { $state.Refused = $true; throw "opencode-mcp: Install collision: $($command.Source)." }
            }
            Invoke-InstallerInstall
        }
    } catch {
        Write-InstallerFailure $_
        if ($state.Refused) { $code = 2; $failure = $_.Exception.Message }
        elseif ($state.Success -and $state.Phase -eq 'cleanup') { $code = 1; $failure = 'opencode-mcp: Cleanup failed; retained owned directory: ' + $state.Retained + '.' }
        else { $code = 1; $failure = 'opencode-mcp: Installation failed during ' + $state.Phase + '.' }
    } finally {
        if ($state.Success -and -not $failure -and $state.Previous -and [IO.Directory]::Exists($state.Previous)) {
            $cleanup += 'opencode-mcp: Cleanup failed; retained owned directory: ' + $state.Private + '.'
        }
        if ($state.Private) { $cleanup += @(Invoke-InstallerCleanup) }
        if ($state.Removing) { $cleanup += 'opencode-mcp: Cleanup failed; retained owned directory: ' + $state.Private + '.' }
    }
    if ($cleanup.Count -gt 0 -and $code -eq 0) { $code = 1 }
    if ($code -ne 0) {
        $messages = @()
        if ($failure) { $messages += $failure }
        $messages += $cleanup
        if ($FileInvocation) { foreach ($message in $messages) { [Console]::Error.WriteLine($message) }; exit $code }
        try { throw ($messages -join "`n") } catch { Write-InstallerFailure $_; throw }
    }
    Write-InstallerMessage $state.Message
    if ($state.PathMessage) { Write-InstallerMessage $state.PathMessage }
    if ($FileInvocation) { exit 0 }
}
$OpenCodeMcpInstallerEntry = {
    param([object[]]$Arguments)
    # On 5.1 and 7, @args turns -Switch:$value into a positional value under PositionalBinding = $false.
    # A top-level param would bind into the caller's scope under iex, so forward named metadata via the AST.
    # Argument values stay array references, never executable text; the native binder owns validation.
    $command = ([scriptblock]::Create('Invoke-OpenCodeMcpInstaller')).Ast.EndBlock.Statements[0].PipelineElements[0]
    $extent = $command.Extent
    $elements = New-Object 'Collections.Generic.List[Management.Automation.Language.CommandElementAst]'
    $elements.Add($command.CommandElements[0].Copy())
    for ($i = 0; $i -lt $Arguments.Count; $i++) {
        $name = if ($null -ne $Arguments[$i]) { $Arguments[$i].PSObject.Properties['<CommandParameterName>'] }
        $attached = $name -and ([string]$Arguments[$i]).EndsWith(':')
        if ($attached) { $i++ }
        $value = $null
        if (-not $name -or $attached) {
            $value = [Management.Automation.Language.IndexExpressionAst]::new($extent, [Management.Automation.Language.VariableExpressionAst]::new($extent, 'Arguments', $false), [Management.Automation.Language.ConstantExpressionAst]::new($extent, $i))
        }
        if ($name) { $elements.Add([Management.Automation.Language.CommandParameterAst]::new($extent, $name.Value, $value, $extent)) }
        else { $elements.Add($value) }
    }
    $command = [Management.Automation.Language.CommandAst]::new($extent, $elements, [Management.Automation.Language.TokenKind]::Unknown, $null)
    $pipeline = [Management.Automation.Language.PipelineAst]::new($extent, $command)
    $body = [Management.Automation.Language.StatementBlockAst]::new($extent, [Management.Automation.Language.StatementAst[]]@($pipeline), $null)
    & ([Management.Automation.Language.ScriptBlockAst]::new($extent, $null, $body, $false).GetScriptBlock())
}
& $OpenCodeMcpInstallerEntry $args
