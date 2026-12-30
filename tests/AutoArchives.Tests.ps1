# An archive is handled only when all of it could be read. Images are known by their content, not by their names, and remarks from the PACS are shown
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-archives'), [int]$Port = 23270)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$text = [Text.Encoding]::ASCII.GetBytes('This is a note, not an image')

# Makes an archive with one good image and one more file
function New-Archive([string]$Dir, [string]$Name, [byte[]]$Bytes) {
    Save-File "$Dir\Pack\IM1" (New-Image '6.1.1')
    Save-File "$Dir\Pack\$Name" $Bytes
    [IO.Compression.ZipFile]::CreateFromDirectory("$Dir\Pack", "$Dir\study.zip")
    [IO.File]::Move("$Dir\study.zip", "$Dir\Inbox\study.zip")
}

function Test-Bad([string]$Case, [string]$Name, [byte[]]$Bytes, [string]$Reason) {
    $d = New-Case $Case
    New-Archive $d $Name $Bytes
    Start-Lane (New-Set $d)
    Until $Case { $lane.Problems -eq 1 }
    Is "$Case`: the image is sent, the archive is in Problems" "$($pacs.Images.Count) $(Get-Names "$d\Problems") $(Get-Names "$d\Handled")" '1 study.zip '
    Is "$Case`: the reason" ((Get-Reasons) -like "study.zip: 1 of 2 images not sent. $Reason*") True
    $lane.Dispose()
}

function Test-Good([string]$Case, [string]$Name, [byte[]]$Bytes, [int]$Images) {
    $d = New-Case $Case
    New-Archive $d $Name $Bytes
    Start-Lane (New-Set $d)
    Until $Case { (Get-Names "$d\Handled") -eq 'study.zip' }
    Is "$Case`: sent" "$($pacs.Images.Count) $($lane.Problems)" "$Images 0"
    $lane.Dispose()
}

$image = New-Image '6.1.2'
$damaged = [byte[]]$image.Clone()
[Array]::Clear($damaged, 0, 200)
Test-Bad 'empty' 'E.dcm' ([byte[]]@()) 'The file is empty'
Test-Bad 'damaged' 'IM2' $damaged 'Not a DICOM file, but it has a name like an image'
Test-Bad 'cut' 'C.dcm' ([byte[]]$image[0..($image.Length - 900)]) 'The image is cut off'
Test-Bad 'seven' 'more.7z' ([byte[]](55, 122, 188, 175, 39, 28, 0, 4, 1, 2, 3, 4)) 'An archive of another kind (7z)'
Test-Good 'note' 'readme.txt' $text 1
Test-Good 'index name' 'DICOMDIR' $image 2

# Loose files with names that other programs use
$d = New-Case 'names'
Save-File "$d\Inbox\DICOMDIR" (New-Image '6.2.1')
Save-File "$d\Inbox\._IM0001" (New-Image '6.2.2')
Save-File "$d\Inbox\Thumbs.db" (New-Image '6.2.3')
Save-File "$d\Inbox\more\Thumbs.db" $text
$before = Get-All $d
Start-Lane (New-Set $d)
Until 'names' { (Get-Names "$d\Inbox") -eq '' }
Is 'names: images are sent' $pacs.Images.Count 3
Until 'names: a row for what was skipped' { @($lane.Latest(9) | Where-Object { $_.What -eq 'Not sent: not an image' }).Count -eq 1 }
Is 'names: nothing lost' (Get-All $d) $before
$lane.Dispose()

# The PACS saves the image with a remark
foreach ($code in 'B000', 'B006', 'B007') {
    $d = New-Case "remark $code"
    $pacs.Status = [Convert]::ToInt32($code, 16)
    Save-File "$d\Inbox\a.dcm" (New-Image '6.3.1')
    Start-Lane (New-Set $d)
    Until $code { @($lane.Latest(1)).Count -eq 1 }
    Is "$code`: in the row" @($lane.Latest(1))[0].What "Sent. The PACS had a remark ($code)"
    $lines = @($lane.Log.ToArray() | Where-Object { $_ -like "warn|*with a remark, $code*" })
    Is "$code`: one line in the log" $lines.Count 1
    $lane.Dispose()
}

Complete-Tests
