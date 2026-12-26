# Tests the install scripts with the archives of one release, as a user runs them. The numbers are the cases of the plan.
param([Parameter(Mandatory)][string]$Assets)
$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -cne 'github-hosted') { throw 'This test changes the PATH of its user. It runs on a GitHub-hosted runner only.' }

$windows = $env:OS -eq 'Windows_NT'
$shell = (Get-Process -Id $PID).Path
$Assets = (Resolve-Path $Assets).Path
$script = Join-Path $Assets $(if ($windows) { 'install.ps1' } else { 'install.sh' })
$suffix = if ($windows) { '.zip' } else { '.tar.gz' }
$system = if ($windows) { 'win' } elseif ($IsMacOS) { 'osx' } elseif ([Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier -like '*musl*') { 'linux-musl' } else { 'linux' }
$machine = if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'arm64' } else { 'x64' }
$archive = @(Get-ChildItem $Assets -Filter "opencode-mcp-*-$system-$machine$suffix")[0]
$version = $archive.Name.Substring(13, $archive.Name.Length - 13 - "-$system-$machine$suffix".Length)
$root = Join-Path $env:RUNNER_TEMP ('install test ' + [guid]::NewGuid().ToString('N'))
$bin = Join-Path $root 'bin'
$command = Join-Path $bin $(if ($windows) { 'current/opencode-mcp.exe' } else { 'opencode-mcp' })
$options = if ($windows) { @{ dir = '-InstallDir'; assets = '-AssetDir'; version = '-Version'; path = '-AddToPath'; remove = '-Uninstall' } }
           else { @{ dir = '--install-dir'; assets = '--asset-dir'; version = '--version'; path = '--add-to-path'; remove = '--uninstall' } }

# On Linux and macOS the whole test has its own home, and the profile stands for the PATH.
# On Windows it is the real PATH of the user: the value in the registry as it is written there, and its type.
function Get-UserPath {
    if (-not $windows) { return @(Get-ChildItem $env:HOME -Force -File | ForEach-Object { $_.Name; [IO.File]::ReadAllText($_.FullName) }) }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
    try { if ($key.GetValueNames() -contains 'Path') { @($key.GetValue('Path', '', 'DoNotExpandEnvironmentNames'), [string]$key.GetValueKind('Path')) } else { @('', 'no value') } }
    finally { $key.Dispose() }
}
function Test-SamePath($Expected = $pathBefore) { (@(Get-UserPath) -join "`0") -ceq ($Expected -join "`0") }
# Only case 12 calls this, to put an entry of the user there and to take exactly that one out again.
function Edit-UserPath([scriptblock]$Change) {
    if (-not $windows) { $file = "$env:HOME/.profile"; [IO.File]::WriteAllText($file, (& $Change ([IO.File]::ReadAllText($file)))); return }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    try {
        Assert ($key.GetValueNames() -contains 'Path') 'The user of this runner has no PATH of their own.'
        $key.SetValue('Path', (& $Change $key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')), $key.GetValueKind('Path'))
    } finally { $key.Dispose() }
}
function Assert($Condition, $Message) { if (-not $Condition) { throw $Message } }

# Runs a command in a new Windows shell. Encoded, because a plain command line loses quotation marks.
function Invoke-Shell([string]$Text) {
    & $shell -NoProfile -ExecutionPolicy Bypass -EncodedCommand ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($Text))) *>&1
}
# Gives the text of the script to a shell, as the commands of the README do, and returns the exit code and all output.
function Invoke-Script([string[]]$Arguments, [string]$Source = $Assets, [string]$Text, [string]$Before) {
    if ($Arguments -notcontains $options.remove) { $Arguments += $options.assets, $Source }
    $Arguments = @($options.dir, $bin) + $Arguments
    $file = $script
    if ($Text) { $file = Join-Path $root 'changed-script'; [IO.File]::WriteAllText($file, $Text) }
    $ErrorActionPreference = 'Continue'
    if ($windows) {
        $words = ($Arguments | ForEach-Object { if ($_ -like '-*') { $_ } else { "'$_'" } }) -join ' '
        $output = Invoke-Shell "$Before; & ([scriptblock]::Create([IO.File]::ReadAllText('$file'))) $words -Verbose"
    } else { $output = Get-Content $file -Raw | sh -s -- @Arguments 2>&1 }
    @{ Code = $LASTEXITCODE; Output = "$output" }
}
function Install([string[]]$Arguments, [string]$Source = $Assets) {
    $result = Invoke-Script $Arguments $Source
    Assert ($result.Code -eq 0) "The installation failed: $($result.Output)"
    $result.Output
}
function Assert-Refused($Result, [string]$Expected) {
    Assert ($Result.Code -ne 0) "Expected a refusal, but got: $($Result.Output)"
    Assert ($Result.Output -match $Expected) "Expected '$Expected' in: $($Result.Output)"
}

# Starts the installed server, asks for its tools, and returns the text of the LICENSE beside it, which marks the version.
$request = '{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"install-test","version":"1"},"io.modelcontextprotocol/clientCapabilities":{}}}}'
function Start-Server {
    $start = New-Object Diagnostics.ProcessStartInfo $command
    $start.UseShellExecute = $false; $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true
    $server = [Diagnostics.Process]::Start($start)
    $server.StandardInput.WriteLine($request); $server.StandardInput.Flush()
    Assert ($server.StandardOutput.ReadLine() -match 'bootstrap_ping') 'The installed server does not answer.'
    $server
}
function Stop-Server($Server) { $Server.StandardInput.Close(); Assert ($Server.WaitForExit(30000)) 'The server does not stop.' }
function Get-Installed {
    Stop-Server (Start-Server)
    $file = Get-Item $command
    $folder = if ($windows) { $file.DirectoryName } else { Split-Path $file.ResolveLinkTarget($true).FullName }
    Get-Content (Join-Path $folder 'LICENSE') -Raw
}

# Makes a release folder with one archive of the given version. The change sees the unpacked files.
function New-Release([string]$Name, [string]$Version, [scriptblock]$Change, [string]$Hash) {
    $folder = Join-Path $root $Name; $files = Join-Path $folder 'files'; [void](New-Item -ItemType Directory $files)
    $target = Join-Path $folder "opencode-mcp-$Version-$system-$machine$suffix"
    if ($windows) { Expand-Archive $archive.FullName $files } else { tar -xzf $archive.FullName -C $files }
    & $Change $files
    if ($windows) { Compress-Archive "$files/*" $target } else { tar -czf $target -C $files . }
    if (-not $Hash) { $Hash = (Get-FileHash $target).Hash.ToLowerInvariant() }
    [IO.File]::WriteAllText((Join-Path $folder 'SHA256SUMS'), "$Hash  $(Split-Path $target -Leaf)`n")
    $folder
}

$pathBefore = $null
try {
    [void](New-Item -ItemType Directory $root)
    if (-not $windows) {
        $env:HOME = Join-Path $root 'home'; $env:SHELL = '/bin/bash'; $env:XDG_DATA_HOME = ''; $env:XDG_BIN_HOME = ''
        [void](New-Item -ItemType Directory $env:HOME); [IO.File]::WriteAllText("$env:HOME/.profile", "export MINE=1`n")
    }
    $pathBefore = @(Get-UserPath)
    $next = "$version.next"
    $second = New-Release 'second' $next { param($files) Add-Content (Join-Path $files 'LICENSE') 'second version' }
    $wrongHash = New-Release 'wrong-hash' $next { } ('0' * 64)
    $damaged = New-Release 'damaged' $next { param($files) Get-ChildItem $files -Filter 'opencode-mcp*' | Remove-Item }

    Write-Host '10. A script that was cut off does nothing'
    $text = [IO.File]::ReadAllText($script).TrimEnd()
    [void](Invoke-Script @() -Text $text.Substring(0, $text.LastIndexOf("`n")))
    Assert (-not (Test-Path $bin)) 'A part of the script installed something.'

    Write-Host '11. An unsupported machine and an unknown option are refused'
    if ($windows) { $result = Invoke-Script @() -Before 'function Get-ItemProperty { @{ PROCESSOR_ARCHITECTURE = "UNKNOWN" } }' }
    else {
        [void](New-Item -ItemType Directory "$root/fake"); [IO.File]::WriteAllText("$root/fake/uname", "#!/bin/sh`necho UNKNOWN`n"); chmod +x "$root/fake/uname"
        $real = $env:PATH; $env:PATH = "$root/fake:$real"; try { $result = Invoke-Script @() } finally { $env:PATH = $real }
    }
    Assert-Refused $result 'Unsupported platform'
    # PowerShell itself reports an unknown option, as an error that sets no exit code by default.
    Assert-Refused (Invoke-Script @('--unknown-option') -Before '$ErrorActionPreference = ''Stop''') 'unknown-option'
    Assert (-not (Test-Path $bin)) 'A refusal wrote something.'

    Write-Host '6. A foreign command is not overwritten'
    [void](New-Item -ItemType Directory (Split-Path $command)); [IO.File]::WriteAllText($command, 'foreign')
    Assert-Refused (Invoke-Script @()) 'Install collision'
    Assert ([IO.File]::ReadAllText($command) -eq 'foreign') 'The foreign command changed.'
    Remove-Item $bin -Recurse

    Write-Host '1 and 9. Install through a pipe, and the command starts'
    Assert ((Install @()) -match "Installed $([regex]::Escape($version)) ") 'The script does not name what it installed.'
    $first = Get-Installed
    Assert (Test-SamePath) 'The PATH changed without a request.'

    Write-Host '2. Install again, and nothing changes'
    Assert ((Install @()) -match 'Already installed') 'A second run did something.'
    Assert ((Get-Installed) -ceq $first) 'A second run changed the server.'

    Write-Host '3 and 8. A wrong checksum and a damaged archive fail, and the old version stays'
    Assert-Refused (Invoke-Script @($options.version, $next) $wrongHash) 'SHA-256 mismatch'
    Assert-Refused (Invoke-Script @($options.version, $next) $damaged) 'Installation failed during staging'
    Assert ((Get-Installed) -ceq $first) 'A failed upgrade changed the server.'

    Write-Host '4. Upgrade: refused on Windows while the server runs, then the second version replaces the first'
    if ($windows) {
        $server = Start-Server
        try {
            Assert-Refused (Invoke-Script @($options.version, $next) $second) 'The installed server is in use'
            Assert-Refused (Invoke-Script @($options.remove)) 'The installed server is in use'
        } finally { Stop-Server $server }
        Assert ((Get-Installed) -ceq $first) 'An upgrade beside a running server changed it.'
    }
    [void](Install @($options.version, $next) $second)
    Assert ((Get-Installed) -match 'second version') 'The upgrade did not install the second version.'
    if (-not $windows) { Assert (@(Get-ChildItem "$env:HOME/.local/share/opencode-mcp/versions").Count -eq 1) 'The first version is still there.' }

    Write-Host '13. After a run that was stopped halfway, the next one installs and removes the rests'
    $own = if ($windows) { "$bin/.opencode-mcp" } else { "$env:HOME/.local/share/opencode-mcp" }
    foreach ($name in 'staging-rest', 'versions/rest') { [void](New-Item -ItemType Directory "$own/$name"); [IO.File]::WriteAllText("$own/$name/file", 'rest') }
    # Windows can hold the file of a program for a moment after its end. Mostly it can still be moved, but once that failed too, and what held it is not known.
    # So the move waits for up to 10 seconds, as the installer does.
    for ($try = 1; ; $try++) {
        try { Move-Item $command (Join-Path $root 'moved-away'); break } catch { if ($try -eq 20) { throw }; Start-Sleep -Milliseconds 500 }
    }
    [void](Install @($options.version, $next) $second)
    Assert ((Get-Installed) -match 'second version') 'The next run did not install the server.'
    Assert (-not (Get-ChildItem $own -Recurse -Force -Filter '*rest*')) 'The rests of the stopped run are still there.'

    if (-not $windows) {
        Write-Host '14. When the PATH cannot be changed, the script says that the server is installed'
        chmod a-w $env:HOME
        try { $result = Invoke-Script @($options.version, $next, $options.path) $second } finally { chmod u+w $env:HOME }
        Assert-Refused $result 'The server is installed, but PATH could not be changed'
        Assert ((Test-SamePath) -and (Get-Installed) -match 'second version') 'The PATH or the server changed.'
    }

    foreach ($when in 'later', 'with the first installation') {
        Write-Host "5. With the PATH option ($when) a new shell finds the command, and the entries of the user stay"
        [void](Install @($options.version, $next, $options.path) $second)
        if ($windows) {
            $new = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
            $found = Invoke-Shell "`$env:PATH = '$new'; (Get-Command opencode-mcp).Source"
            Assert (@(Get-UserPath)[0].Contains($pathBefore[0].TrimEnd(';'))) 'The old entries of the PATH are gone.'
        } else {
            $found = sh -l -c 'command -v opencode-mcp'
            Assert ([IO.File]::ReadAllText("$env:HOME/.profile").StartsWith("export MINE=1`n")) 'The profile of the user changed.'
        }
        Assert ([IO.File]::Exists("$found") -and (Get-Item "$found").FullName -eq (Get-Item $command).FullName) "A new shell finds '$found'."

        Write-Host '7. Uninstall leaves nothing of ours, and everything of the user'
        [IO.File]::WriteAllText((Join-Path $bin 'mine.txt'), 'mine')
        $result = Invoke-Script @($options.remove)
        Assert ($result.Code -eq 0) "The removal failed: $($result.Output)"
        Assert (@(Get-ChildItem $bin -Recurse -Force).Name -join ' ' -eq 'mine.txt') 'Something of ours is left, or a file of the user is gone.'
        Assert (Test-SamePath) 'The removal did not restore the PATH.'
        if (-not $windows) { Assert (-not (Test-Path "$env:HOME/.local/share/opencode-mcp")) 'Our data folder is left.' }
    }

    Write-Host '12. An entry for our folder that the user had already stays'
    $mine = if ($windows) { ';' + (Split-Path $command).Replace('/', '\') } else { "export PATH=`"${bin}:`$PATH`"`n" }
    Edit-UserPath { param($value) $value + $mine }
    $withMine = @(Get-UserPath)
    [void](Install @($options.version, $next, $options.path) $second)
    $result = Invoke-Script @($options.remove)
    Assert ($result.Code -eq 0) "The removal failed: $($result.Output)"
    Assert (Test-SamePath $withMine) 'The entry of the user is gone, doubled or changed.'
    Edit-UserPath { param($value) $value.Replace($mine, '') }
    Write-Host 'All cases passed.'
} catch {
    Write-Host "FAILED: $_"
    throw
} finally {
    # Compared after a failure too. The value is never printed and never repaired.
    if ($null -ne $pathBefore) {
        if (-not (Test-SamePath)) { throw 'The PATH of the user is not what it was before the test.' }
        Write-Host 'The PATH of the user is what it was before.'
    }
}
