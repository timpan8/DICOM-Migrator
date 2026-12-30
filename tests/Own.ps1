# Ports and a work folder that no other test has, whoever started it and in whatever PowerShell. Dot-sourced on the first line after param, before anything uses $Port or $Work:
#   . "$PSScriptRoot\Own.ps1" [-OwnEmpty] [-OwnChild]
# $Port, $RelayPort and $Work of the test are changed if somebody else has them. Ports are given in hundreds: from ..00 to ..99 is for this test only, so also a port where nobody shall answer is taken from there
# -OwnEmpty: the work folder is emptied. If a program that is still closing has a file in it open it is tried again, and then another folder is taken
# -OwnChild: this process was started by a test and gets its port and folder from it. It is believed only if that test has really taken them. It says nothing, because that test may read what it writes
param([switch]$OwnEmpty, [switch]$OwnChild)

# A name in Windows is the lock. It is taken by the one who made it, and Windows removes it when the process ends, also when it is killed. It is not waited for as a mutex, because that belongs to a thread
function Lock-Own([string]$Name) {
    if (-not $global:OwnLocks) { $global:OwnLocks = @{} }
    if ($global:OwnLocks.ContainsKey($Name)) { return $true }
    foreach ($place in 'Global', 'Local') {
        $new = $false
        try { $lock = New-Object Threading.Mutex -ArgumentList $false, "$place\dm-test-$Name", ([ref]$new) }
        catch { if ("$($_.Exception.GetBaseException().GetType().Name)" -eq 'UnauthorizedAccessException' -and $place -eq 'Global') { return $false }; continue }   # made by another user: taken
        if ($new) { $global:OwnLocks[$Name] = $lock; return $true }
        $lock.Dispose(); return $false
    }
    throw "Windows does not let this test take the name $Name"
}
function Unlock-Own([string]$Name) { $global:OwnLocks[$Name].Dispose(); $global:OwnLocks.Remove($Name) }
# A drive letter for subst that nothing uses and no other test gets. There are only ten, so it waits for one, at most ten minutes
function Get-OwnDrive { $w = [Diagnostics.Stopwatch]::StartNew(); while ($true) { foreach ($x in [char[]]'QRSTUVWXYZ') { if ([IO.DriveInfo]::GetDrives().Name -contains "${x}:\") { continue }; if (-not (Lock-Own "drive-$x")) { continue }; if ([IO.DriveInfo]::GetDrives().Name -contains "${x}:\") { Unlock-Own "drive-$x"; continue }; return "$x" }; if ($w.Elapsed.TotalMinutes -gt 10) { throw 'There is no free drive letter for this test' }; Start-Sleep -Milliseconds 200 } }

# Does something listen in the hundred, or has Windows set a port in it aside? Programs that do not ask here are found this way
function Test-OwnPorts([int]$First) {
    foreach ($e in [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()) { if ($e.Port -ge $First -and $e.Port -lt $First + 100) { return $false } }
    foreach ($p in $First..($First + 99)) {
        $s = New-Object Net.Sockets.Socket ([Net.Sockets.AddressFamily]::InterNetwork), ([Net.Sockets.SocketType]::Stream), ([Net.Sockets.ProtocolType]::Tcp)
        try { $s.Bind((New-Object Net.IPEndPoint ([Net.IPAddress]::Loopback), $p)) } catch { return $false } finally { $s.Close() }
    }
    $true
}

function Get-OwnPort([int]$Want) {
    $at = $Want % 100; $first = $Want - $at
    if ($OwnChild -and "$env:DM_OWN_PORTS".Split(' ') -contains "$first") { return $Want }
    # Not above 49152: there Windows gives out ports of its own to every program that asks
    for ($n = 0; $n -lt 290; $n++) {
        $name = "ports-$first"
        if ($global:OwnLocks -and $global:OwnLocks.ContainsKey($name)) { return $first + $at }
        if (Lock-Own $name) {
            if (Test-OwnPorts $first) {
                $env:DM_OWN_PORTS = "$env:DM_OWN_PORTS $first".Trim()
                if ($first + $at -ne $Want -and -not $OwnChild) { Write-Host "     Port $Want is taken by another test or program. This test uses $($first + $at)" }
                return $first + $at
            }
            Unlock-Own $name
        }
        $first += 100; if ($first -gt 49000) { $first = 20000 }
    }
    throw "No free ports for this test, from $Want"
}

# May this folder be emptied? A wrong -Work must never empty the program, the user's folder, Windows, what they lie in, or a drive. In the folder of the program only work* belongs to the tests. This only answers, it touches nothing
function Test-OwnFolder([string]$Dir) {
    $program = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\'); $Dir = $Dir.TrimEnd('\')
    if ($Dir.Length -lt 4) { return $false }
    foreach ($x in $program, $env:USERPROFILE, $env:SystemRoot, [IO.Path]::GetTempPath()) { if ("$x".TrimEnd('\') + '\' -like "$([Management.Automation.WildcardPattern]::Escape($Dir))\*") { return $false } }
    -not "$Dir\".StartsWith("$program\", 'OrdinalIgnoreCase') -or $Dir.Substring($program.Length) -like '\work*'
}

function Clear-OwnFolder([string]$Dir) {
    if (-not (Test-OwnFolder $Dir)) { throw "The work folder $Dir would be emptied. Choose a folder outside the program" }
    for ($i = 0; $i -lt 40; $i++) {
        if (-not [IO.Directory]::Exists($Dir)) { return $true }
        try { [IO.Directory]::Delete("\\?\$Dir", $true) } catch { Start-Sleep -Milliseconds 250 }
    }
    -not [IO.Directory]::Exists($Dir)
}

function Get-OwnFolder([string]$Want) {
    $full = [IO.Path]::GetFullPath($Want).TrimEnd('\')
    if ($OwnChild) { foreach ($x in "$env:DM_OWN_WORK".Split('|')) { if ($x -and "$full\".StartsWith("$x\", 'OrdinalIgnoreCase')) { return $full } } }
    for ($n = 1; $n -lt 200; $n++) {
        $dir = if ($n -eq 1) { $full } else { "$full-$n" }
        $sha = [Security.Cryptography.SHA256]::Create(); $hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::Unicode.GetBytes($dir.ToUpperInvariant()))).Replace('-', ''); $sha.Dispose()
        if (-not (Lock-Own "folder-$hash")) { continue }
        if ($OwnEmpty -and -not (Clear-OwnFolder $dir)) { Write-Host "     $dir cannot be emptied"; continue }
        $env:DM_OWN_WORK = "$env:DM_OWN_WORK|$dir".Trim('|')
        if ($n -gt 1 -and -not $OwnChild) { Write-Host "     $full is taken by another test. This test uses $dir" }
        return $dir
    }
    throw "No work folder for this test, from $Want"
}

# The names of the test, if it has them
if (Get-Variable Port -Scope 0 -ErrorAction SilentlyContinue) { $Port = Get-OwnPort $Port }
if (Get-Variable RelayPort -Scope 0 -ErrorAction SilentlyContinue) { $RelayPort = Get-OwnPort $RelayPort }
if (Get-Variable Work -Scope 0 -ErrorAction SilentlyContinue) { $Work = Get-OwnFolder $Work }
