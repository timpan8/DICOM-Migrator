# Old days in Handled are deleted only while Auto send runs and the date of the computer can be trusted
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-clean'), [int]$Port = 23250)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"
$note = [Text.Encoding]::ASCII.GetBytes('A handled file')
function Get-Day([int]$Days) { [DateTime]::Today.AddDays($Days).ToString('yyyy-MM-dd') }

function New-Old([string]$Name) {
    $dir = New-Case $Name
    Save-File "$dir\Handled\$(Get-Day -60)\old.dcm" $note
    Save-File "$dir\Handled\$(Get-Day -3)\new.dcm" $note
    $script:set = New-Set $dir
    $set.KeepDays = 30
    $dir
}

# After the lane has run for a while: which files are left
function Get-Left([string]$Dir, [string]$Want) {
    Start-Lane $set
    Until "$Dir runs" { $lane.Mood -eq 'run' }
    $w = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-Names "$Dir\Handled") -ne $Want -and $w.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Milliseconds 50 }
    Start-Sleep -Seconds 2   # a pause: nothing more may be deleted in it
    Get-Names "$Dir\Handled"
    $lane.Dispose()
}

$d = New-Old 'normal'
Is 'normal: the old day is deleted, the new one is kept' (Get-Left $d 'new.dcm') 'new.dcm'

$d = New-Old 'paused'
$script:lane = New-Object Dm.AutoLane $set
$lane.Paused = $true
[void]$lane.Start()
Until 'paused' { $lane.Mood -eq 'pause' }
Start-Sleep -Seconds 2
Is 'paused: nothing is deleted' (Get-Names "$d\Handled") 'new.dcm old.dcm'
$lane.Paused = $false
Until 'not paused: deleted' { (Get-Names "$d\Handled") -eq 'new.dcm' }
$lane.Dispose()

$d = New-Old 'future'
Save-File "$d\Handled\$(Get-Day 400)\later.dcm" $note
Is 'a day that has not come yet: nothing is deleted' (Get-Left $d 'later.dcm new.dcm old.dcm') 'later.dcm new.dcm old.dcm'

# clock.txt: the date the last time, and the first day when old files may be deleted
$d = New-Old 'jump'
[void][IO.Directory]::CreateDirectory("$d\Home")
foreach ($days in -900, 30) {
    [IO.File]::WriteAllText("$d\Home\clock.txt", "$(Get-Day $days) $(Get-Day $days)")
    Is "the date has moved $(-$days) days: nothing is deleted" (Get-Left $d 'new.dcm old.dcm') 'new.dcm old.dcm'
}
Is 'the same day after a jump: still nothing' (Get-Left $d 'new.dcm old.dcm') 'new.dcm old.dcm'
[IO.File]::WriteAllText("$d\Home\clock.txt", 'not a date')
Is 'the date from before cannot be read: nothing is deleted' (Get-Left $d 'new.dcm old.dcm') 'new.dcm old.dcm'
[IO.File]::WriteAllText("$d\Home\clock.txt", "$(Get-Day -1) $(Get-Day 0)")
Is 'the next day: deleted' (Get-Left $d 'new.dcm') 'new.dcm'

Complete-Tests
