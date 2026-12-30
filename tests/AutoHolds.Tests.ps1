# What is held, corrected or anonymised in a DICOM folder that is not open is not sent by Auto send either. No DICOM folder is open here
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-holds'), [int]$Port = 23240)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"

# A DICOM folder that the program knows, with one image in it
function New-Folder([string]$Dir, [byte[]]$Bytes) {
    $data = "$Dir\Homes\one"
    [void][IO.Directory]::CreateDirectory($data)
    Save-File "$Dir\Dicom\a.dcm" $Bytes
    $script:state = New-Object Dm.State($data, 'x')
    $scan = New-Object Dm.Scanner("$Dir\Dicom", $data, $false, $null)
    $scan.St = $state
    [void]$scan.Start()
    [void]$scan.Join(180000)
    if ($scan.Error) { throw $scan.Error }
    $script:record = @($scan.Result.Files)[0]
}
function New-HoldSet([string]$Dir) { $set = New-Set $Dir; $set.Homes = "$Dir\Homes"; $set }
function Open-State([string]$Dir) { $script:state = New-Object Dm.State("$Dir\Homes\one", 'x') }
function Get-Sum([string]$Path) { $f = [IO.File]::OpenRead($Path); try { [Dm.Census]::Sum($f.SafeFileHandle) } finally { $f.Dispose() } }

# Held
$d = New-Case 'held'
New-Folder $d (New-Image '4.1.1')
$state.Need($record, 'It waits')
$state.Dispose()
Save-File "$d\Inbox\a.dcm" (New-Image '4.1.1')
Save-File "$d\Inbox\free.dcm" (New-Image '4.1.2')
Start-Lane (New-HoldSet $d)
Until 'held' { $pacs.Images.ContainsKey('4.1.2') -and $lane.Status -like '*held in another DICOM folder*' }
Is 'held: not sent' "$($pacs.Images.ContainsKey('4.1.1')) $($lane.Problems)" 'False 0'
Open-State $d
$state.NeedDone($record)
$state.Dispose()
Until 'not held any more: sent' { $pacs.Images.ContainsKey('4.1.1') }
$lane.Dispose()

# Corrected: only the corrected image is sent
$d = New-Case 'corrected'
$right = New-Image '4.2.1' 'Right'
Save-File "$d\right.dcm" $right
New-Folder $d (New-Image '4.2.1')
$state.Edited($record, "$d\Dicom", "$d\right.dcm", (Get-Sum "$d\right.dcm"), $false)
$state.Dispose()
Save-File "$d\Inbox\wrong.dcm" (New-Image '4.2.1')
Start-Lane (New-HoldSet $d)
Until 'corrected' { $lane.Problems -eq 1 }
Is 'corrected: the old one is not sent' "$($pacs.Got) $((Get-Reasons) -like '*corrected in another DICOM folder*')" '0 True'
Save-File "$d\Inbox\right.dcm" $right
Until 'corrected: the right one is sent' { $pacs.Images.ContainsKey('4.2.1') }
$lane.Dispose()

# Values typed in the tag editor
$d = New-Case 'typed'
New-Folder $d (New-Image '4.3.1')
$rules = New-Object 'Collections.Generic.List[Dm.Rule]'
$rules.Add([Dm.Rule]::Make([uint32]0x00100010, 'set', '', 'By hand'))
$files = New-Object 'Collections.Generic.List[Dm.Rec]'
$files.Add($record)
$edit = New-Object Dm.EditJob($files, $rules, $null, "$d\Dicom", "$d\Copy", $false, $false, $state)
$edit.Typed = $true
[void]$edit.Start()
[void]$edit.Join(180000)
$state.Unedited($record)
Is 'typed: it is saved' "$($edit.Error)$($state.Typed.Count)" '1'
$state.Dispose()
Save-File "$d\Inbox\a.dcm" (New-Image '4.3.1')
Start-Lane (New-HoldSet $d)
Until 'typed' { $lane.Problems -eq 1 }
Is 'typed: the old one is not sent' "$($pacs.Got) $((Get-Reasons) -like '*corrected in another DICOM folder*')" '0 True'
$lane.Dispose()

# A clinic name that stands for several clinics
$d = New-Case 'split'
New-Folder $d (New-Image '4.4.9')
$state.Dispose()
$splits = [Dm.Splits]::Load("$d\Homes\one")
$splits.By['Demo Vet'] = 'station'
$splits.Save()
Save-File "$d\Inbox\a.dcm" (New-Image '4.4.1')
$set = New-HoldSet $d
$set.Fix = $true
$set.Fixes = New-Object Dm.Fixes
Start-Lane $set
Until 'split' { $lane.Status -like '*Demo Vet stands for several clinics*' }
Is 'split: not sent' "$($pacs.Got) $($lane.Problems)" '0 0'
$lane.Dispose()

# Anonymise is on there
$d = New-Case 'anonymise'
New-Folder $d (New-Image '4.5.9')
$state.Hide(1, '')
$state.Dispose()
Save-File "$d\Inbox\a.dcm" (New-Image '4.5.1')
Start-Lane (New-HoldSet $d)
Until 'anonymise' { $lane.Status -like 'Anonymise is on in another DICOM folder*' }
Start-Sleep -Seconds 1
Is 'anonymise: not sent' "$($pacs.Got) $($lane.Problems)" '0 0'
Open-State $d
$state.Hide(0, '')
$state.Dispose()
Until 'anonymise off: sent' { $pacs.Images.ContainsKey('4.5.1') }
$lane.Dispose()

# Copies that 0.10.0 anonymised are not clean enough, so they count as not saved
$d = New-Case 'old mark'
New-Folder $d (New-Image '4.6.9')
$state.Dispose()
[IO.File]::WriteAllText("$d\Homes\one\anonymise.txt", "1`r`ncopies`tNames and IDs replaced. UIDs, dates and text in the image kept\0123456789A`r`nend`r`n")
Save-File "$d\Inbox\a.dcm" (New-Image '4.6.1')
Start-Lane (New-HoldSet $d)
Until 'old mark' { $lane.Status -like 'Anonymise is on in another DICOM folder*' }
Start-Sleep -Seconds 1
Is 'old mark: not sent' "$($pacs.Got) $($lane.Problems)" '0 0'
$lane.Dispose()

# What is saved there cannot be read: damaged, or in use so that nobody else may read it
$d = New-Case 'unreadable'
New-Folder $d (New-Image '4.6.1')
$state.Need($record, 'It waits')
$state.Dispose()
$file = "$d\Homes\one\edited.dat"
$good = [IO.File]::ReadAllBytes($file)
$harm = [byte[]]$good.Clone()
$middle = [int]($harm.Length / 2)
$harm[$middle] = $harm[$middle] -bxor 85
[IO.File]::WriteAllBytes($file, $harm)
Save-File "$d\Inbox\a.dcm" (New-Image '4.6.1')
Save-File "$d\Inbox\b.dcm" (New-Image '4.6.2')
Start-Lane (New-HoldSet $d)
Until 'damaged' { $lane.Status -like '*cannot be read*The files wait.' }
Start-Sleep -Seconds 1
Is 'damaged: nothing is sent' "$($pacs.Got) $($lane.Problems) $($lane.Mood)" '0 0 wait'
[IO.File]::WriteAllBytes($file, $good)
Until 'readable again: the free one is sent' { $pacs.Images.ContainsKey('4.6.2') }
Is 'readable again: the held one is not' $pacs.Images.ContainsKey('4.6.1') False
$lane.Dispose()
$pacs.Reset()
$locked = [IO.File]::Open($file, 'Open', 'ReadWrite', 'None')
Save-File "$d\Inbox\c.dcm" (New-Image '4.6.3')
Start-Lane (New-HoldSet $d)
Until 'locked' { $lane.Mood -eq 'wait' -and $lane.Status -like '*The files wait.' }
Start-Sleep -Seconds 1
Is 'locked: nothing is sent' "$($pacs.Got) $($lane.Problems)" '0 0'
$locked.Dispose()
Until 'not locked: sent' { $pacs.Images.ContainsKey('4.6.3') }

# What waits for a choice in the closed folder: two images with the same ID, and one that is not complete. Also when the folder is from a version that did not save that apart
# As Repair files leaves an image where a part was missing: with its mark in Image Comments
function New-Part([byte[]]$Bytes) {
    $mark = [Text.Encoding]::ASCII.GetBytes('INCOMPLETE IMAGE')
    $at = 132; while ($Bytes[$at] -ne 0x28 -or $Bytes[$at + 1] -ne 0 -or $Bytes[$at + 2] -ne 0x10 -or $Bytes[$at + 3] -ne 0) { $at++ }
    , [byte[]]($Bytes[0..($at - 1)] + [byte[]](0x20, 0, 0, 0x40, 0x4C, 0x54, $mark.Length, 0) + $mark + $Bytes[$at..($Bytes.Length - 1)])
}
function Start-Job2($Job) { [void]$Job.Start(); [void]$Job.Join(180000); if ($Job.Error) { throw $Job.Error }; $Job }
foreach ($old in $false, $true) {
    $d = New-Case "waits, old $old"
    New-Folder $d (New-Image '4.7.1' 'First')
    Save-File "$d\Dicom\b.dcm" (New-Image '4.7.1' 'Second')
    $cut = New-Image '4.7.2'
    Save-File "$d\Dicom\c.dcm" (New-Part $cut)
    $scan = New-Object Dm.Scanner("$d\Dicom", "$d\Homes\one", $false, $null); $scan.St = $state
    $list = (Start-Job2 $scan).Result
    Is "waits, old $old, what waits" "$($list.Undecided) $($list.Held)" '1 1'
    $state.Dispose()
    if ($old) { [IO.File]::Delete("$d\Homes\one\waits.dat") }
    Save-File "$d\Inbox\a.dcm" (New-Image '4.7.1' 'First'); Save-File "$d\Inbox\c.dcm" $cut; Save-File "$d\Inbox\free.dcm" (New-Image '4.7.3')
    Start-Lane (New-HoldSet $d)
    Until 'waits' { $pacs.Images.ContainsKey('4.7.3') -and $lane.Waiting -eq 2 }
    Start-Sleep -Seconds 1
    Is "waits, old $old, only the free one is sent" "$(@($pacs.Images.Keys) -join ' ') $($lane.Problems)" '4.7.3 0'
    Is "waits, old $old, the reason" ($lane.Status -match 'has different images with this ID|has this image, but it is not complete') $true
    Is "waits, old $old, it is saved" ([IO.File]::Exists("$d\Homes\one\waits.dat")) $true
    # The user opens the folder, chooses the first one, and allows the other
    Open-State $d
    $scan = New-Object Dm.Scanner("$d\Dicom", "$d\Homes\one", $false, $null); $scan.St = $state; $list = (Start-Job2 $scan).Result
    $want = New-Object 'Collections.Generic.List[Dm.Want]'; $first = $list.Files | Where-Object { $_.Name -eq 'a.dcm' }; $want.Add((New-Object Dm.Want($first, 'one', $first, 'sent')))
    $list = (Start-Job2 (New-Object Dm.PickJob($list, $state, $want, "$d\Copies", $null))).Result
    $held = New-Object 'Collections.Generic.List[Dm.Rec]'; $list.Files | Where-Object { $_.Kind -eq 'Held' } | ForEach-Object { $held.Add($_) }
    [void](Start-Job2 (New-Object Dm.AllowJob($list, $state, $held, $true)))
    $state.Dispose()
    Until 'chosen: sent' { $pacs.Images.ContainsKey('4.7.1') -and $pacs.Images.ContainsKey('4.7.2') }
    $lane.Dispose()
}

Complete-Tests
