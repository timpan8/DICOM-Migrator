# ---------------------------------------------------------------- Settings, Index database: no database, the built-in one (a file) or SQL Server. It gets the list of files, what has been sent, tags and settings
# The files on this computer are always what the program works with. $sql (Dm.SqlFollow) copies them in the background, so nothing waits for the database
$sqlDirty = $true; $sqlFix = $null; $sqlSeen = 0; $sqlLost = $false; $sqlStops = 0; $sqlShow = if ($cfg.sqlon) { [int]$cfg.sqlkind } else { 0 }; $sqlFrom = $null; $sqlOffer = ''; $sqlOfferOf = ''; $sqlSize = 0L; $sqlSizeAt = [DateTime]::MinValue;   # sqlShow: 0 none, 1 built-in, 2 SQL Server $sqlTest = $null; $sqlOk = ''; $sqlPw = 0; $sqlArch = $null; $sqlKeyBad = $false; $sqlDead = $false
$SqlKey = [IO.Path]::Combine($DataDir, 'sql.key')
# The password can only be read by the same Windows user on the same computer. It is never in the settings, the log or the script
function Read-SqlKey { try { if ([IO.File]::Exists($SqlKey)) { $s = [IO.File]::ReadAllText($SqlKey).Trim() | ConvertTo-SecureString -ErrorAction Stop; $s.MakeReadOnly(); return $s } } catch { }; $null }
function Save-SqlKey($s) { if ($s -and $s.Length) { [IO.File]::WriteAllText($SqlKey, ($s | ConvertFrom-SecureString)) } elseif ([IO.File]::Exists($SqlKey)) { [IO.File]::Delete($SqlKey) } }
function Get-SqlPw { if ($ui.SqPw.SecurePassword.Length) { $s = $ui.SqPw.SecurePassword.Copy(); $s.MakeReadOnly(); $s } else { Read-SqlKey } }
function Get-SqlFile { if ($cfg.sqlfile) { $cfg.sqlfile } else { [IO.Path]::Combine($DataDir, 'database', 'DICOM-Migrator.db') } }
function Get-SqlName([int]$Kind = $cfg.sqlkind) { if ($Kind -eq 1) { 'The built-in database' } else { 'SQL Server' } }
function New-SqlAt([int]$Kind = $cfg.sqlkind) { $a = New-Object Dm.SqlAt; if ($Kind -eq 1) { $a.File = Get-SqlFile; return $a }; $a.Server = $cfg.sqlsrv.Trim(); $a.Database = $cfg.sqldb.Trim(); $a.Encrypt = $cfg.sqlenc; $a.Trust = $cfg.sqltrust; if ($cfg.sqlauth -eq 1) { $a.User = $cfg.sqluser.Trim(); $a.Password = Get-SqlPw }; $a }
function Get-SqlBad($a) { if ($cfg.sqlauth -eq 1 -and -not $a.User) { 'Fill in the name of the account.' } else { $a.Bad() } }
function Get-SqlMark { @($cfg.sqlsrv.Trim(), $cfg.sqldb.Trim(), $cfg.sqlauth, $cfg.sqluser.Trim(), $cfg.sqlenc, $cfg.sqltrust, $sqlPw) -join '|' }
# These two are other ones in the tests, where there is no server
function New-SqlFollow($At, $Pacs) { New-Object Dm.SqlFollow($At, $DataDir, (Get-Home), $cfg.dicom, $state, $cat, $Pacs) }
# For jobs that can use the saved tags of the open archive. $null when there are none
function Get-TagAsk { if ($cfg.sqlon -and $cfg.sqltags -and $cfg.dicom -and -not $sqlKeyBad) { New-Object Dm.TagAsk((New-SqlAt), (Get-Home), $cfg.dicom) } }
function New-SqlFetch([string]$Id, [string]$Path) { New-Object Dm.SqlFetch((New-SqlAt), $Id, (Get-Home $Path), $Path) }
function Start-Sql {
    if (-not $cfg.sqlon -or $sql -or -not $state) { return }; $a = New-SqlAt; $script:sqlKeyBad = $cfg.sqlkind -eq 2 -and $cfg.sqlauth -eq 1 -and -not $a.Password
    if ($sqlKeyBad) { Write-AppLog 'warn' 'Database: the password cannot be read here. Write it again under Settings, Index database'; return }
    $l = New-Object 'Collections.Generic.List[Dm.SqlPacs]'; foreach ($p in @($cfg.servers) + @($cfg.known)) { $x = New-Object Dm.SqlPacs; $x.Id = "$(Get-Field $p 'id')"; $x.Name = "$(Get-Field $p 'name')"; $x.At = "$(Get-Field $p 'at')"; if ($x.Id -and -not $l.Exists({ param($y) $y.Id -ceq $x.Id })) { $l.Add($x) } }
    try { $script:sql = New-SqlFollow $a $l } catch { $script:sqlDead = $true; Write-AppLog 'error' "Database: $($_.Exception.GetBaseException().Message)"; return }
    $sql.AllTags = [bool]$cfg.sqltags; $sql.From = $sqlFrom; $script:sqlFrom = $null; $script:sqlDirty = $true; $script:sqlSeen = 0; $script:sqlLost = $false; $script:sqlStops = 0
}
function Stop-Sql { if (-not $sql) { return }; $s = $sql; $script:sql = $null; [void](Wait-For (New-Object Dm.SqlBye $s) 5); $x = ''; while ($s.Log.TryDequeue([ref]$x)) { $i = $x.IndexOf('|'); Write-AppLog $x.Substring(0, $i) $x.Substring($i + 1) } }
# The corrections of this archive as text. Which scan has been checked is left out: it says something about this computer only. So is a yes to patients that become one: every computer asks
function Get-SqlRules { $t = "end`r`n"; $f = Get-FixFile; try { if ($fixes -and $fixes.Any -and $cfg.work -and [IO.File]::Exists($f)) { $t = [IO.File]::ReadAllText($f) -replace '(?m)^(seen|joined)\t.*\r?\n', '' } } catch { }; $t }
# Corrections from another computer go on top of the ones here. All files are then checked against them before anything is sent
function Set-SqlRules([string]$Text) {
    $t = [IO.Path]::GetTempFileName(); try { [IO.File]::WriteAllText($t, $Text); $n = [Dm.Fixes]::Load($t) } finally { [IO.File]::Delete($t) }; if (-not $n -or -not $n.Any) { return }; $n.Joined.Clear()
    $f = [Dm.Fixes]::Join($fixes, $n); if ($cfg.work) { $f.Save((Get-FixFile)) }; $script:fixes = $f; $script:edit = $null
}
# Everything that can be exported, except folders, which belong to one computer. Passwords are never there
function Get-SqlSettings { Get-ExportText @($parts.Keys | Where-Object { $_ -ne 'access' -and $_ -ne 'storage' -and (Get-PartCount $_) }) }
# Clinic names that are split by device. Without them images could go to the wrong clinic
function Get-SqlSplits { if ($splits) { $splits.Links = $board.Parts(); $splits.Pack() } else { (New-Object Dm.Splits).Pack() } }
# The database is not used any more, or another one is. What stops the sending now stays until it has been read there, or the user says yes to go on without it
function Save-SqlStop { if (-not $cfg.dicom -or -not (Test-SqlSend)) { return }; [Dm.SqlFollow]::Keep((Get-Home)); Write-AppLog 'warn' 'Database: nothing is sent until you choose to go on without what other computers have saved. Send asks about it' }
# What another computer holds is read but not used yet. The archive is opened again, and then it is
function Use-SqlHolds { if ($job -or $send -or -not $cfg.dicom -or -not $state -or ($sql -and $sql.HasNews) -or -not [Dm.SqlFollow]::Waits((Get-Home))) { return $false }; Write-AppLog 'info' 'Database: what another computer holds is used from now on'; Open-Data; $true }
# Once a second
function Update-Sql {
    if ($sqlOffer -and -not $job -and -not $send -and $ui.Ask.Visibility -ne 'Visible') { $t = $sqlOffer; $script:sqlOffer = ''; Show-Import "$sqlOfferOf (saved in the database)" $t }
    if (-not $sql -and $cfg.sqlon -and $state -and -not $job -and -not $sqlKeyBad -and -not $sqlDead) { Start-Sql }   # opening an archive from the database did not work
    if (-not $sql) { if (Use-SqlHolds) { return }; if ($page -eq 'Settings' -and $sqlTest -and $ui.StStorage.IsChecked) { Update-Storage }; return }
    $x = ''; while ($sql -and $sql.Log.TryDequeue([ref]$x)) { $i = $x.IndexOf('|'); Write-AppLog $x.Substring(0, $i) $x.Substring($i + 1) }
    if ($cat -and -not [object]::ReferenceEquals($sql.Cat, $cat)) { $sql.Cat = $cat }; $sql.Busy = [bool]($job -or $send); $sql.AllTags = [bool]$cfg.sqltags
    if ($sql.LostIt -and -not $sqlLost) { $script:sqlLost = $true; $s = Get-Sending; if ($s) { $s.Stop = $true; $s.Paused = $false }; if ($s) { Show-Ask 'Another computer has taken over this archive' @('Sending has stopped here, so no image is sent twice. Images that were on their way are finished and noted.', 'See Settings, Index database.') 'OK' $null } } elseif (-not $sql.LostIt) { $script:sqlLost = $false }
    # News that came while images are sent: some of them may be held now, sent already or get another clinic
    if ($sql.Stops -ne $sqlStops) { $script:sqlStops = $sql.Stops; $s = Get-Sending; if ($s -and -not $s.Stop) { $s.Stop = $true; $s.Paused = $false; Write-AppLog 'warn' 'Database: sending has stopped, because of news from another computer'; Show-Ask 'Sending has stopped' @($(if ($sql.Phase -eq 'wait') { "$($sql.Holder) works with this archive now." } elseif ($sql.Harm) { "$($sql.Harm)." } else { 'Another computer has sent, held or changed something in this archive. It is used here now.' }), 'Images that were on their way are finished and noted. Look at the page Send before you start again.') 'OK' $null } }
    if (-not $job -and -not $send) {
        $l = $null; $a = $null; $o = $null
        if ($sql.Took([ref]$l, [ref]$a, [ref]$o)) {
            $p = $sql.GotSplits; $sql.GotSplits = $null; if ($p) { try { $n = [Dm.Splits]::Parse((Get-Home), $p, 'the database'); if ($splitSaver) { [void]$splitSaver.Wait(5000) }; $n.Save(); Set-Splits $n } catch { Write-AppLog 'error' "Database: the split clinic names of another computer could not be used: $($_.Exception.GetBaseException().Message)"; Show-Fail 'Split clinic names from another computer could not be used' 'Nothing is sent, because images could get the wrong clinic.'; $script:sqlRulesBad = $true } }
            foreach ($k in $l.Keys) { if ($l[$k]) { $board.Links[$k] = $l[$k] } else { [void]$board.Links.Remove($k) } }; foreach ($k in $a.Keys) { if ($a[$k]) { $board.Aes[$k] = $a[$k] } else { [void]$board.Aes.Remove($k) }; if ($o.Contains($k)) { [void]$board.Off.Add($k) } else { [void]$board.Off.Remove($k) } }
            $r = $sql.GotRules; $sql.GotRules = $null; if ($r) { try { Set-SqlRules $r } catch { Write-AppLog 'error' "Database: the corrections of another computer could not be used: $($_.Exception.GetBaseException().Message)"; Show-Fail 'Corrections from another computer could not be used' $_.Exception.GetBaseException().Message; $script:sqlRulesBad = $true } }
            Save-Config; Save-Splits; $script:edit = $null; $sql.Release(); if ($cat) { Set-Names }
        }
    }
    if (Use-SqlHolds) { return }
    if (($sqlDirty -or -not [object]::ReferenceEquals($sqlFix, $fixes)) -and -not $sqlRulesBad) { $script:sqlDirty = $false; $script:sqlFix = $fixes; $sql.Lists((New-Object 'Collections.Generic.Dictionary[string,string]' $board.Links, ([StringComparer]::Ordinal)), (New-Object 'Collections.Generic.Dictionary[string,string]' $board.Aes, ([StringComparer]::Ordinal)), $board.Off, (Get-SqlRules), (Get-SqlSplits)); try { $sql.Settings = Get-SqlSettings } catch { Write-AppLog 'warn' "Database: the settings could not be saved: $($_.Exception.GetBaseException().Message)" } }
    if ($sql.Changed -ne $sqlSeen) { $script:sqlSeen = $sql.Changed; Update-Progress; Update-Page }
    if ($page -eq 'Settings' -and $ui.StStorage.IsChecked) { Update-Storage }
}
$sqlRulesBad = $false

# ---- before anything is sent. '' when it may start
# What sends images to a PACS now, or nothing
function Get-Sending { if ($send) { $send } elseif ($job -is [Dm.Trial] -or ($job -is [Dm.CloneJob] -and $job.Sends) -or ($job -is [Dm.RelayJob] -and -not $relay.Plan.Files)) { $job } }
function Test-SqlSend {
    if ($sql -and $sql.Harm) { return "$($sql.Harm). Nothing is sent before you have chosen what to do." }; $n = if ($sql) { $sql.Stops }
    if (Test-SqlFresh) { return 'What other computers have sent or hold in this archive has not been read from the database. Nothing is sent before that. See Settings, Index database.' }
    if ($cfg.dicom -and [Dm.SqlFollow]::Waits((Get-Home))) { return 'What another computer holds is taken over now. Try again in a moment.' }
    if (-not $sql) { return '' }; if ($sqlRulesBad) { return 'The corrections or split clinic names from another computer could not be read, so images could be sent wrong. See the log.' }; $h = $false; $who = $sql.MaySend([ref]$h)
    if ($h) { "$who works with this archive now, so nothing is sent from here." } elseif ($who) { 'The program is reading from the database what other computers have sent. Try again in a moment.' } else { if (-not (Get-Sending)) { $script:sqlStops = $n }; '' }
}
# The database may be gone for good. Then the user can go on with only what is here, after a question
function Test-SqlFresh { [bool]($cfg.dicom -and $state -and (-not $sql -or $sql.Problem -or $sql.Unread) -and [Dm.SqlFollow]::IsFresh((Get-Home))) }
function Request-Alone {
    Show-Ask 'Go on without the database?' @('Not everything that other computers have saved could be read from the database. This may not be known here:', "- which images have been sent already. They may be sent again`n- which images were corrected on the other computer. They are sent as they are in the files`n- clinic links, split clinic names and AE titles that were made there. Images can be sent to the wrong clinic`n- images that are held there, for example by Anonymise, and choices and repairs that were made there later`n- if another computer sends from this archive now", 'What is on this computer is used. Images that are held here are still held.', 'Choose this only if it cannot be read from the database. Look at Clinics and Send before you start.') 'Go on without it' {
        if (-not (Test-SqlFresh)) { return }; try { [Dm.SqlFollow]::Alone((Get-Home), $sql) } catch { return "!This could not be saved: $($_.Exception.GetBaseException().Message)" }
        Write-AppLog 'warn' "Database: the user chose to go on without what other computers have saved for $($cfg.dicom). Images may be sent again, and corrections made there are not known here"; Update-Page
    }
}
$ui.SqAlone.Add_Click({ Request-Alone })
function Confirm-Sql { $q = Test-SqlSend; if (-not $q) { return $true }; if (Test-SqlFresh) { Show-Ask 'Nothing is sent yet' @($q) 'Go on without the database...' { Request-Alone }; return $false }; if ($sql -and $sql.Phase -eq 'wait') { Request-TakeOver } else { Show-Error $q }; $false }
function Get-SqlCheck { if ($cfg.sqlon -and (-not $sql -or $sql.Problem)) { New-Object Dm.Check((Get-SqlName), "Does not answer. The images are sent anyway, and the rest is copied later. If another computer uses this archive, make sure that it does not send now", 'warn') } }
function Request-TakeOver { $w = $sql.Holder; Show-Ask "$w works with this archive" @("Two computers must not send the same images at the same time, so nothing is sent from here.", "Close the program on $w first. Then this computer gets the archive by itself within two minutes.", "Take over only if you know that $w is not sending. If it is, it stops.") 'Take over' { if (-not $sql) { return }; $sql.TakeOver(); Write-AppLog 'warn' "Database: this archive was taken over from $($sql.Holder)"; Update-Page } }

# ---- the page
$ui.SqSteps.ItemTemplate = $ui.TrSteps.ItemTemplate
function Show-SqlForm { $b = $script:busyUi; $script:busyUi = $true; try { $ui.SqSrv.Text = $cfg.sqlsrv; $ui.SqDb.Text = $cfg.sqldb; $ui.SqAuth.SelectedIndex = $cfg.sqlauth; $ui.SqUser.Text = $cfg.sqluser; $ui.SqEnc.IsChecked = $cfg.sqlenc; $ui.SqTrust.IsChecked = $cfg.sqltrust; $ui.SqWhere.SelectedIndex = $sqlShow; $ui.SqTags.IsChecked = $cfg.sqltags } finally { $script:busyUi = $b } }
function Save-SqlForm { if ($script:busyUi) { return }; $cfg.sqlsrv = $ui.SqSrv.Text; $cfg.sqldb = $ui.SqDb.Text; $cfg.sqlauth = [Math]::Max(0, $ui.SqAuth.SelectedIndex); $cfg.sqluser = $ui.SqUser.Text; $cfg.sqlenc = [bool]$ui.SqEnc.IsChecked; $cfg.sqltrust = [bool]$ui.SqTrust.IsChecked; Save-Config; Update-Page }
function Get-SqlNeed {
    $n = @($cfg.servers).Count; $e = if ($cat) { "This archive needs about $(Size ([Dm.SqlText]::Estimate($cat, $n, $cfg.sqltags, $false)))." } else { 'About half a GB for each million images, and more with several PACS.' }
    "SQL Server 2012 or newer. The free Express edition works, but holds 10 GB at most. $e`n`nAn empty database of its own, and an account that may read, write and make tables in it.`n`nTCP/IP turned on in SQL Server, and a way through the firewall to its port, often 1433.`n`nThe database holds names of owners and animals and other patient data. Give access only to those who may see it, keep the server encrypted and take backups. The DICOM files themselves are never copied there."
}
function Get-SqlState {   # icon, colour, head, text, button
    if (-not $sql) { if ($sqlKeyBad) { return 0xE7BA, 'Warn', 'Write the password again', 'It is saved so that only the same Windows user on the same computer can read it.', 'Change...' }; return 0xE946, 'Mut', 'Waiting', 'It starts when a DICOM folder is open.', '' }
    $lite = $cfg.sqlkind -eq 1; $at = if ($sql.Last -gt [DateTime]::MinValue) { "Last saved $($sql.Last.ToLocalTime().ToString('yyyy-MM-dd HH:mm'))." } else { '' }; $p = $sql.Phase; $s = if ($lite) { "$(Size $sqlSize) on this computer" } else { "$($cfg.sqldb.Trim()) on $($cfg.sqlsrv.Trim())" }
    if ($sql.Problem) { return 0xE7BA, 'Warn', $(if ($lite) { 'The database cannot be used now' } else { 'SQL Server does not answer' }), "$($sql.Problem.TrimEnd('.')). The work goes on as usual, and the rest is saved by itself when it works again. $at".Trim(), 'Try now' }
    if ($p -eq 'wait') { return 0xE72E, 'Warn', "$($sql.Holder) works with this archive", 'Nothing is sent or saved from here until that computer has closed the archive.', 'Take over...' }
    if ($sql.Harm) { return 0xE7BA, 'Warn', 'Something in the database is damaged', "$($sql.Harm). Nothing is sent, and nothing there is replaced, before you have chosen what to do.", '' }
    if ($sql.Unread) { return 0xE7BA, 'Warn', 'Nothing is sent from here yet', 'What other computers have sent or hold was not read from the database that was used before.', '' }
    if ($p -eq 'follow' -and [Dm.Scanner]::Scans) { return 0xE895, 'Acc', 'Waits for the scan', 'What it finds is saved when it is done, so the scan is not slowed down.', '' }
    if ($p -eq 'follow' -and $sql.Behind) { return 0xE895, 'Acc', 'Saving what the scan found', 'You can go on working and close the program. It continues the next time.', '' }
    if ($p -eq 'follow') { $t = if ($cfg.sqltags -and $sql.TagsAt -lt $sql.TagsOf -and -not $sql.IdsDone) { " All tags: $(N $sql.TagsAt) of $(Plural $sql.TagsOf 'file') are read." } else { '' }; return 0xE73E, 'Good', 'Everything is saved', "$s. New changes are saved within a few seconds. $at$t".Trim(), '' }
    if ($p -eq 'copy') { $t = $sql.Total; return 0xE895, 'Acc', 'Saving what is already done', "$(if ($t -gt 0) { "$(N ([Math]::Min($sql.Done, $t))) of $(Plural $t 'file')" } else { 'What has been sent and corrected goes first' }). You can go on working and close the program. It continues the next time.", '' }
    0xE895, 'Acc', 'Connecting...', $s, ''
}
$sqlMissing = $null
function Update-Storage {
    $on = [bool]$cfg.sqlon; $use = if ($on) { [int]$cfg.sqlkind } else { 0 }; $lite = $sqlShow -eq 1; $srv = $sqlShow -eq 2; $live = $on -and $sqlShow -eq $use
    if (-not $ui.SqSrv.IsKeyboardFocusWithin -and $ui.SqSrv.Text -cne $cfg.sqlsrv -or $ui.SqWhere.SelectedIndex -ne $sqlShow -or $ui.SqAuth.SelectedIndex -lt 0) { Show-SqlForm }
    if ($null -eq $sqlMissing) { $script:sqlMissing = [Dm.SqlLite]::Missing(); $ui.SqItemLite.IsEnabled = -not $sqlMissing; if ($sqlMissing) { $ui.SqItemLite.ToolTip = $sqlMissing } }
    if ($lite -and ([DateTime]::UtcNow - $sqlSizeAt).TotalSeconds -gt 5) { $script:sqlSizeAt = [DateTime]::UtcNow; $script:sqlSize = [Dm.SqlLite]::SizeOf((Get-SqlFile)) }
    $ui.SqWhereD.Text = $(switch ($sqlShow) {
            0 { "The list of files and what has been sent are kept in small files on this computer. With a database you can also search, make reports and look at tags without scanning again.$(if ($sqlMissing) { " $sqlMissing." })" }
            1 { 'One file on this computer. There is nothing to install. For search, reports and looking at tags without scanning again.' }
            2 { 'For several computers: another one can go on with the archive. Sending never waits for the server.' } }) + $(if ($on -and -not $live) { " $(Get-SqlName) is used until you start using this one. What is saved is moved over." })
    Set-Vis $ui.SqLive $live; Set-Vis $ui.SqForm ($srv -and -not $live); Set-Vis $ui.SqLiteB $lite; Set-Vis $ui.SqTagB ($sqlShow -gt 0); Set-Vis $ui.SqNeedF $srv; Set-Vis $ui.SqArchF $live; Set-Vis $ui.SqStepsB ($srv -and -not $live -and [bool]$sqlTest)
    if ($lite) { $f = Get-SqlFile; $ui.SqFile.Text = [Dm.Many]::Short($f, (Get-PathRoom $(if ($live) { 200 } else { 330 }))); $ui.SqFile.ToolTip = $f; Set-Vis $ui.SqStart (-not $live); $ui.SqStart.IsEnabled = -not $send -and -not $job
        $ui.SqFileD.Text = if ($live) { 'It holds patient data. Other programs that read SQLite can open it.' } elseif ($cat) { "About $(Size ([Dm.SqlText]::Estimate($cat, @($cfg.servers).Count, $cfg.sqltags, $true))) for this archive. It holds patient data. It must be on a disk in this computer." } else { 'About 300 MB for each million images. It holds patient data. It must be on a disk in this computer.' } }
    if ($sqlShow) { $n = if ($cat) { " About $(Size ([Dm.SqlText]::TagSize($cat))) more for this archive." } else { ' About 0.5 GB more for each million images.' }; $ui.SqTagsD.Text = "Then tags can be looked at and exported when the files cannot be reached.$n A scan takes about half a minute longer for each million files. Very long values are cut, and pictures are never saved." }
    if ($live) {
        Set-Vis $ui.SqAlone (Test-SqlFresh); $s = @(Get-SqlState); $ui.SqIcon.Text = [string][char]$s[0]; Set-Ink $ui.SqIcon $s[1]; $ui.SqHead.Text = $s[2]; $ui.SqDo.Text = $s[3]; Set-Vis $ui.SqGo ([bool]$s[4]); $ui.SqGo.Content = $s[4]
        $c = $sql -and $sql.Phase -eq 'copy' -and -not $sql.Problem; Set-Vis $ui.SqBar $c; if ($c) { $ui.SqBar.IsIndeterminate = $sql.Total -le 0; if ($sql.Total -gt 0) { $ui.SqBar.Value = [Math]::Min(1000, 1000.0 * $sql.Done / $sql.Total) } }
    } elseif ($srv) {
        $r = $sqlTest -and $sqlTest.Running; Set-Vis $ui.SqUserP ($ui.SqAuth.SelectedIndex -eq 1); $ui.SqPw.Tag = if (-not $ui.SqPw.SecurePassword.Length -and [IO.File]::Exists($SqlKey)) { 'Saved' } else { '' }; $ui.SqTrust.IsEnabled = $cfg.sqlenc
        if ($sqlTest -and ($r -or $sqlDrawn -ne $sqlTest)) { $ui.SqSteps.Items.Refresh(); $script:sqlDrawn = if ($r) { $null } else { $sqlTest } }   # the list does not see by itself that a step has changed
        $done = $sqlTest -and -not $r -and $sqlOk -ceq (Get-SqlMark); $ok = $done -and $sqlTest.Ok; $ui.SqTest.IsEnabled = -not $r; $ui.SqTest.Style = if ($ok) { $win.Resources[[Windows.Controls.Button]] } else { $win.Resources['Pri'] }; Set-Vis $ui.SqOn $ok; $ui.SqOn.IsEnabled = $ok -and -not $send
        $ui.SqMsg.Text = if ($r) { 'Testing...' } elseif ($ok) { if ($cat) { "It works. $(Plural $cat.Files.Count 'file') and what has been sent are copied in the background, about $(Size ([Dm.SqlText]::Estimate($cat, @($cfg.servers).Count, $cfg.sqltags, $false)))." } else { 'It works.' } } elseif ($done) { 'It does not work yet. See below.' } elseif ($sqlTest) { 'Something was changed. Test again.' } else { 'Nothing is saved in the database by the test.' }
    }
    if ($srv) { $ui.SqNeed.Text = Get-SqlNeed; $t = [Dm.SqlText]::Script($cfg.sqldb, $(if ($cfg.sqlauth -eq 1) { $cfg.sqluser } else { "$env:USERDOMAIN\$env:USERNAME" }), ($cfg.sqlauth -ne 1)); if ($ui.SqScript.Text -cne $t) { $ui.SqScript.Text = $t } }
}
$sqlDrawn = $null
$ui.SqWhere.Add_SelectionChanged({
        if ($script:busyUi) { return }; $w = $ui.SqWhere.SelectedIndex; if ($w -eq $sqlShow -or $w -lt 0) { return }
        if (-not $cfg.sqlon -or $w) { $script:sqlShow = $w; Update-Page; return }; Show-SqlForm; if (Get-Sending) { Show-Error 'Wait until the sending is done, or stop it first.'; return }
        Show-Ask 'Stop using the database?' @('Nothing is lost: everything the program needs to go on is on this computer.', $(if (Test-SqlSend) { 'Nothing can be sent from here now, because of other computers. That stays so. Send asks you before it goes on without what they have saved.' }), $(if ($cfg.sqlkind -eq 1) { "What is saved in $(Get-SqlFile) stays there. Delete the file if it is not needed, because it holds patient data." } else { "What has been copied to $($cfg.sqldb.Trim()) stays there. Delete the database if it is not needed, because it holds patient data." })) 'Stop using it' { Set-Sql 0 }
    })
foreach ($k in 'SqSrv', 'SqDb', 'SqUser') { $ui[$k].Add_TextChanged({ Save-SqlForm }) }; foreach ($k in 'SqEnc', 'SqTrust') { $ui[$k].Add_Click({ Save-SqlForm }) }; $ui.SqAuth.Add_SelectionChanged({ Save-SqlForm }); $ui.SqPw.Add_PasswordChanged({ $script:sqlPw++; if (-not $script:busyUi) { Update-Page } })
$ui.SqTags.Add_Click({ $cfg.sqltags = [bool]$ui.SqTags.IsChecked; Save-Config; Update-Page })
$ui.SqTest.Add_Click({ $a = New-SqlAt 2; $e = Get-SqlBad $a; if ($e) { Show-Error $e; return }; $j = New-Object Dm.SqlTest $a; $script:sqlTest = $j; $script:sqlOk = Get-SqlMark; $ui.SqSteps.ItemsSource = $j.Steps; [void]$j.Start(); Update-Page })
# The file is tried before it is used
function Test-SqlFile { Wait-For (New-Object Dm.SqlTry (New-SqlAt 1)) 35 }
$ui.SqStart.Add_Click({ if ($job -or $send) { return }; $e = (New-SqlAt 1).Bad(); if (-not $e) { $e = Test-SqlFile }; if ($e) { Show-Fail 'The database cannot be used' $e; return }; Set-Sql 1 })
$ui.SqPlace.Add_Click({
        if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $old = Get-SqlFile; $p = Select-Folder 'Where should the database file be?' ([IO.Path]::GetDirectoryName($old)); if (-not $p) { return }; $f = [IO.Path]::Combine($p, 'DICOM-Migrator.db'); if ($f -eq $old) { return }
        if ($cfg.dicom -and @(Get-Clash $p @($cfg.dicom)).Count) { Show-Error 'The database cannot be in the DICOM folder. Choose another one.'; return }; $e = Test-AutoClash $p; if (-not $e) { $e = [Dm.SqlLite]::Place($f) }; if ($e) { Show-Error $e; return }
        $was = $cfg.sqlfile; $from = New-SqlAt 1; $cfg.sqlfile = $f; $e = Test-SqlFile; if ($e) { $cfg.sqlfile = $was; Show-Fail 'The database cannot be used' $e; return }
        if ($cfg.sqlon -and $cfg.sqlkind -eq 1) { Save-SqlStop; Stop-Sql; $script:sqlRulesBad = $false; $script:sqlFrom = $from; $script:sqlDead = $false; Start-Sql; Write-AppLog 'info' "Database: moved to $f"; Show-Ask 'The database is in the new place' @("Everything is saved in $f from now on, and what was saved before is copied in the background.", "The old file is still in $old. Delete it when the copy is done, because it holds patient data.") 'OK' $null }; $script:sqlSizeAt = [DateTime]::MinValue; Save-Config -Now; Update-Page
    })
# 0 none, 1 built-in, 2 SQL Server. Turned on only after a test that worked. What the old one has and the files here do not is moved to the new one
function Set-Sql([int]$Kind) {
    $from = if ($cfg.sqlon -and $Kind -and $Kind -ne $cfg.sqlkind) { New-SqlAt }; if ($cfg.sqlon) { Save-SqlStop; Stop-Sql }
    if ($Kind) { if ($Kind -eq 2) { if ($cfg.sqlauth -eq 1) { Save-SqlKey (Get-SqlPw) } else { Save-SqlKey $null }; $ui.SqPw.Clear() }; $script:sqlRulesBad = $script:sqlDead = $false; $cfg.sqlkind = $Kind; $cfg.sqlon = $true; $script:sqlFrom = $from; Write-AppLog 'info' "Database: used from now on, $((New-SqlAt).Name)"; Start-Sql }
    else { Write-AppLog 'info' 'Database: not used any more'; $cfg.sqlon = $false; $script:sqlKeyBad = $false; $script:sqlRulesBad = $false; $script:sqlTest = $null; $ui.SqSteps.ItemsSource = $null; $ui.SqArchF.IsExpanded = $false }
    $script:sqlShow = $Kind; $script:sqlSizeAt = [DateTime]::MinValue; Save-Config -Now; Update-Page
}
$ui.SqOn.Add_Click({ if ($sqlTest -and $sqlTest.Ok -and $sqlOk -ceq (Get-SqlMark)) { Set-Sql 2 } })
$ui.SqGo.Add_Click({ if (-not $sql) { Set-Sql 0; $script:sqlShow = 2; Update-Page } elseif ($sql.Phase -eq 'wait' -and -not $sql.Problem) { Request-TakeOver } else { $sql.TryNow() } })
$ui.SqCopy.Add_Click({ try { [Windows.Clipboard]::SetText($ui.SqScript.Text); $ui.SqCopy.Content = 'Copied' } catch { Show-Error 'The script could not be copied. Another program uses the clipboard. Try again.' } }); $ui.SqNeedF.Add_Expanded({ $ui.SqCopy.Content = 'Copy the script'; Update-Page })
# Settings from a file: a database is never turned on by them, and another server has to be tested first
function Import-Sql($Before) {
    $k = [int]$cfg.sqlkind; if ($k -lt 1 -or $k -gt 2) { $k = $cfg.sqlkind = [int]$Before.sqlkind }; $srv = [bool]@($Before.Keys | Where-Object { $_ -ne 'sqlkind' -and $_ -ne 'sqltags' -and "$($Before[$_])" -cne "$($cfg[$_])" }).Count
    if ($cfg.sqlon) { $cfg.sqlkind = [int]$Before.sqlkind; if ($cfg.sqlkind -eq 2 -and $srv) { $script:sqlTest = $null; Set-Sql 0; $script:sqlShow = 2; Show-SqlForm; return 'The database is turned off, because the file has another server. Test it under Index database, then start using it.' }; Show-SqlForm; if ($k -ne $cfg.sqlkind) { return "The file has another choice under Index database. $(Get-SqlName) is still used here." }; return }
    $script:sqlTest = $null; $script:sqlShow = $k; Show-SqlForm; if ($k -eq 2) { 'SQL Server is not turned on by an import. Test it under Index database first. A password is never in the file.' } elseif ($k -ne [int]$Before.sqlkind) { 'The built-in database is not turned on by an import. Start using it under Index database.' }
}
# ---- an archive that another computer has read
function Show-SqlArchives { $ui.SqArchD.Text = 'Reading...'; $ui.SqArch.ItemsSource = $null; Start-Look 'sqlarch' (New-Object Dm.SqlList (New-SqlAt)) { param($j) $script:sqlArch = $j.Rows; $ui.SqArch.ItemsSource = @(foreach ($a in $j.Rows) { [pscustomobject]@{ Root = $a.Root; Id = $a.Id; Can = $a.Scanned -gt 0; About = "$(Plural $a.Images 'image') in $(Plural $a.Files 'file'), $(Size $a.Bytes)$(if ($a.Holder) { ". Used by $($a.Holder)" })$(if (-not $a.Scanned) { '. Not completely copied yet' })" } }); $ui.SqArchD.Text = if ($j.Rows.Count) { 'Open an archive here without scanning it again. This computer must be able to read the same DICOM files.' } else { 'There are no archives in the database yet.' } } }
$ui.SqArchF.Add_Expanded({ Show-SqlArchives })
$ui.SqArch.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $r = $e.OriginalSource.Tag; if ($r) { Select-SqlArchive $r } })
function Select-SqlArchive($Row) { if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $script:sqlRow = $Row
    if ([Dm.Space]::Lost($Row.Root)) { Show-Ask 'The files cannot be reached from here' @("$($Row.Root)", 'You can look at the list, search and make reports without them. If the files are in another place, choose that folder.') 'Choose the folder...' { Select-SqlFolder } -Other 'Open without the files' -OtherAct { Open-SqlArchive $sqlRow.Id $sqlRow.Root -Blind } } else { Select-SqlFolder }
}
function Select-SqlFolder { $p = Select-Folder 'Where are the DICOM files of this archive?' $sqlRow.Root; if ($p) { Open-SqlArchive $sqlRow.Id $p } }
function Open-SqlArchive([string]$Id, [string]$Path, [switch]$Blind) {
    $e = Test-AutoClash $Path; if ($e) { Show-Error $e; return }; if ($cfg.work -and @(Get-Clash $Path @($cfg.work)).Count) { Show-Error "The folder and the work folder $($cfg.work) are inside each other. Choose another one, or change the work folder under Settings."; return }; $e = if ($Blind) { '' } else { Test-Folder $Path ($cfg.mode -eq 'open') }; if ($e) { Show-Fail 'The folder cannot be used' "$($e.TrimEnd('.')): $Path"; return }
    $script:sqlPath = $Path; if ($Path -eq $cfg.dicom) { Stop-Sql }
    $f = New-SqlFetch $Id $Path; $f.Blind = [bool]$Blind; Start-Work $f -Root $Path -Done { param($j) if ($j.Stop) { if (-not $sql) { Start-Sql }; return }; Write-AppLog $(if ($j.Wrong) { 'warn' } else { 'info' }) "Database: the archive $($j.Found.Root) is opened from $sqlPath. $(if ($j.Kept) { 'The list of files here was as new and is kept' } else { "$(Plural $j.Found.Files 'file'). Compared $(N $j.Checked) of them with the folder, $(N $j.Wrong) differ" })"; if ($j.Settings -and $j.SettingsOf -ne $env:COMPUTERNAME) { $script:sqlOffer = $j.Settings; $script:sqlOfferOf = $j.SettingsOf }; if ($sqlPath -eq $cfg.dicom) { Open-Data } else { Set-Dicom $sqlPath } }
}
Show-SqlForm
