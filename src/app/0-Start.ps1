<#
.SYNOPSIS
  DICOM Migrator #VERSION# - scan, correct, sort and send DICOM files to a PACS.
.DESCRIPTION
  This one file is the whole program. Right-click it and choose "Run with PowerShell", or run
    powershell -ExecutionPolicy Bypass -File .\DICOM-Migrator.ps1
  It works as an ordinary user in the Windows PowerShell 5.1 that is part of Windows. Nothing has to be installed.
  Settings, log and status are kept in %LOCALAPPDATA%\DICOM-Migrator.
.PARAMETER Settings
  A settings file on a disk or in a shared folder, or its https address. It is read at this start. The same can be chosen for every start under Settings, Program.
#>
[CmdletBinding()]
param([switch]$Child, [string]$DataDir = '', [string]$Settings = '', [switch]$Test, [switch]$Wait, [switch]$FromWindows, [switch]$FromCrash, [int]$WatchFor = 0)   # FromWindows: started by Windows. FromCrash: after a crash. WatchFor: waits for that process to end
$ErrorActionPreference = 'Stop'
$AppVersion = '#VERSION#'
$ScriptPath = $PSCommandPath
# ---- SETTINGS AS CODE. The text from Settings, Back up settings, takes the place of the next line. It is used on a computer that has no settings yet
$Preset = ''
# A locked down PowerShell cannot show a message box, so the text is shown in a console window
if ("$($ExecutionContext.SessionState.LanguageMode)" -ne 'FullLanguage') {
    $t = 'PowerShell is locked down on this computer (Constrained Language Mode), so DICOM Migrator cannot run. Ask IT to allow the file DICOM-Migrator.ps1.'
    Write-Host $t -ForegroundColor Yellow; if (-not $Test) { Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList "/c title DICOM Migrator & echo $t & echo. & pause" }; exit 1
}
function Stop-WithMessage([string]$Text) { if ($Test) { throw $Text }; Add-Type -AssemblyName PresentationFramework; [void][Windows.MessageBox]::Show($Text, 'DICOM Migrator', 'OK', 'Error'); exit 1 }
if (-not $ScriptPath) { Stop-WithMessage 'Save DICOM-Migrator.ps1 to a folder first, then right-click it and choose Run with PowerShell.' }
if ($DataDir) { $DataDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDir) } else { $DataDir = [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'DICOM-Migrator') }
try { [void][IO.Directory]::CreateDirectory($DataDir) } catch { Stop-WithMessage "The settings folder cannot be used.`n`n$DataDir`n$($_.Exception.InnerException.Message)`n`nCheck that your account may write there and that the disk is not full." }
# Where the settings come from in this run. The program starts itself again, from another folder, so a path is made whole here
$SharedArg = $Settings.Replace('"', '').Trim(); if ($SharedArg -and $SharedArg -notmatch '^[A-Za-z][A-Za-z0-9+.-]+://') { try { $SharedArg = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SharedArg) } catch { } }

# ---------------------------------------------------------------- settings
$cfg = @{
    servers = @(); aelist = @(); originals = ''; export = ''; logdir = ''; logkeep = 0; upd = ''; updauto = $false; shared = ''
    hours = $false; hourFrom = '18:00'; hourTo = '06:00'; hourWeek = $true
    mode = ''; dicom = ''; win = ''; max = $false; work = ''; theme = 0; files = 0; conn = 0; low = $false; ps7 = $false; full = $false; one = $false
    ae = 'MIGRATOR'; rae = ''; tls = $false; thumb = ''; timeout = 60; retries = 3; share = 0; nodes = @(); links = @(); aes = @(); off = @(); clinicTag = $true; nameOff = @(); anon = @('name', 'id', 'birth', 'owner', 'vet', 'acc', 'note', 'private', 'clinic'); anonKey = $false; verTags = $false; menu = @('Files', 'Pacs')
    copies = ''; sorted = ''; unpacked = ''; moved = ''; repaired = ''; rpend = '.dcm'; pictures = ''; pics = ''; levels = @('Clinic', 'Study date', 'Patient ID'); sortname = 'sop'; sorts = @(); sortdate = 0; sortsame = 0; target = 'pacs'; pacs = ''; rlDay = ''; known = @(); team = ''; teamdir = ''; teamsend = $true; teamat = @(); teamjob = 0; clDay = ''; auto = @(); crash = $false
    sqlon = $false; sqlkind = 1; sqlfile = ''; sqltags = $false; sqlsrv = ''; sqldb = 'DicomMigrator'; sqlauth = 0; sqluser = ''; sqlenc = $true; sqltrust = $false
    like = 1; likeRings = $true; likeShort = $true; likeTypos = $true; oneName = 'All files'; clueCols = @('Date', 'Address', 'Station', 'Device', 'Serial', 'Vet', 'Folder')
}
$CfgFile = [IO.Path]::Combine($DataDir, 'settings.json'); $cfgNote = ''; $cfgNew = @{}; foreach ($k in $cfg.Keys) { $cfgNew[$k] = $cfg[$k] }
# One value that is wrong does not stop the others
function Set-Value([string]$k, $v) { try { if ($cfg[$k] -is [array]) { $cfg[$k] = @($v) } elseif ($cfg[$k] -is [int]) { $cfg[$k] = [int]$v } elseif ($cfg[$k] -is [bool]) { $cfg[$k] = [bool]$v } else { $cfg[$k] = "$v" } } catch { } }
function Limit-Config {
    foreach ($r in @('theme', 0, 2), @('share', 0, 3), @('files', 0, 128), @('conn', 0, 64), @('timeout', 5, 600), @('retries', 0, 20), @('sortdate', 0, 1), @('sortsame', 0, 2), @('sqlauth', 0, 1)) { $cfg[$r[0]] = [Math]::Max($r[1], [Math]::Min($r[2], $cfg[$r[0]])) }
    if ('read', 'hybrid', 'open' -notcontains $cfg.mode) { $cfg.mode = '' }; if (0, 1, 3, 12 -notcontains $cfg.logkeep) { $cfg.logkeep = 0 }; $cfg.levels = @($cfg.levels | Where-Object { "$_" } | ForEach-Object { "$_" }); $cfg.sorts = @($cfg.sorts | Where-Object { "$_".Split("`t").Count -eq 3 } | ForEach-Object { "$_" })
}
function Import-Config([string]$File, [string]$Text = '') {
    if ($File) { $Text = [IO.File]::ReadAllText($File) }; $o = $Text | ConvertFrom-Json; if ($null -eq $o -or $o -isnot [Management.Automation.PSCustomObject]) { throw 'The file has no settings.' }
    foreach ($k in @($cfg.Keys)) { if ($o.PSObject.Properties[$k] -and $null -ne $o.$k) { Set-Value $k $o.$k } }; Limit-Config
}
$presetUsed = ''
if ([IO.File]::Exists($CfgFile) -or [IO.File]::Exists("$CfgFile.bak")) {
    try { Import-Config $CfgFile } catch {
        # The damaged file is put aside, so it never replaces the good copy
        if (($Child -or $Test) -and [IO.File]::Exists($CfgFile)) { $old = $CfgFile + '.damaged'; try { [IO.File]::Delete($old); [IO.File]::Move($CfgFile, $old) } catch { } }; $cfgNote = 'The settings file was damaged. Choose access and folders again. What has been sent is remembered.'
        # First the copy from the last save, then the newest of the earlier settings that is whole
        $l = @("$CfgFile.bak"); try { $l += @([IO.Directory]::GetFiles([IO.Path]::Combine($DataDir, 'history'), '*.json') | Sort-Object -Descending | Select-Object -First 5) } catch { }
        foreach ($f in $l) { try { Import-Config $f; $cfgNote = 'The settings file was damaged, so the copy before the last change is used. Check the servers and clinics before you send.'; break } catch { } }
    }
}
elseif ($Preset) { try { Import-Config '' $Preset; $presetUsed = "$(($Preset | ConvertFrom-Json).used)"; if ($cfg.mode -eq 'open') { $cfg.mode = 'hybrid' } } catch { $cfgNote = 'The settings in the program file (SETTINGS AS CODE) are damaged and were not used.' } }

# ---------------------------------------------------------------- only one window for the same settings, so nothing is sent twice
$LockFile = [IO.Path]::Combine($DataDir, 'open.lock'); $ShowFile = [IO.Path]::Combine($DataDir, 'show'); $lock = $null
function Lock-Data([int]$Seconds) { for ($i = 0; ; $i++) { try { $script:lock = [IO.File]::Open($LockFile, 'OpenOrCreate', 'ReadWrite', 'None'); return $true } catch { if ($i -ge $Seconds * 5) { return $false } }; Start-Sleep -Milliseconds 200 } }
function Unlock-Data { if ($script:lock) { $script:lock.Dispose(); $script:lock = $null } }

# ---------------------------------------------------------------- the right PowerShell, without a console window
$pwshAt = $null
function Find-Pwsh {
    if ($null -ne $script:pwshAt) { return $script:pwshAt }; $script:pwshAt = ''
    foreach ($p in "$env:ProgramFiles\PowerShell\7\pwsh.exe", "$env:LOCALAPPDATA\Microsoft\WindowsApps\pwsh.exe") { if (Test-Path -LiteralPath $p) { $script:pwshAt = $p; return $p } }
    $c = Get-Command pwsh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1; if ($c) { $script:pwshAt = $c.Source }; $script:pwshAt
}
function New-Start([switch]$Admin, [switch]$Wait, [switch]$Plain, [string]$More = '') {
    # A 32-bit PowerShell runs out of memory with large archives
    $exe = "$env:SystemRoot\$(if ([IntPtr]::Size -eq 4 -and [Environment]::Is64BitOperatingSystem) { 'Sysnative' } else { 'System32' })\WindowsPowerShell\v1.0\powershell.exe"; if ($cfg.ps7 -and -not $Plain) { $p = Find-Pwsh; if ($p) { $exe = $p } }
    $d = $DataDir; if ($d.EndsWith('\')) { $d += '\' }; $i = New-Object Diagnostics.ProcessStartInfo; $i.FileName = $exe; $i.Arguments = '-NoProfile -Sta -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}" -Child -DataDir "{1}"{2}{3}' -f $ScriptPath, $d, $(if ($SharedArg) { ' -Settings "{0}"' -f $(if ($SharedArg.EndsWith('\')) { "$SharedArg\" } else { $SharedArg }) }), "$(if ($Wait) { ' -Wait' })$More"
    $i.UseShellExecute = $true; $i.WindowStyle = 'Hidden'; $i.WorkingDirectory = $env:SystemRoot; if ($Admin) { $i.Verb = 'runas' }; $i
}
# ---------------------------------------------------------------- the process that starts the program again after a crash. It has no window. The program takes the file away when it is closed, so a file that is left means that it was not
if ($WatchFor) {
    # The process number in the file: -1 when there is no file, 0 when it cannot be read just now
    function Read-Left { if (-not @('', '.tmp', '.bak' | Where-Object { [IO.File]::Exists($f + $_) }).Count) { return -1 }; try { [int]([IO.File]::ReadAllText($f) | ConvertFrom-Json).pid } catch { 0 } }
    try { [Diagnostics.Process]::GetProcessById($WatchFor).WaitForExit() } catch { }; Start-Sleep -Milliseconds 1500; $f = [IO.Path]::Combine($DataDir, 'running.json')   # signing out ends this process too
    # Just after a crash the file can be held by another program, or be between its old and its new text. It is read again for a while before the answer is no
    $was = 0; for ($i = 0; $i -lt 50 -and -not $was; $i++) { $was = Read-Left; if (-not $was) { Start-Sleep -Milliseconds 200 } }; if ($was -ne $WatchFor) { exit }
    $c = [IO.Path]::Combine($DataDir, 'crashes.txt'); $now = [DateTime]::UtcNow; $l = @(try { [IO.File]::ReadAllLines($c) } catch { }) + $now.ToString('o'); $l = @($l | Where-Object { $d = [DateTime]::MinValue; [DateTime]::TryParse($_, [Globalization.CultureInfo]::InvariantCulture, 'RoundtripKind', [ref]$d) -and $d -le $now -and ($now - $d).TotalHours -lt 24 }); $ten = @($l | Where-Object { ($now - [DateTime]::Parse($_, [Globalization.CultureInfo]::InvariantCulture, 'RoundtripKind')).TotalMinutes -lt 10 }).Count; $ok = $false; for ($i = 0; $i -lt 50 -and -not $ok; $i++) { try { [IO.File]::WriteAllLines($c, [string[]]$l); $ok = $true } catch { Start-Sleep -Milliseconds 200 } }; if (-not $ok) { exit }
    if ($ten -ge 3 -or $l.Count -ge 6) {   # quickly, or slowly but again and again
        $g = if ($cfg.logdir -and [IO.Directory]::Exists($cfg.logdir)) { $cfg.logdir } else { [IO.Path]::Combine($DataDir, 'log') }; $t = ''; try { $x = @([IO.Directory]::GetFiles($g, '*.log') | Sort-Object { [IO.File]::GetLastWriteTimeUtc($_) })[-1]; $s = New-Object IO.StreamReader([IO.File]::Open($x, 'Open', 'Read', 'ReadWrite, Delete')); $t = @($s.ReadToEnd().TrimEnd() -split "`r?`n" | Select-Object -Last 4 | ForEach-Object { if ($_.Length -gt 220) { $_.Substring(0, 220) + '...' } else { $_ } }) -join "`n"; $s.Dispose() } catch { }
        try { [IO.File]::Delete($c) } catch { }; Stop-WithMessage "DICOM Migrator has ended by itself $(if ($ten -ge 3) { "$ten times in 10 minutes" } else { "$($l.Count) times in a day" }), so it is not started again now. What it had saved is still there. Open it yourself to go on.`n`nThe last lines of the log in ${g}:`n`n$t"
    }
    # Somebody can be faster and open it first. That copy takes the file away, also when it is closed again soon, so the file is asked every time and not only the lock
    for ($i = 0; $i -lt 50; $i++) { $mine = Lock-Data 0; $was = Read-Left; if ($was -and $was -ne $WatchFor) { exit }; if ($mine) { Unlock-Data; [void][Diagnostics.Process]::Start((New-Start -More ' -FromCrash')); exit }; Start-Sleep -Milliseconds 200 }; exit
}
if (-not $Child -and -not $Test) {
    if (Lock-Data 0) { Unlock-Data } elseif ($FromWindows) { exit } else {   # it is already open: bring that window to the front
        try { [IO.File]::WriteAllText($ShowFile, '') } catch { }; for ($i = 0; $i -lt 20 -and [IO.File]::Exists($ShowFile); $i++) { Start-Sleep -Milliseconds 200 }
        if ([IO.File]::Exists($ShowFile)) { try { [IO.File]::Delete($ShowFile) } catch { }; Stop-WithMessage 'DICOM Migrator is already open. If you cannot see its window, end PowerShell in Task Manager and start again.' }; exit
    }
    $p = [Diagnostics.Process]::Start((New-Start -More $(if ($FromWindows) { ' -FromWindows' })))
    # A company policy can stop the second start without a word
    if ('Undefined', 'Bypass', 'Unrestricted' -notcontains "$(Get-ExecutionPolicy -Scope MachinePolicy)" -or $cfg.ps7) { if ($p -and $p.WaitForExit(3000) -and $p.ExitCode) { if ($cfg.ps7) { $cfg.ps7 = $false; $p = [Diagnostics.Process]::Start((New-Start -Plain)) } else { Stop-WithMessage 'A company policy stops DICOM-Migrator.ps1 from running. Ask IT to allow it.' } } }
    exit
}
if (-not (Lock-Data $(if ($Wait) { 20 } else { 2 }))) { if ($FromWindows -or $FromCrash) { exit }; Stop-WithMessage "DICOM Migrator is already open, or your account may not write in $DataDir." }
try { [IO.File]::Delete($ShowFile) } catch { }

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

# ---------------------------------------------------------------- the engine. Compiled once by the compiler in Windows, then kept
$EngineSource = @'
#ENGINE#
'@
# .NET does not load a program file from a share. Then it is loaded from a copy on this computer
function Use-Engine([string]$File) { try { [Reflection.Assembly]::LoadFrom($File) } catch { $c = [IO.Path]::Combine([IO.Path]::GetTempPath(), "dm-$([Guid]::NewGuid().ToString('N')).dll"); [IO.File]::Copy($File, $c); [Reflection.Assembly]::LoadFrom($c) } }
function Import-Engine {
    $sha = [Security.Cryptography.SHA256]::Create(); $h = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($EngineSource))) -replace '-').Substring(0, 16)
    $v = $PSVersionTable.PSVersion.Major; $dir = [IO.Path]::Combine($DataDir, 'engine'); $dll = [IO.Path]::Combine($dir, "dm-$h-$v.dll")
    if ([IO.File]::Exists($dll)) { try { $a = Use-Engine $dll; [void]$a.GetTypes(); return } catch { try { [IO.File]::Delete($dll) } catch { } } }
    [void][IO.Directory]::CreateDirectory($dir); $tmp = [IO.Path]::Combine([IO.Path]::GetTempPath(), "dm-$([Guid]::NewGuid().ToString('N')).dll")
    if ($v -ge 6) { Add-Type -TypeDefinition $EngineSource -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue -OutputAssembly $tmp -OutputType Library }
    else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.OutputAssembly = $tmp; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $EngineSource -CompilerParameters $p }
    foreach ($f in [IO.Directory]::GetFiles($dir, "*-$v.dll")) { try { [IO.File]::Delete($f) } catch { } }
    try { [IO.File]::Move($tmp, $dll) } catch { $dll = $tmp }; [void](Use-Engine $dll)
}
try { Import-Engine } catch { Stop-WithMessage ("The program could not start its engine. An antivirus, a full disk or a company policy may have stopped it.`n`n" + $_.Exception.Message) }
[Dm.Desk]::Quiet(); [Dm.Desk]::Smooth()
$IsAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
