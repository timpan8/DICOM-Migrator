# ---------------------------------------------------------------- convert to images
$picFrom = ''; $picShown = ''; $picLook = $null; $picSets = 'PicImg', 'PicFilm', 'PicSize', 'PicDirs', 'PicTags'; $picKeep = "$($cfg.pics)".Split('|'); $picList = New-Object 'Collections.ObjectModel.ObservableCollection[Dm.Pick]'; $ui.PicPick.ItemsSource = $picList
foreach ($i in 0..4) { $v = 0; [void][int]::TryParse("$($picKeep[0].Split(',')[$i])", [ref]$v); $ui[$picSets[$i]].SelectedIndex = [Math]::Max(0, [Math]::Min($ui[$picSets[$i]].Items.Count - 1, $v)) }
$picOn = if ($picKeep.Count -gt 1) { @("$($picKeep[1])".Split(',') | Where-Object { $_ -match '^[0-9A-Fa-f]{8}$' } | ForEach-Object { [Convert]::ToUInt32($_, 16) }) } else { @(0x00100010, 0x00100020, 0x00080020) }
$picChanged = [ComponentModel.PropertyChangedEventHandler] { Save-Pics; Update-Page }
function Add-PicTag([uint32]$Tag, [bool]$On) { $p = New-Object Dm.Pick; $p.Tag = $Tag; $p.Text = [Dm.PicText]::Name($Tag); $p.On = $On; $p.add_PropertyChanged($picChanged); $picList.Add($p) }
function Save-Pics { $cfg.pics = (@($picSets | ForEach-Object { $ui[$_].SelectedIndex }) -join ',') + '|' + (@($picList | Where-Object On | ForEach-Object { $_.Tag.ToString('X8') }) -join ','); Save-Config }
foreach ($t in @(0x00100010, 0x00100020, 0x00100030, 0x00080020, 0x00080060, 0x00080050, 0x00080080, 0x00081030, 0x0008103E) + $picOn) { if (-not @($picList | Where-Object { $_.Tag -eq $t }).Count) { Add-PicTag $t ($picOn -contains $t) } }
function Get-PicOptions {
    $o = New-Object Dm.ConvertOptions; $o.Image = @('jpg', 'png')[$ui.PicImg.SelectedIndex]; $o.Film = @('mp4', 'frames')[$ui.PicFilm.SelectedIndex]; $o.Max = @(0, 2048, 1024)[$ui.PicSize.SelectedIndex]; $o.Layout = @('tree', 'patient', 'one')[$ui.PicDirs.SelectedIndex]
    $o.Tags = [uint32[]]@($picList | Where-Object On | ForEach-Object Tag); $o.Burn = $ui.PicTags.SelectedIndex -in 1, 3 -and $o.Tags.Count; $o.Csv = $ui.PicTags.SelectedIndex -ge 2; $o
}
# The scanned files are used for the DICOM folder and the folders in it, so corrected copies are found. Another folder is read as it is
function Test-PicScan { -not $picFrom -or [Dm.Win]::Inside($picFrom, $cfg.dicom) }
function New-PicJob([string]$Type, $Opt, [string]$Target) {
    $scan = Test-PicScan; $root = if ($scan) { $cfg.dicom } else { $picFrom }; $c = if ($scan) { $cat }; $s = if ($scan) { $state }
    $j = if ($Type -eq 'look') { New-Object Dm.ConvertLook($c, $s, $root, $Opt) } else { New-Object Dm.ConvertJob($c, $s, $root, $Target, $cfg.dicom, [IO.Path]::Combine($DataDir, 'pictures'), $Opt) }
    if ($scan -and $picFrom) { $j.Only = $picFrom }; $j
}
function Get-PicTarget { if ($cfg.pictures) { $cfg.pictures } else { Sub 'Pictures' } }
function Update-Convert {
    $scan = Test-PicScan; $from = if ($picFrom) { $picFrom } else { $cfg.dicom }; $to = Get-PicTarget; $busy = $job -is [Dm.ConvertJob]; $none = if (-not $scan) { '' } elseif (-not $cat) { Get-Need } elseif (-not $cat.Images) { 'There are no DICOM images in the folder.' } else { '' }
    Set-Path $ui.PicPath $from; Set-Vis $ui.PicBack ([bool]$picFrom); Set-Path $ui.PicTo $(if ($to) { $to } else { 'Choose a folder' }); $ui.PicForm.IsEnabled = -not $busy; $tags = $ui.PicTags.SelectedIndex -gt 0; Set-Vis $ui.PicPick $tags; Set-Vis $ui.PicAdd $tags
    $o = Get-PicOptions; $key = if ($none) { $none } else { "$catV|$from|$($ui.PicImg.SelectedIndex)$($ui.PicFilm.SelectedIndex)$($ui.PicSize.SelectedIndex)$($o.Burn)|$(if ($o.Burn) { $o.Tags -join ',' })" }
    if (-not $busy -and $key -ne $script:picShown) {
        $script:picShown = $key; if ($none) { $script:picLook = $null; $ui.PicView.Source = $null; if ($looks.pics) { $looks.pics.j.Stop = $true; $looks.Remove('pics') } }
        else { Start-Look 'pics' (New-PicJob 'look' $o '') { param($j) $script:picLook = $j; $e = $j.Example; $ui.PicView.Source = if ($e) { [Windows.Media.Imaging.BitmapSource]::Create($e.W, $e.H, 96, 96, $(if ($e.Rgb) { [Windows.Media.PixelFormats]::Bgr24 } else { [Windows.Media.PixelFormats]::Gray8 }), $null, $e.D, $e.Stride) } else { $null }; Update-Page } }
    }
    $l = $script:picLook; $e = if ($l) { $l.Example }; $ui.PicFrom.Text = if ($e) { $l.From } else { '' }; $ui.PicFrom.ToolTip = $(if ($e) { $l.From }); $ui.PicInfo.Text = if ($e) { "$(N $e.W) x $(N $e.H) pixels$(if ($l.Frames -gt 1) { ", a film with $(N $l.Frames) frames" })" } else { '' }
    $ui.PicNone.Text = if ($none) { $none } elseif ($looks.pics -and -not $e) { 'Making an example...' } elseif ($l -and -not $e) { if ($l.Why) { "No example could be made. $($l.Why)" } else { 'No images were found.' } } else { '' }
    $room = if ($l -and $l.Need -gt 0 -and $to) { Test-Room $to $l.Need } else { '' }; $full = $room.StartsWith('!'); $ui.PicRoom.Text = $room.TrimStart('!') -replace '^Needs', 'Needs about'; Set-Ink $ui.PicRoom $(if ($full) { 'Err' } else { 'Mut' })
    $miss = if ($l -and $ui.PicFilm.SelectedIndex -eq 0) { $l.Mp4Missing } else { '' }; Set-Vis $ui.PicMiss ([bool]$miss); $ui.PicMiss.Text = $miss
    $bare = $tags -and -not $o.Tags.Count; $ui.PicGo.IsEnabled = -not $job -and -not $none -and [bool]$to -and -not $bare -and [bool]($looks.pics -or ($l -and $l.Count))
    $ui.PicMsg.Text = if ($busy) { '' } elseif ($bare) { 'Choose at least one tag.' } elseif (-not $to) { 'Choose where the pictures are saved.' } elseif ($l -and $l.Held) { "$(Plural $l.Held 'image') $(if ($l.Held -eq 1) { 'waits' } else { 'wait' }) for a correction and $(if ($l.Held -eq 1) { 'is' } else { 'are' }) skipped." } else { '' }
}
foreach ($k in $picSets) { $ui[$k].Add_SelectionChanged({ Save-Pics; Update-Page }) }
$ui.PicForm.Add_SizeChanged({ $n = if ($ui.PicForm.ActualWidth -ge 520) { 3 } else { 2 }; if ($ui.PicPick.Tag -ne $n) { $ui.PicPick.Tag = $n } })
$ui.PicDir.Add_Click({
        $p = Select-Folder 'Which DICOM files should become pictures?' $ui.PicPath.Tag; if (-not $p) { return }; if ($p -eq $cfg.dicom) { $script:picFrom = ''; Update-Page; return }
        if ($cfg.dicom -and [Dm.Win]::Inside($cfg.dicom, $p)) { Show-Error 'The DICOM folder is inside this folder. Choose another one.'; return }; $e = Test-Folder $p $false; if ($e) { Show-Fail 'The folder cannot be used' "$($e.TrimEnd('.')): $p"; return }; $script:picFrom = $p; Update-Page
    })
$ui.PicBack.Add_Click({ $script:picFrom = ''; Update-Page })
# '' when the pictures may be saved there
function Test-PicTarget([string]$p) { if (@(Get-Clash $p @($ui.PicPath.Tag, $cfg.dicom | Where-Object { $_ })).Count) { 'The pictures cannot be saved in the folder with the DICOM files, or in a folder around it. Choose another one.' } else { Test-Target $p } }
$ui.PicToDir.Add_Click({ $p = Select-Folder 'Where should the pictures be saved?' (Get-PicTarget); if ($p) { $e = Test-PicTarget $p; if ($e) { Show-Error $e } else { $cfg.pictures = $p; Save-Config; Update-Page } } })
$ui.PicAdd.Add_Click({ Show-Ask 'Another tag' @('Write the number of the tag, for example 0008,1040.') 'Add' { param($t) $n = [Dm.Tags]::Parse($t); if (-not $n -or $n -ge 0x7FE00000) { return '!Write eight characters, for example 0008,1040.' }; $h = $picList | Where-Object { $_.Tag -eq $n }; if ($h) { $h.On = $true } else { Add-PicTag $n $true; Save-Pics; Update-Page } } '' })
function Start-Convert {
    $to = Get-PicTarget; $e = Test-PicTarget $to; if ($e) { Show-Error $e; return }; $l = $script:picLook; $room = if ($l -and $l.Need -gt 0) { Test-Room $to $l.Need } else { '' }
    if ($room.StartsWith('!')) { Show-Ask 'The disk may get full' @(($room.TrimStart('!') -replace '^Needs', 'Needs about'), 'Pictures that are ready already are not made again. If the disk gets full, the program waits until there is room.') 'Convert' { Start-Convert2 } } else { Start-Convert2 }
}
function Start-Convert2 {
    $script:picTo = Get-PicTarget; $root = if (Test-PicScan) { $cfg.dicom } else { $picFrom }
    Start-Work (New-PicJob 'work' (Get-PicOptions) $script:picTo) -Root $root -Done {
        param($j) $n = @(); if ($j.Pictures -or -not $j.Films) { $n += Plural $j.Pictures 'picture' }; if ($j.Films) { $n += Plural $j.Films 'film' }; $why = $j.Reasons.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1
        $x = @("$($n -join ' and ') ready.", $(if ($j.Kept) { "$(Plural $j.Kept 'file') $(if ($j.Kept -eq 1) { 'was' } else { 'were' }) ready from before." }), $(if ($j.Held) { "$(Plural $j.Held 'image') $(if ($j.Held -eq 1) { 'waits' } else { 'wait' }) for a correction and $(if ($j.Held -eq 1) { 'was' } else { 'were' }) skipped." }), $(if ($j.Other + $j.NoPicture) { "$(Plural ($j.Other + $j.NoPicture) 'file') had no image." }), $j.Mp4Missing, $(if ($j.Failed) { "$(Plural $j.Failed 'file') could not be converted.$(if ($why) { " Most common reason: $($why.Key)." }) See the log." }), $(if ($j.Stop) { 'Press Convert again to go on where it stopped.' }))
        Write-AppLog 'info' "Convert to images$(if ($j.Stop) { ', stopped' }): $(N $j.Pictures) pictures, $(N $j.Films) films, $(N $j.Kept) from before, $(N $j.Held) waiting, $(N $j.Failed) failed. Saved in $script:picTo"
        Show-Ask $(if ($j.Stop) { 'Stopped' } else { 'Done' }) $x 'OK' $null -Other 'Open the folder' -OtherAct { [void][Dm.Away]::Start((New-Object Diagnostics.ProcessStartInfo('explorer.exe', "`"$script:picTo`""))) }
    }
}
$ui.PicGo.Add_Click({ Start-Convert })
foreach ($k in @(@('PicImg', 'File type of images'), @('PicFilm', 'File type of films'), @('PicSize', 'Size'), @('PicDirs', 'Folders'), @('PicTags', 'Tags'), @('PicPick', 'Tags to use'), @('PicView', 'Example'), @('PicDir', 'Change the folder with DICOM files'), @('PicToDir', 'Change the folder for the pictures'))) { [Windows.Automation.AutomationProperties]::SetName($ui[$k[0]], $k[1]) }
