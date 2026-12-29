# ---------------------------------------------------------------- convert to images
# Saved as five numbers and the tags: image type, films, size, folders, tags|tag,tag
$picFrom = ''; $picFiles = @(); $picShown = ''; $picLook = $null; $picNum = $null; $picNumKey = ''; $picTurn = 0; $picSets = 'PicFmt', 'PicSize', 'PicDirs', 'PicTags'; $picKeep = "$($cfg.pics)".Split('|'); $picList = New-Object 'Collections.ObjectModel.ObservableCollection[Dm.Pick]'; $ui.PicPick.ItemsSource = $picList
$v = @(foreach ($i in 0..4) { $n = 0; [void][int]::TryParse("$($picKeep[0].Split(',')[$i])", [ref]$n); $n }); foreach ($x in @('PicFmt', ([Math]::Min(1, $v[0]) + 2 * [Math]::Min(1, $v[1]))), @('PicSize', $v[2]), @('PicDirs', $v[3]), @('PicTags', $v[4])) { $ui[$x[0]].SelectedIndex = [Math]::Max(0, [Math]::Min($ui[$x[0]].Items.Count - 1, $x[1])) }
$picOn = if ($picKeep.Count -gt 1) { @("$($picKeep[1])".Split(',') | Where-Object { $_ -match '^[0-9A-Fa-f]{8}$' } | ForEach-Object { [Convert]::ToUInt32($_, 16) }) } else { @(0x00100010, 0x00100020, 0x00080020) }
$picChanged = [ComponentModel.PropertyChangedEventHandler] { Save-Pics; Update-Page }
function Add-PicTag([uint32]$Tag, [bool]$On) { $p = New-Object Dm.Pick; $p.Tag = $Tag; $p.Text = [Dm.PicText]::Name($Tag); $p.On = $On; $p.add_PropertyChanged($picChanged); $picList.Add($p) }
function Save-Pics { $m = $ui.PicFmt.SelectedIndex; $cfg.pics = "$($m % 2),$([int]($m -ge 2)),$($ui.PicSize.SelectedIndex),$($ui.PicDirs.SelectedIndex),$($ui.PicTags.SelectedIndex)|" + (@($picList | Where-Object On | ForEach-Object { $_.Tag.ToString('X8') }) -join ','); Save-Config }
foreach ($t in @(0x00100010, 0x00100020, 0x00100030, 0x00080020, 0x00080060, 0x00080050, 0x00080080, 0x00081030, 0x0008103E) + $picOn) { if (-not @($picList | Where-Object { $_.Tag -eq $t }).Count) { Add-PicTag $t ($picOn -contains $t) } }
function Get-PicOptions {
    $m = $ui.PicFmt.SelectedIndex; $o = New-Object Dm.ConvertOptions; $o.Image = @('jpg', 'png')[$m % 2]; $o.Film = $(if ($m -ge 2) { 'frames' } else { 'mp4' }); $o.Max = @(0, 2048, 1024)[$ui.PicSize.SelectedIndex]; $o.Layout = @('tree', 'patient', 'one')[$ui.PicDirs.SelectedIndex]
    $o.Tags = [uint32[]]@($picList | Where-Object On | ForEach-Object Tag); $o.Burn = $ui.PicTags.SelectedIndex -in 1, 3 -and $o.Tags.Count; $o.Csv = $ui.PicTags.SelectedIndex -ge 2; $o
}
# The scanned files are used for the DICOM folder and what is in it, so corrected copies are found. Another folder is read as it is
function Test-PicScan { -not $picFrom -or [Dm.Win]::Inside($picFrom, $cfg.dicom) }
function New-PicJob([string]$Type, $Opt, [string]$Target) {
    $scan = Test-PicScan; $root = if ($scan) { $cfg.dicom } else { $picFrom }; $c = if ($scan) { $cat }; $s = if ($scan) { $state }
    $j = if ($Type -eq 'look') { New-Object Dm.ConvertLook($c, $s, $root, $Opt) } elseif ($Type -eq 'count') { New-Object Dm.ConvertCount($c, $s, $root) } else { New-Object Dm.ConvertJob($c, $s, $root, $Target, $cfg.dicom, [IO.Path]::Combine($DataDir, 'pictures'), $Opt) }
    if ($scan -and $picFrom) { $j.Only = $picFrom }; if ($picFiles.Count) { $j.Pick = [Collections.Generic.List[string]][string[]]$picFiles }; if ($Type -eq 'look') { $j.Turn = $script:picTurn }; $j
}
function Get-PicTarget { if ($cfg.pictures) { $cfg.pictures } else { Sub 'Pictures' } }
# What will be made, such as 1,240 JPG and 12 MP4
function Get-PicSum { $k = $script:picNum; if (-not $k) { return '' }; $o = Get-PicOptions; $film = $o.Film -eq 'mp4' -and -not ($script:picLook -and $script:picLook.Mp4Missing); $a = $k.Stills + $(if ($film) { 0 } else { $k.Frames }); $b = if ($film) { $k.Films } else { 0 }; if ($a + $b -le 0) { return '' }; "$(if ($k.About) { 'About ' })$(@($(if ($a) { "$(N $a) $($o.Image.ToUpperInvariant())" }), $(if ($b) { "$(N $b) MP4" }) | Where-Object { $_ }) -join ' and ')" }
function Update-Convert {
    $scan = Test-PicScan; Update-AnonPics $scan; $one = $picFiles.Count; $from = if ($one -eq 1) { $picFiles[0] } elseif ($picFrom) { $picFrom } else { $cfg.dicom }; $to = Get-PicTarget; $busy = $job -is [Dm.ConvertJob]; $none = if ($one -or -not $scan) { '' } elseif (-not $cat) { Get-Need } elseif (-not $cat.Images) { 'There are no DICOM images in the folder.' } else { '' }
    Set-Path $ui.PicPath $(if ($from) { $from } else { 'Choose files or a folder' }); Set-Vis $ui.PicBack ([bool]$picFrom -and [bool]$cfg.dicom); Set-Path $ui.PicTo $(if ($to) { $to } else { 'Choose a folder' }); $ui.PicForm.IsEnabled = -not $busy; $t = $ui.PicTags.SelectedIndex; Set-Vis $ui.PicPickP ($t -gt 0)
    $o = Get-PicOptions; $src = "$catV|$from|$($picFiles -join '|')"; $key = if ($none) { $none } else { "$src|$($ui.PicFmt.SelectedIndex)$($ui.PicSize.SelectedIndex)$($ui.PicDirs.SelectedIndex)$($o.Burn)|$($script:picTurn)|$(if ($state) { $state.Hiding })|$(if ($o.Burn) { $o.Tags -join ',' })" }
    if (-not $busy -and $key -ne $script:picShown) {
        $script:picShown = $key; if ($none) { $script:picLook = $null; $script:picNum = $null; $script:picNumKey = ''; $ui.PicView.Source = $null; foreach ($k in 'pics', 'picn') { if ($looks[$k]) { $looks[$k].j.Stop = $true; $looks.Remove($k) } } }
        else {
            Start-Look 'pics' (New-PicJob 'look' $o '') { param($j) $script:picLook = $j; $e = $j.Example; $ui.PicView.Source = if ($e) { [Windows.Media.Imaging.BitmapSource]::Create($e.W, $e.H, 96, 96, $(if ($e.Rgb) { [Windows.Media.PixelFormats]::Bgr24 } else { [Windows.Media.PixelFormats]::Gray8 }), $null, $e.D, $e.Stride) } else { $null }; Update-Page }
            if ($src -ne $script:picNumKey) { $script:picNumKey = $src; $script:picNum = $null; $script:picLook = $null; $ui.PicView.Source = $null; Start-Look 'picn' (New-PicJob 'count' $null '') { param($j) $script:picNum = $j; Update-Page } }
        }
    }
    $l = $script:picLook; $k = $script:picNum; $e = if ($l) { $l.Example }; $n = if ($k) { $k.Files } elseif ($l) { $l.Count } else { 0 }; Set-Path $ui.PicFrom $(if ($e) { $l.From } else { '' }); Set-Vis $ui.PicTurn ([bool]$e -and $n -gt 1); $ui.PicTurn.IsEnabled = -not $looks.pics -and -not $busy
    $ui.PicInfo.Text = if ($e) { "Becomes $($l.Result), $(N $e.W) x $(N $e.H) pixels$(if ($l.Frames -gt 1) { ", $(N $l.Frames) frames" })" } else { '' }
    $ui.PicN.Text = if ($none) { '' } elseif (-not $k -and -not $l) { 'Counting...' } elseif ($one) { Plural $n 'file' } else { "$(Plural $n 'file'), subfolders included" }; $ui.PicN.Margin = $(if ($ui.PicN.Text) { '0,0,12,0' } else { '0' })
    $ui.PicNone.Text = if ($none) { $none } elseif ($looks.pics -and -not $e) { 'Making an example...' } elseif ($l -and -not $e) { if ($l.Why) { "No example could be made. $($l.Why)" } else { 'No images were found.' } } else { '' }
    $ui.PicFmtD.Text = @('JPG files are small and open everywhere.', 'PNG files are larger, but no detail is lost.', 'Each frame of a film becomes a JPG.', 'Each frame of a film becomes a PNG.')[$ui.PicFmt.SelectedIndex]
    $ui.PicTagsD.Text = @('Only the picture.', 'The tags are written in the corners.', 'One row for each picture, for Excel.', 'In the corners, and one row for each picture.')[$t] + ' Text that is already part of the picture stays, and it can be a name.'
    $ui.PicSizeD.Text = if ($ui.PicSize.SelectedIndex) { 'The longest side. Smaller pictures keep their size.' } else { '' }; Set-Vis $ui.PicSizeD ([bool]$ui.PicSizeD.Text)
    $room = if ($l -and $l.Need -gt 0 -and $to) { Test-Room $to $l.Need } else { '' }; $full = $room.StartsWith('!'); $ui.PicRoom.Text = $room.TrimStart('!') -replace '^Needs', 'Needs about'; Set-Vis $ui.PicRoom ([bool]$room); Set-Ink $ui.PicRoom $(if ($full) { 'Err' } else { 'Mut' })
    $miss = if ($l -and $o.Film -eq 'mp4') { $l.Mp4Missing } else { '' }; Set-Vis $ui.PicMiss ([bool]$miss); $ui.PicMiss.Text = $miss
    $bare = $t -gt 0 -and -not $o.Tags.Count; $ui.PicGo.Content = if ($n) { "Convert $(Plural $n 'file')" } else { 'Convert' }; $ui.PicGo.IsEnabled = -not $job -and -not $none -and [bool]$to -and -not $bare -and [bool]($looks.pics -or ($l -and $l.Count)); $sum = Get-PicSum; $held = if ($l) { $l.Held } else { 0 }
    $ui.PicMsg.Text = if ($busy) { '' } elseif ($bare) { 'Choose at least one tag.' } elseif (-not $to) { 'Choose where the pictures are saved.' } elseif ($none) { '' } else { @($(if ($sum) { "$sum will be made." }), $(if ($held) { "$(Plural $held 'image') $(if ($held -eq 1) { 'waits' } else { 'wait' }) for a correction and $(if ($held -eq 1) { 'is' } else { 'are' }) skipped." }) | Where-Object { $_ }) -join ' ' }
}
foreach ($k in $picSets) { $ui[$k].Add_SelectionChanged({ Save-Pics; Update-Page }) }
$ui.PicTurn.Add_Click({ $script:picTurn++; Update-Page })
$ui.PicPick.Add_SizeChanged({ $n = if ($ui.PicPick.ActualWidth -ge 420) { 3 } else { 2 }; if ($ui.PicPick.Tag -ne $n) { $ui.PicPick.Tag = $n } })
function Set-PicFrom([string]$Folder, $Files = @()) { $script:picFrom = $Folder; $script:picFiles = @($Files); $script:picTurn = 0; Update-Page }
$ui.PicDir.Add_Click({
        $p = Select-Folder 'Which DICOM files should become pictures?' $ui.PicPath.Tag; if (-not $p) { return }; if ($p -eq $cfg.dicom) { Set-PicFrom ''; return }
        if ($cfg.dicom -and [Dm.Win]::Inside($cfg.dicom, $p)) { Show-Error 'The DICOM folder is inside this folder. Choose another one.'; return }; $e = Test-Folder $p $false; if ($e) { Show-Fail 'The folder cannot be used' "$($e.TrimEnd('.')): $p"; return }; Set-PicFrom $p
    })
$ui.PicFile.Add_Click({ $d = New-Object Microsoft.Win32.OpenFileDialog; $d.Multiselect = $true; $d.Title = 'Choose DICOM files'; $d.Filter = 'All files|*.*'; if ($d.ShowDialog($win)) { $f = @($d.FileNames | ForEach-Object { Wait-For ([Dm.Away]::Unc($_)) }); Set-PicFrom ([Dm.Win]::Parent($f[0])) $f } })
$ui.PicBack.Add_Click({ Set-PicFrom '' })
# '' when the pictures may be saved there
function Test-PicTarget([string]$p) { if (@(Get-Clash $p @($(if ($picFrom) { $picFrom } else { $cfg.dicom }), $cfg.dicom | Where-Object { $_ })).Count) { 'The pictures cannot be saved in the folder with the DICOM files, or in a folder around it. Choose another one.' } else { Test-Target $p } }
$ui.PicToDir.Add_Click({ $p = Select-Folder 'Where should the pictures be saved?' (Get-PicTarget); if ($p) { $e = Test-PicTarget $p; if ($e) { Show-Error $e } else { $cfg.pictures = $p; Save-Config; Update-Page } } })
$ui.PicAdd.Add_Click({ Show-TagPick 'Another tag' 'Add' { param($n) $h = $picList | Where-Object { $_.Tag -eq $n }; if ($h) { $h.On = $true } else { Add-PicTag $n $true; Save-Pics; Update-Page } } })
function Start-Convert {
    $to = Get-PicTarget; $e = Test-PicTarget $to; if ($e) { Show-Error $e; return }; $l = $script:picLook; $room = if ($l -and $l.Need -gt 0) { Test-Room $to $l.Need } else { '' }
    if ($room.StartsWith('!')) { Show-Ask 'The disk may get full' @(($room.TrimStart('!') -replace '^Needs', 'Needs about'), 'Pictures that are ready already are not made again. If the disk gets full, the program waits until there is room.') 'Convert' { Start-Convert2 } } else { Start-Convert2 }
}
function Start-Convert2 {
    $script:picTo = Get-PicTarget; $root = if (Test-PicScan) { $cfg.dicom } else { $picFrom }
    Start-Work (New-PicJob 'work' (Get-PicOptions) $script:picTo) -Root $root -Done {
        param($j) $n = @(); if ($j.Pictures -or -not $j.Films) { $n += Plural $j.Pictures 'picture' }; if ($j.Films) { $n += Plural $j.Films 'film' }; $why = $j.Reasons.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1
        $x = @("$($n -join ' and ') ready.", $(if ($j.Kept) { "$(Plural $j.Kept 'file') $(if ($j.Kept -eq 1) { 'was' } else { 'were' }) ready from before." }), $(if ($j.Held) { "$(Plural $j.Held 'image') $(if ($j.Held -eq 1) { 'waits' } else { 'wait' }) for a correction and $(if ($j.Held -eq 1) { 'was' } else { 'were' }) skipped." }), $(if ($j.Other + $j.NoPicture) { "$(Plural ($j.Other + $j.NoPicture) 'file') had no image." }), $j.Mp4Missing, $(if ($j.Failed) { "$(Plural $j.Failed 'file') could not be converted.$(if ($why) { " Most common reason: $($why.Key)." }) See the log." }), $(if ($j.Stop) { 'Press Convert again to go on where it stopped.' }))
        Write-AppLog 'info' "DICOM to image/video$(if ($j.Stop) { ', stopped' }): $(N $j.Pictures) pictures, $(N $j.Films) films, $(N $j.Kept) from before, $(N $j.Held) waiting, $(N $j.Failed) failed. Saved in $script:picTo"
        Show-Ask $(if ($j.Stop) { 'Stopped' } else { 'Done' }) $x 'OK' $null -Other 'Open the folder' -OtherAct { [void][Dm.Away]::Start((New-Object Diagnostics.ProcessStartInfo('explorer.exe', "`"$script:picTo`""))) }
    }
}
$ui.PicGo.Add_Click({ Start-Convert })
foreach ($k in @(@('PicFmt', 'Format'), @('PicSize', 'Size'), @('PicDirs', 'Folders'), @('PicTags', 'Tags'), @('PicPick', 'Tags to use'), @('PicView', 'Example'), @('PicFile', 'Choose files to convert'), @('PicDir', 'Choose a folder to convert'), @('PicToDir', 'Change the folder for the pictures'))) { [Windows.Automation.AutomationProperties]::SetName($ui[$k[0]], $k[1]) }
