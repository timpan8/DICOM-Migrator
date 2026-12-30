# The list of what has been sent may be larger than 2 GB, and may end in the middle of a line. Needs 2.3 GB of free space for a moment
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-seen'), [int]$Port = 23260)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"

$d = New-Case 'large'
Save-File "$d\Inbox\first.dcm" (New-Image '5.1.1')
Start-Lane (New-Set $d)
Until 'first is sent' { (Get-Names "$d\Handled") -eq 'first.dcm' }
$lane.Dispose()

# Empty lines of 40 bytes, and 17 bytes of a line that was cut off
$list = [IO.Directory]::GetFiles("$d\Home", 'seen-*.dat')[0]
$file = [IO.File]::Open($list, 'Open', 'Write')
$file.SetLength(2200000017)
$file.Dispose()

Save-File "$d\Inbox\other.dcm" (New-Image '5.1.1' 'Bella')
Save-File "$d\Inbox\second.dcm" (New-Image '5.1.2')
Start-Lane (New-Set $d)
Until 'large: both are done' { $lane.Problems -eq 1 -and $pacs.Images.ContainsKey('5.1.2') }
Is 'large: the first line is known' ((Get-Reasons) -like 'other.dcm: Another image with the same ID but other content was sent*') True
Until 'large: second is moved' { (Get-Names "$d\Handled") -eq 'first.dcm second.dcm' }
$lane.Dispose()

Save-File "$d\Inbox\third.dcm" (New-Image '5.1.2' 'Bella')
Start-Lane (New-Set $d)
Until 'large: a line after it is known too' { $lane.Problems -eq 2 }
Is 'large: sent' $pacs.Got 2
$lane.Dispose()
[IO.File]::Delete($list)

# Another program has the list open: nothing is sent, and it goes on when the list is free
$d = New-Case 'in use'
Save-File "$d\Inbox\first.dcm" (New-Image '5.2.1')
Start-Lane (New-Set $d)
Until 'in use: first is sent' { (Get-Names "$d\Handled") -eq 'first.dcm' }
$lane.Dispose()
$other = [IO.File]::Open([IO.Directory]::GetFiles("$d\Home", 'seen-*.dat')[0], 'Open', 'ReadWrite', 'None')
Save-File "$d\Inbox\second.dcm" (New-Image '5.2.2')
Start-Lane (New-Set $d)
Until 'in use: it says so' { $lane.Mood -eq 'bad' }
Start-Sleep -Seconds 5   # a pause: nothing may be sent in it
Is 'in use: nothing is sent' "$($pacs.Got) $($lane.Mood) $($lane.Status -like 'Object reference*')" '1 bad False'
$other.Dispose()
Until 'free again: sent' { $pacs.Images.ContainsKey('5.2.2') }

Complete-Tests
