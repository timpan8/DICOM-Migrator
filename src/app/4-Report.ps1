
# ---------------------------------------------------------------- verify: compare with the PACS
$ver = $null; $verDiff = $null; $verOnly = $false; $verShown = ''; $ui.VerShow.SelectedIndex = 0; $ui.VerGrid.Add_Sorting({ $_.Handled = $true; Start-Order $ui.VerGrid $_.Column })
function Update-Verify {
    $r = [bool]$ui.RepTab.IsChecked; Set-Vis $ui.VerBox (-not $r); Set-Vis $ui.RepBox $r; if ($r) { Update-Report; return }
    $v = $ver; $ui.VerGo.IsEnabled = [bool]$cat -and -not $job -and -not $looks.verify; $ui.VerSent.IsEnabled = -not $send
    $ui.VerMsg.Text = if (-not $cat) { Get-Need } elseif ($v) { "The PACS has every image of $(N $v.Complete) of $(Plural $v.Rows.Count $(if ($verOnly) { 'sent study' } else { 'study' }))." + $(if ($v.Unsure) { " For $(N $v.Unsure) the number matches, the images are not compared." }) + $(if ($v.Missing) { " $(N $v.Missing) $(if ($v.Missing -eq 1) { 'has' } else { 'have' }) missing images." }) + $(if ($v.Absent) { " $(N $v.Absent) $(if ($v.Absent -eq 1) { 'is' } else { 'are' }) not in the PACS at all." }) + $(if ($v.Failed) { " $(N $v.Failed) could not be checked." }) + $(if ($state -and $state.KeptCount) { " $(Plural $state.KeptCount 'corrected image'): the PACS kept its old version, or may have." }) + $(if ($v.Stop) { ' Stopped before the end.' } elseif ($v.Missing + $v.Absent) { ' Send them again under Report.' }) } else { '' }
    $k = if ($v) { "$($v.GetHashCode()) $($ui.VerShow.SelectedIndex)" } else { '' }; if ($k -ne $script:verShown) { $script:verShown = $k; Set-Rows $ui.VerGrid $(if ($v) { if ($ui.VerShow.SelectedIndex) { , $v.Rows } else { , $verDiff } }) }
}
$ui.VerShow.Add_SelectionChanged({ Update-Page }); $ui.VerTab.Add_Checked({ Update-Page }); $ui.RepTab.Add_Checked({ $script:repKey = ''; Update-Page })
# files: null = the clinics that are chosen under Send
function Start-Compare($Files) {
    Save-Aes; try { $t = Get-Target } catch { Show-Error $_.Exception.Message; return }; if (-not (Confirm-Pacs $null)) { return }; $l = $board.ToSend($cfg.one, $cfg.rae.Trim()); $only = [bool]$Files -or [bool]$send -or [bool]$ui.VerSent.IsChecked
    if (-not $Files) { if (-not $l.Images) { Show-Error 'There is nothing to compare. Choose clinics and AE titles under Send first.'; return }; if ($only -and -not $l.Sent) { Show-Error 'Nothing has been sent yet.'; return }; $Files = $cat.For($l.Names) }
    $script:verOnlyNew = $only; Start-Work (New-Object Dm.VerifyJob($t, $Files, $l.Ae, $cfg.rae.Trim(), $board.Map, $only)) { param($j) if (-not $j.Rows.Count) { if (-not $j.Stop) { Show-Error 'There was nothing to compare.' }; return }
        $script:verNew = $j; $script:verOnly = $script:verOnlyNew; Write-AppLog 'info' "Compared: $(N $j.Complete) complete, $(N $j.Missing) with missing images, $(N $j.Absent) not in the PACS"; Start-Look 'verify' (New-Object Dm.DiffJob($j)) { param($d) $script:ver = $script:verNew; $script:verNew = $null; $script:verDiff = $d.Diff; Update-Page } }
}
$ui.VerGo.Add_Click({ Start-Compare $null })
function Select-Save([string]$Name, [string]$Fmt) { $f = @{ xlsx = 'Excel (*.xlsx)|*.xlsx'; csv = 'CSV (*.csv)|*.csv'; json = 'JSON (*.json)|*.json'; txt = 'Text (*.txt)|*.txt' }; $d = New-Object Microsoft.Win32.SaveFileDialog; $k = $Fmt.Split(','); $d.FileName = "$Name.$($k[0])"; $d.Filter = ($k | ForEach-Object { $f[$_] }) -join '|'; $x = Get-ExportDir; if ($x) { $d.InitialDirectory = $x }; if (-not $d.ShowDialog($win)) { return '' }; if ($cfg.mode -ne 'open' -and $cfg.dicom -and (Wait-For ([Dm.Away]::In([Dm.Win]::Parent($d.FileName), $cfg.dicom)))) { Show-Error 'The DICOM folder is only read. Choose another folder.'; return '' }; $d.FileName }

# ---------------------------------------------------------------- report. The numbers are put together in the background, at most once a second
$rep = New-Object Dm.ReportBoard; $repKey = ''; $repAt = [DateTime]::MinValue; $repClinic = ''; $repBadKey = ''; $repBad = $null; $repBack = $null; $repFind = $false; $repWide = $null
$ui.RepClin.ItemsSource = $rep.Clinics; $ui.RepTodo.ItemsSource = $rep.Todo; $ui.RepLog.ItemsSource = $rep.Deeds; $ui.RepShow.SelectedIndex = 0; $ui.RepBad.Add_Sorting({ $_.Handled = $true; Start-Order $ui.RepBad $_.Column })
function Get-PacsText { @($nodeRows | Where-Object Host | ForEach-Object { "$($_.Host):$($_.Port)" }) -join ', ' }
function Clear-Report { $rep.Clear(); $script:repKey = ''; $script:repBadKey = ''; $script:repBad = $null; $script:repBack = $null; $script:repClinic = ''; $script:repFind = $false; Set-Rows $ui.RepBad $null }
function New-ReportView { New-Object Dm.ReportView($cat, $state, $board, $cfg.one, $cfg.rae.Trim()) }
function Read-Report {
    if (-not $state -or $looks.report) { return }; $k = "$catV $($state.Rep.Changes) $($state.Rep.Problem) $($state.SentCount) $($board.Version) $($cfg.one) $($cfg.rae)"; $now = [DateTime]::UtcNow; if ($k -eq $repKey -and -not ($send -or $job)) { return }; if ($repKey -and ($now - $repAt).TotalMilliseconds -lt 900) { return }
    $script:repKey = $k; $script:repAt = $now; Start-Look 'report' (New-ReportView) { param($v) Edit-Rows $ui.RepClin { $rep.Show($v) }; Update-Page }
}
# The studies that are wrong, read again when the PACS has answered something new
function Read-Wrong { if (-not $cat -or -not $state) { return }; $k = "$catV $($state.Rep.Changes) $repClinic $($cfg.one)"; if ($k -eq $repBadKey -or $looks.wrong -or ($job -is [Dm.VerifyJob] -and $repBad)) { return }; $script:repBadKey = $k; Start-Look 'wrong' (New-Object Dm.WrongJob($cat, $board, $cfg.one, $repClinic)) { param($w) $script:repBad = $w; Edit-Rows $ui.RepBad { Set-Rows $ui.RepBad $w.Rows }; Update-Page } }
# Everything beside each other when there is room, otherwise one list at a time. The lists take the height that is left
function Set-ReportShape {
    $w = $ui.RepGrid.ActualWidth; if ($w -lt 100) { return }; $wide = $w -ge 1200; $ui.RepTodo.Tag = if ($wide) { 2 } else { 4 }; $k = $ui.RepClin.Columns; $v = @($(if ($w -ge 640) { 'Visible' } else { 'Collapsed' }), $(if ($w -ge 720) { 'Visible' } else { 'Collapsed' })); if ("$($k[1].Visibility) $($k[4].Visibility)" -ne "$v") { $k[1].Visibility = $v[0]; $k[4].Visibility = $v[1]; [void]$win.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::Loaded, [Action] { foreach ($i in 0, 7) { $x = $ui.RepClin.Columns[$i].Width.Value; $ui.RepClin.Columns[$i].Width = 1; $ui.RepClin.Columns[$i].Width = New-Object Windows.Controls.DataGridLength($x, 'Star') } }) };   # the grid only shares out the width again after the new layout
    if ($wide -eq $repWide) { return }; $script:repWide = $wide
    $c = $ui.RepGrid.ColumnDefinitions; $c[0].Width = if ($wide) { New-Object Windows.GridLength 540 } else { New-Object Windows.GridLength(1, 'Star') }; $c[1].Width = if ($wide) { New-Object Windows.GridLength(1, 'Star') } else { New-Object Windows.GridLength 0 }
    [Windows.Controls.Grid]::SetColumn($ui.RepMain, [int]$wide); [Windows.Controls.Grid]::SetRow($ui.RepMain, [int](-not $wide)); [Windows.Controls.Grid]::SetRowSpan($ui.RepMain, 1 + [int]$wide); $ui.RepTop.Margin = if ($wide) { '0,0,20,0' } else { '0' }
    if ($ui.RepLog.Parent -is [Windows.Controls.Panel]) { $ui.RepLog.Parent.Children.Remove($ui.RepLog) } else { $ui.RepLog.Parent.Child = $null }; if ($wide) { $ui.RepOldPlace.Child = $ui.RepLog } else { [void]$ui.RepPlace.Children.Add($ui.RepLog) }; Set-Vis $ui.RepOld $wide; $ui.RepShow.Items[2].Visibility = if ($wide) { 'Collapsed' } else { 'Visible' }; if ($wide -and $ui.RepShow.SelectedIndex -eq 2) { $ui.RepShow.SelectedIndex = 0 }; Update-Page
}
$ui.RepGrid.Add_SizeChanged({ Set-ReportShape })
function Update-Report {
    Read-Report; $v = $rep.Last; $i = $ui.RepShow.SelectedIndex; Set-Vis $ui.RepMain ($rep.Clinics.Count -gt 0 -or $rep.Deeds.Count -gt 0); Set-Vis $ui.RepClin ($i -eq 0 -and $rep.Clinics.Count -gt 0); Set-Vis $ui.RepStud ($i -eq 1); Set-Vis $ui.RepLog ($repWide -or $i -eq 2); if ($i -eq 1) { Read-Wrong }
    $ui.RepHead.Text = if (-not $cat -and $job) { Get-Need } elseif ($v) { $v.Head } else { 'Counting...' }; Set-Ink $ui.RepHead $(if ($v) { @{ bad = 'Err'; warn = 'Warn'; ok = 'Good' }[$v.Level] } else { 'Ink' }); $ui.RepMore.Text = if ($v) { $v.More } else { '' }; $ui.RepHead.ToolTip = "$($cfg.dicom)`n$(Get-PacsText)"
    $ui.RepWhat.Text = if ($i -eq 1 -and $repBad) { "$(Plural $repBad.Rows.Count 'study'), $(Plural $repBad.Images 'image')$(if ($repClinic) { " in $repClinic" })" } else { '' }; Set-Vis $ui.RepAll ($i -eq 1 -and [bool]$repClinic)
    $n = if ($repBad) { $repBad.Rows.Count } else { 0 }; Set-Vis $ui.RepBad ($n -gt 0); Set-Vis $ui.RepNone ($n -eq 0); $ui.RepNone.Text = if ($v -and -not $v.Any) { 'Not checked yet. Compare with the PACS first.' } elseif (-not $repBad) { 'Finding the studies...' } else { 'Everything that has been compared is in the PACS.' }
    $go = if ($v) { $v.Next } else { '' }; Set-Vis $ui.RepGo ([bool]$go); $ui.RepGo.Content = @{ missing = "Send $(if ($v) { Plural $v.All.Wrong 'image' }) again..."; unsent = 'Continue to Send'; unchecked = 'Compare with the PACS'; Scan = 'Continue to Scan'; twin = 'Show the files' }[$go]; $ui.RepGo.IsEnabled = -not $job -and (-not $send -or $go -ne 'missing'); $ui.RepSave.IsEnabled = [bool]$cat -and [bool]$v -and -not $job; $ui.RepMsg.Text = if ($v -and $v.Note) { $v.Note } else { '' }
}
$ui.RepShow.Add_SelectionChanged({ if ($ui.RepShow.SelectedIndex -ne 1) { $script:repClinic = '' }; Update-Page }); $ui.RepAll.Add_Click({ $script:repClinic = ''; Update-Page })
# A clinic with something wrong opens its studies
$ui.RepClin.Add_SelectionChanged({ $r = $ui.RepClin.SelectedItem; if ($r -and $r.Wrong -gt 0) { $script:repClinic = if ($r.Total -or $cfg.one) { '' } else { $r.Name }; $ui.RepClin.SelectedItem = $null; $ui.RepShow.SelectedIndex = 1 } })
function Open-Todo([string]$Key) {
    switch ($Key) { 'missing' { if ($rep.Last.Any) { $script:repClinic = ''; $ui.RepShow.SelectedIndex = 1 } else { $ui.VerTab.IsChecked = $true } } 'unchecked' { $ui.VerTab.IsChecked = $true } { $_ -in 'held', 'kept', 'replaced' } { Show-Page 'Send' } 'unsent' { Show-Page 'Send'; if ($board.Sum($cfg.one)[2]) { $script:sendFiles = $true; Update-Page } } 'clinic' { Show-Page 'Clinics' } 'Scan' { Show-Page 'Scan' } default { if ($filePage[$Key]) { Show-Files $Key } else { Show-Page 'Problem' } } }
}
$ui.RepTodo.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) Open-Todo "$($e.OriginalSource.Tag)" })
$ui.RepGo.Add_Click({ switch ($rep.Last.Next) { 'missing' { Start-Again } 'unchecked' { Start-Compare $null } 'unsent' { Show-Page 'Send' } default { Open-Todo $_ } } })

# Sends what is missing or different and compares those studies again. When it is interrupted the images are simply not sent, and Send continues with them
function Start-Again {
    try { [void](Get-Target) } catch { Show-Error $_.Exception.Message; return }; if (-not (Confirm-Pacs $null)) { return }; if ($state.Problem) { Show-Error "$($state.Problem.TrimEnd('.'))."; return }
    Start-Work (New-Object Dm.WrongJob($cat, $board, $cfg.one, $null)) { param($w) if ($w.Stop) { return }; if (-not $w.Rows.Count) { $script:repKey = ''; Update-Page; return }; $script:repNext = $w; Show-Ask "Send $(Plural $w.Images 'image') again?" @("$(Plural $w.Rows.Count 'study') with missing or different images. They are sent to $(Get-PacsText).", 'When that is done the program compares them with the PACS by itself.') 'Send again' {
            if ($send) { return '!Images are being sent already. Wait until that is done.' }; if ($helper) { return "!This computer helps $($helper.MainName) now. Choose Leave under Several computers first." }; Start-Work (New-Object Dm.ForgetJob($state, $script:repNext.Rows)) { param($j) $w = $script:repNext; $script:repNext = $null; if ($j.Stop) { Update-Progress; return }; $l = $board.ToSend($cfg.one, $cfg.rae.Trim()); Update-Progress; $script:repBack = $w.Again
                Start-Sender (New-Sending (Get-Target) ([Dm.WrongJob]::Files($w.Rows)) $l $true) 'Send again' $w.Images }
        } }
}
# Starts a sending of chosen images and notes it in the report. What: 'Send again' or 'Trial round'
function Start-Sender($s, [string]$What, [long]$Images) { $script:nodesAt = 0; $script:sendMeter = New-Object Dm.Meter; $script:keptAt = $state.KeptCount; [void]$state.Rep.Begin($s, $What, (Get-PacsText)); $script:sendBytes = 0; Write-AppLog 'info' "${What}: $(N $Images) images to $(Get-PacsText)"; $script:send = $s; Start-Follow $s; [void]$s.Start(); Update-Bar; Update-Page }
# After a sending. What was sent again is compared at once
function Complete-Report($s) { $l = $script:repBack; $script:repBack = $null; if ($l -and -not $s.Error -and -not $s.Stop -and -not $job -and $s.Done -gt $s.Failed) { Start-Compare $l } }

foreach ($k in @('RepShow', 'List to show'), @('RepClin', 'Clinics'), @('RepBad', 'Studies that are missing or different'), @('RepLog', 'What has been done')) { [Windows.Automation.AutomationProperties]::SetName($ui[$k[0]], $k[1]) }

# ---- save. Patient IDs only when it is ticked
$ui.RepSave.Add_Click({ $script:repIds = New-Object Windows.Controls.CheckBox; $repIds.Content = 'Include patient ID and date of studies that are wrong'; $repIds.Margin = '0,4,0,4'
        Show-Ask 'Save the report' @('Totals, clinics, what is left to put right, studies that are missing or different, and what has been done.', $repIds) 'Choose where...' { $f = Select-Save 'report' 'xlsx,csv'; if (-not $f) { return '!Choose a file, or press Cancel.' }; Save-Report $f ([bool]$repIds.IsChecked) } })
function Save-Report([string]$File, [bool]$Ids) { $script:repFile = $File; Start-Work (New-Object Dm.ReportSave((New-ReportView), (New-Object Dm.WrongJob($cat, $board, $cfg.one, $null)), $File, $(if ($File -like '*.csv') { 'csv' } else { 'xlsx' }), $cfg.dicom, (Get-PacsText), $Ids)) { param($j) if ($j.Stop) { return }; Write-AppLog 'info' "Report saved: $script:repFile"; Show-Ask 'The report is saved' @($script:repFile) 'OK' $null } }
