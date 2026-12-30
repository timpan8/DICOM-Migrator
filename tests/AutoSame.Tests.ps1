# The PACS says that it already has an image with this ID (0111). The image is fetched and compared: only the same content is handled, everything else is a problem
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-same'), [int]$Port = 23230)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"
$store = New-Object Dm.ArchivePacs ($Port + 1)    # where images are fetched from
$store.Me = 'ARCHIVE'
$store.Knows = 'SENDER'
$hooks::Ask = $Port + 1
$there = 'The PACS already has an image with this ID, and '

# Puts an image in the PACS before the test
function Set-Stored([string]$Dir, [string]$Id, [byte[]]$Bytes) {
    Save-File "$Dir\Stored\$Id\image.dcm" $Bytes
    $store.Add("$Dir\Stored\$Id")
    $pacs.Images[$Id] = 'stored'
    $pacs.KeepOld = $true
}

# The same content. An image with sequences that the PACS writes in another plain form cannot be compared, so it is a problem
$d = New-Case 'same'
$image = New-Image '3.1.1'
Set-Stored $d '3.1.1' $image
Set-Stored $d '3.1.2' (New-Image '3.1.2' 'Max' 'implicit')
Save-File "$d\Inbox\same.dcm" $image
Save-File "$d\Inbox\form.dcm" (New-Image '3.1.2')
Save-File "$d\Inbox\new.dcm" (New-Image '3.1.3')
$before = Get-All $d
Start-Lane (New-Set $d)
Until 'same' { (Get-Names "$d\Handled") -eq 'new.dcm same.dcm' -and $lane.Problems -eq 1 }
Is 'same: another form' ((Get-Reasons) -like "form.dcm: ${there}it cannot be compared, because the PACS has it in another form*") True
Is 'same: the row says it' @($lane.Latest(9) | Where-Object { $_.What -eq 'Already in the PACS' }).Count 1
Is 'same: it was fetched' ($store.Gets -gt 0) True
Is 'same: nothing lost' (Get-All $d) $before
$lane.Dispose()

# Other content: another patient, and one single pixel
$d = New-Case 'other'
$image = New-Image '3.2.2'
$pixel = [byte[]]$image.Clone()
$pixel[$pixel.Length - 5] = $pixel[$pixel.Length - 5] -bxor 1
Set-Stored $d '3.2.1' (New-Image '3.2.1' 'Bella')
Set-Stored $d '3.2.2' $pixel
Save-File "$d\Inbox\patient.dcm" (New-Image '3.2.1')
Save-File "$d\Inbox\pixel.dcm" $image
$before = Get-All $d
Start-Lane (New-Set $d)
Until 'other' { $lane.Problems -eq 2 }
Is 'other: not handled' (Get-Names "$d\Handled") ''
Is 'other: in Problems' (Get-Names "$d\Problems") 'patient.dcm pixel.dcm'
Is 'other: patient' ((Get-Reasons) -like "*patient.dcm: ${there}its content is different*") True
Is 'other: pixel' ((Get-Reasons) -like "*pixel.dcm: ${there}its content is different: the image itself*") True
Is 'other: nothing lost' (Get-All $d) $before
$lane.Dispose()

# In the PACS, but it cannot be fetched
$d = New-Case 'gone'
$pacs.Images['3.3.1'] = 'stored'
$pacs.KeepOld = $true
Save-File "$d\Inbox\gone.dcm" (New-Image '3.3.1')
Start-Lane (New-Set $d)
Until 'gone' { $lane.Problems -eq 1 }
Is 'gone: a problem with the reason' ((Get-Reasons) -like "gone.dcm: ${there}it could not be fetched to compare*") True
Is 'gone: not handled' (Get-Names "$d\Handled") ''
$lane.Dispose()

# The PACS does not answer when images are fetched. It is asked again, but the image is not sent again
$d = New-Case 'away'
Set-Stored $d '3.4.1' (New-Image '3.4.1')
Set-Stored $d '3.4.2' (New-Image '3.4.2')
$store.On = $false
Save-File "$d\Inbox\late.dcm" (New-Image '3.4.1')
Start-Lane (New-Set $d)
Until 'away: sent' { $pacs.Got -ge 1 }
Start-Sleep -Milliseconds 1200
$store.On = $true
Until 'away: it answers again' { (Get-Names "$d\Handled") -eq 'late.dcm' }
Is 'away, then back: sent once' $pacs.Got 1
$store.On = $false
Save-File "$d\Inbox\never.dcm" (New-Image '3.4.2')
Until 'away: gives up' { $lane.Problems -eq 1 }
Is 'away for long: sent once' $pacs.Got 2
Is 'away for long: the reason' ((Get-Reasons) -like "never.dcm: ${there}it could not be fetched to compare*") True
$store.On = $true
[void]$lane.Again($null, $false)
Until 'away: try again' { (Get-Names "$d\Handled") -eq 'late.dcm never.dcm' }
$lane.Dispose()

# The connection breaks when the image is saved but not confirmed. The next time the PACS says that it has the image
$d = New-Case 'broken'
$image = New-Image '3.5.1'
Set-Stored $d '3.5.1' $image
Set-Stored $d '3.5.2' (New-Image '3.5.2' 'Bella')
[void]$pacs.Images.Clear()
$pacs.Mute = 2
$pacs.MuteSaves = $true
Save-File "$d\Inbox\same.dcm" $image
Save-File "$d\Inbox\other.dcm" (New-Image '3.5.2')
$before = Get-All $d
Start-Lane (New-Set $d)
Until 'broken' { $lane.Problems -eq 1 -and (Get-Names "$d\Handled") }
Is 'broken: only the same is handled' "$(Get-Names "$d\Handled") | $(Get-Names "$d\Problems")" 'same.dcm | other.dcm'
Is 'broken: nothing lost' (Get-All $d) $before
$lane.Dispose()

# Old days are deleted, and the only copy of an image is not among them
$d = New-Case 'clean'
$image = New-Image '3.6.1'
Set-Stored $d '3.6.1' $image
Set-Stored $d '3.6.2' (New-Image '3.6.2' 'Bella')
$only = New-Image '3.6.2'
Save-File "$d\Inbox\same.dcm" $image
Save-File "$d\Inbox\only.dcm" $only
$set = New-Set $d
$set.KeepDays = 14
Start-Lane $set
Until 'clean: both are done' { $lane.Problems -eq 1 -and (Get-Names "$d\Handled") }
$lane.Dispose()
$old = [DateTime]::Today.AddDays(-20)
[IO.Directory]::Move("$d\Handled\$today", "$d\Handled\$($old.ToString('yyyy-MM-dd'))")
foreach ($f in [IO.Directory]::GetFiles("$d\Problems")) { [IO.File]::SetLastWriteTime($f, $old) }
Start-Lane $set
Until 'clean: the old day is gone' { -not (Get-Names "$d\Handled") }
Start-Sleep -Seconds 2
Is 'clean: the only copy is there' (Get-Names "$d\Problems") 'only.dcm'
Is 'clean: and it is whole' ([Convert]::ToBase64String([IO.File]::ReadAllBytes("$d\Problems\only.dcm")) -ceq [Convert]::ToBase64String($only)) True
$lane.Dispose()

$store.Close()
Complete-Tests
