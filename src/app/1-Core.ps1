
# ---------------------------------------------------------------- window
$Xaml = @'
#XAML#
'@
$win = [Windows.Markup.XamlReader]::Parse($Xaml)
$ui = @{}; foreach ($m in [regex]::Matches($Xaml, 'x:Name="(\w+)"')) { $n = $m.Groups[1].Value; $e = $win.FindName($n); if ($e) { $ui[$n] = $e } }
$inv = [Globalization.CultureInfo]::InvariantCulture
$win.Language = [Windows.Markup.XmlLanguage]::GetLanguage('en-US')
$ctx = New-Object Dm.Ctx; $ctx.Hows = @('Set to', 'Empty', 'Replace text', 'Add before', 'Add after', 'Remove extra spaces', 'Copy from another tag')
$ctx.Tags = @([Dm.Tags]::Known | Where-Object { -not [Dm.Tags]::Locked($_, [Dm.Tags]::Vr($_)) } | Sort-Object | ForEach-Object { '{0} {1}' -f [Dm.Tags]::Show($_), [Dm.Tags]::Name($_) }); $win.DataContext = $ctx
$cat = $null; $state = $null; $job = $null; $jobDone = $null; $send = $null; $page = ''; $busyUi = $false; $closing = $false; $quit = $false; $catV = 0
$board = New-Object Dm.Board; $nameRows = $board.Names; $clinicRows = $board.Clinics
$nodeRows = New-Object 'Collections.ObjectModel.ObservableCollection[Dm.NodeRow]'; $ruleRows = New-Object 'Collections.ObjectModel.ObservableCollection[Dm.RuleRow]'

function N($v) { ([long]$v).ToString('N0', $inv) }
function Size([double]$b) { if ($b -lt 0) { return 'unknown' }; foreach ($u in 'bytes', 'KB', 'MB', 'GB') { if ($b -lt 1000) { return $(if ($b -lt 10 -and $u -ne 'bytes') { $b.ToString('0.0', $inv) } else { $b.ToString('0', $inv) }) + " $u" }; $b /= 1000 }; $b.ToString('0.0', $inv) + ' TB' }
function Span([double]$s) { [Dm.Meter]::Text($s) }
function Plural($n, $one) { if ($n -eq 1) { "1 $one" } elseif ($one -like '*study') { "$(N $n) $($one -replace 'y$', 'ies')" } elseif ($one -eq 'copy') { "$(N $n) copies" } else { "$(N $n) ${one}s" } }
$LogDir = [IO.Path]::Combine($DataDir, 'log'); $logNote = ''; if ($cfg.logdir) { $a = [Dm.Away]::Target($cfg.logdir); if ($a.Wait(5000) -and -not $a.Text.TrimStart('!')) { $LogDir = $cfg.logdir } else { $logNote = "The log folder $($cfg.logdir) cannot be used now. The log is in $LogDir until the next start" } }; $book = New-Object Dm.LogBook($LogDir); $logRows = $book.Rows
$sql = $null   # the copy in SQL Server, see 4-Storage
function Write-AppLog([string]$Level, [string]$Text) { $book.Add($Level, $Text); if ($sql) { $sql.Event($Level, $Text) } }
function New-Dict { , (New-Object 'Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)) }
function Set-Vis($e, [bool]$on) { $v = if ($on) { 'Visible' } else { 'Collapsed' }; if ("$($e.Visibility)" -ne $v) { $e.Visibility = $v } }
$isDark = $false
function Set-Theme {
    $dark = $cfg.theme -eq 2; if ($cfg.theme -eq 0) { $dark = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -ErrorAction SilentlyContinue).AppsUseLightTheme -eq 0 }
    $c = if ($dark) { @{ Nav = '#202020'; Bg = '#272727'; Card = '#2F2F2F'; Line = '#414141'; Edge = '#9A9A9A'; Ink = '#F5F5F5'; Mut = '#BDBDBD'; Acc = '#60CDFF'; AccInk = '#00283D'; Sel = '#264257'; Hov = '#363636'; Err = '#FF99A4'; Warn = '#F2C661'; Good = '#7BD17B'; Dim = '#99000000' } }
    else { @{ Nav = '#F3F3F3'; Bg = '#FAFAFA'; Card = '#FFFFFF'; Line = '#E2E2E2'; Edge = '#8A8A8A'; Ink = '#1B1B1B'; Mut = '#5F5F5F'; Acc = '#005FB8'; AccInk = '#FFFFFF'; Sel = '#E3EFFA'; Hov = '#EAEAEA'; Err = '#B3261E'; Warn = '#855400'; Good = '#0F6B0F'; Dim = '#66000000' } }
    $script:isDark = $dark; foreach ($k in $c.Keys) { $win.Resources[$k] = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($c[$k])) }
    $h = (New-Object Windows.Interop.WindowInteropHelper $win).Handle; if ($h -ne [IntPtr]::Zero) { [Dm.Desk]::Frame($h, $dark, $(if ($dark) { 0x202020 } else { 0xF3F3F3 })) }
}
function Show-Problems { $ui.LogQ.Text = ''; $ui.LogShow.SelectedIndex = 1; Show-Page 'Log' }
function Set-Ink($e, [string]$Key) { $e.SetResourceReference([Windows.Controls.TextBlock]::ForegroundProperty, $Key) }

# ---------------------------------------------------------------- settings are saved a moment after the last change, not at every key
$saver = New-Object Dm.Saver($CfgFile); $dirtyAt = 0; $tickN = 0; $saveTold = $false
function Read-Lists { $board.Forget(); $board.ClearSaved(); foreach ($l in $cfg.links) { $board.Links["$($l.n)"] = "$($l.c)" }; $board.Aes.Clear(); foreach ($a in $cfg.aes) { $board.Aes["$($a.c)"] = "$($a.a)" }; $board.Off.Clear(); foreach ($o in $cfg.off) { [void]$board.Off.Add("$o") } }
Read-Lists
function Get-ConfigText { Save-Pacs; $o = [ordered]@{}; foreach ($k in ($cfg.Keys | Sort-Object)) { if ('links', 'aes', 'off' -notcontains $k) { $o[$k] = $cfg[$k] } }; ($o | ConvertTo-Json -Depth 8).TrimEnd().TrimEnd('}').TrimEnd() + ",`r`n    " + $board.Json() + "`r`n}" }
function Save-Config([switch]$Now) { $script:sqlDirty = $true; if (-not $Now) { if (-not $script:dirtyAt) { $script:dirtyAt = $script:tickN + 1 }; return }; $script:dirtyAt = 0; if ($script:splitSaver) { [void]$script:splitSaver.Wait(5000) }; Write-Config -Now; if (-not $saver.Wait(5000)) { Write-AppLog 'warn' "The settings could not be saved: $($saver.Problem)" } }

# ---------------------------------------------------------------- questions inside the window. An action that returns '!text' keeps the question open and shows the text
$askNr = 0; $askAct = $null; $askOn = $false; $inAsk = $false; $inDone = $false; $askNext = New-Object Collections.Queue; $askFrom = $null
function Show-Ask([string]$Title, $Lines, [string]$Ok, [scriptblock]$Act, $Text = $null, [switch]$NoOk, [string]$Other = '', [scriptblock]$OtherAct = $null) {   # Other: a second answer
    if ($script:askOn -and ($script:inDone -or -not $script:inAsk)) { $script:askNext.Enqueue(@($Title, $Lines, $Ok, $Act, $Text, [bool]$NoOk, $Other, $OtherAct)); return }   # a job is done while another question is open: it waits for its turn
    if (-not $script:askOn) { $script:askFrom = [Windows.Input.Keyboard]::FocusedElement }
    $script:askOn = $true; $script:askNr++; $script:askAct = $Act; $script:askAlt = $OtherAct; $ui.AskAlt.Content = $Other; Set-Vis $ui.AskAlt ([bool]$Other); $ui.AskT.Text = $Title; $ui.AskB.Children.Clear(); $ui.AskE.Text = ''
    foreach ($l in @($Lines)) { if ($l -is [Windows.UIElement]) { [void]$ui.AskB.Children.Add($l) } elseif ($l) { $t = New-Object Windows.Controls.TextBlock; if ("$l" -match '^(.*)(See the log)\.$') { [void]$t.Inlines.Add($Matches[1]); $h = New-Object Windows.Documents.Hyperlink (New-Object Windows.Documents.Run $Matches[2]); $h.SetResourceReference([Windows.Documents.TextElement]::ForegroundProperty, 'Acc'); $h.Add_Click({ Close-Ask; Show-Problems }); [void]$t.Inlines.Add($h); [void]$t.Inlines.Add('.') } else { $t.Text = "$l" }; $t.Margin = '0,0,0,8'; [void]$ui.AskB.Children.Add($t) } }
    $ui.AskOk.Content = $Ok; $ui.AskOk.IsEnabled = -not $NoOk; Set-Vis $ui.AskOk ([bool]$Ok); Set-Vis $ui.AskNo ([bool]$Act); Set-Vis $ui.AskI ($null -ne $Text); $ui.AskI.Text = "$Text"; Set-Vis $ui.Ask $true
    if ($null -ne $Text) { [void]$ui.AskI.Focus(); $ui.AskI.SelectAll() } elseif ($Act) { [void]$ui.AskNo.Focus() } else { [void]$ui.AskOk.Focus() }
}
function Close-Ask {
    Set-Vis $ui.Ask $false; $script:askOn = $false; $script:askAct = $null; if ($script:askFrom) { [void]$script:askFrom.Focus(); $script:askFrom = $null }
    if ($script:askNext.Count) { $a = $script:askNext.Dequeue(); Show-Ask $a[0] $a[1] $a[2] $a[3] $a[4] -NoOk:$a[5] -Other $a[6] -OtherAct $a[7] }
}
$ui.AskAlt.Add_Click({ $a = $script:askAlt; Close-Ask; if ($a) { & $a } })
function Show-Error([string]$Text) { Show-Ask 'That did not work' @($Text) 'OK' $null }
# What to do about an error from Windows or the PACS
function Get-Advice([string]$e) {
    if ($e -match 'disk is full|not enough space') { 'Free some space or choose another disk, then start again. It continues where it was.' }
    elseif ($e -match 'Access denied|access to the path') { $(if ($IsAdmin) { 'Not even an administrator may open it. Ask the person who owns the folder for access.' } else { 'Your account may not open it. Ask for access, or restart the program as administrator under Settings.' }) }
    elseif ($e -match 'Not found|network|cannot be reached|No answer') { 'Check that the disk or share is connected and that the network works, then try again. Nothing that was done is lost.' }
    elseif ($e -match 'in use') { 'Close the program that uses it, then try again.' }
    elseif ($e -match 'OutOfMemory') { 'Close other programs and try again. A very large archive needs a computer with more memory.' }
    elseif ($e -match 'query rights|C-FIND') { '' }
    else { 'Try again. If it happens again, the log has the details.' }
}
function Show-Fail([string]$Title, [string]$e) { $e = $e -replace '^[A-Za-z]+Exception: ', $(if ($e -match '^OutOfMemory') { 'Out of memory (OutOfMemory). ' }); Show-Ask $Title @($(if ($e -match '[.!?]$') { $e } else { "$e." }), (Get-Advice $e)) 'OK' $null }
$ui.AskNo.Add_Click({ Close-Ask })
$ui.AskOk.Add_Click({
        $a = $script:askAct; $nr = $script:askNr; if (-not $a) { Close-Ask; return }; $script:inAsk = $true
        try { $r = & $a $ui.AskI.Text | Select-Object -Last 1 } catch { $r = '!' + $_.Exception.Message; Write-AppLog 'error' "$($_.Exception.Message) $($_.ScriptStackTrace)" } finally { $script:inAsk = $false }
        if ($r -is [string] -and $r.StartsWith('!')) { $ui.AskE.Text = $r.Substring(1) } elseif ($nr -eq $script:askNr) { Close-Ask }
    })
function Invoke-Click($b) { if ($b.IsEnabled -and $b.IsVisible) { $b.RaiseEvent((New-Object Windows.RoutedEventArgs ([Windows.Controls.Primitives.ButtonBase]::ClickEvent))) } }
$ui.AskI.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Invoke-Click $ui.AskOk } })
$win.Add_PreviewKeyDown({ if ($script:waiting) { $_.Handled = $true } elseif ($_.Key -eq 'Escape' -and $script:askOn) { $_.Handled = $true; if ($script:askAct) { Invoke-Click $ui.AskNo } else { Invoke-Click $ui.AskOk } } })

# ---------------------------------------------------------------- the window follows the screen, and the pages follow the window
# Long paths are made shorter in the middle. The whole path is the tooltip and is kept in Tag
$pathWide = 0.0; $pathAt = @{}
function Update-Path($b) {
    $p = "$($b.Tag)"; $w = $b.Parent.ActualWidth; if (-not $script:pathWide) { $t = New-Object Windows.Controls.TextBlock; $t.Style = $win.Resources['Path']; $t.Text = 'm' * 100; $t.Measure((New-Object Windows.Size([double]::PositiveInfinity, 100))); $script:pathWide = $t.DesiredSize.Width / 100 }
    $x = if ($w -gt 40) { [Dm.Many]::Short($p, [int][Math]::Floor($w / $script:pathWide)) } else { $p }; if ($b.Text -cne $x) { $b.Text = $x }
}
function Set-Path($b, [string]$Path) {
    if (-not $pathAt[$b.Name]) { $pathAt[$b.Name] = $b; $b.Parent.Tag = $b; $b.Parent.Add_SizeChanged({ if ($_.WidthChanged) { Update-Path $this.Tag } }) }
    if ("$($b.Tag)" -cne $Path) { $b.Tag = $Path; $b.ToolTip = $(if ($Path) { $Path }) }; Update-Path $b
}
# The menu. A group is a head Nav<X>H and a panel Nav<X> with its rows. Everything is open when it fits. When it does not, one group is open at a time
$navGroups = @($ui.NavList.Children | Where-Object { $_ -is [Windows.Controls.Primitives.ToggleButton] -and $_.Name -match '^Nav\w+H$' } | ForEach-Object { $_.Name -replace '^Nav|H$' }); $navPick = $null
function Get-NavRows($Panel) { @($Panel.Children | Where-Object { $_ -is [Windows.Controls.RadioButton] -and $_.Visibility -eq 'Visible' }) }
function Get-NavGroup([string]$Name) { foreach ($g in $navGroups) { foreach ($r in $ui["Nav$g"].Children) { if ($r.Name -eq "Nav$Name") { return $g } } } }
# Remembers which groups are open. The latest one is last
function Save-Menu([string]$Group, [bool]$Open) { $old = @($cfg.menu | Where-Object { $navGroups -contains $_ }); $new = @($old | Where-Object { $_ -ne $Group }); if ($Open) { $new += $Group }; if ("$new" -ne "$old") { $cfg.menu = $new; Save-Config } }
function Set-Menu {
    $h = $ui.NavScroll.ActualHeight; if ($h -lt 50) { return }; $low = $ui.Root.ActualHeight -lt 740; $gap = New-Object Windows.Thickness 8, $(if ($low) { 3 } else { 6 }), 8, $(if ($low) { 3 } else { 6 }); $rest = 2.0
    foreach ($e in $ui.NavList.Children) { if ($e -is [Windows.Controls.Border]) { if ($e.Margin -ne $gap) { $e.Margin = $gap }; $rest += 1 + 2 * $gap.Top } }
    Set-Vis $ui.VerLink (-not $low); <# the version is also under Settings, Program #> Set-Vis $ui.ModeD (-not $low); $c = $ui.ModeD.Parent.Parent.Parent; $m = New-Object Windows.Thickness 12, $(if ($low) { 3 } else { 9 }), 12, $(if ($low) { 3 } else { 9 }); if ($c.Padding -ne $m) { $c.Padding = $m }; $ui.ModeT.VerticalAlignment = 'Center'; $ui.ModeD.Parent.VerticalAlignment = 'Center'; $ui.ModeD.Parent.ToolTip = if ($low) { $ui.ModeD.Text }; $n = @{}; $use = @($navGroups | Where-Object { $n[$_] = (Get-NavRows $ui["Nav$_"]).Count; $n[$_] }); $top = (Get-NavRows $ui.NavList).Count + $use.Count
    $open = @($cfg.menu | Where-Object { $use -contains $_ }); $mine = Get-NavGroup "$($script:page)"; $all = $top; foreach ($g in $use) { $all += $n[$g] }; $one = $h - $rest -lt 30 * $all
    if ($one) { $x = if ($null -ne $script:navPick) { $script:navPick } elseif ($mine) { $mine } elseif ($open.Count) { $open[-1] }; $open = @($x | Where-Object { $_ }) }
    $rows = $top; foreach ($g in $open) { $rows += $n[$g] }; if (-not $one) { $rows = $all }; $nav = [double][Math]::Max(30, [Math]::Min(34, [Math]::Floor(($h - $rest) / $rows))); if ($win.Resources['NavH'] -ne $nav) { $win.Resources['NavH'] = $nav }
    foreach ($g in $navGroups) {
        $on = $open -contains $g; $b = $ui["Nav${g}H"]; Set-Vis $b ($use -contains $g); $b.IsChecked = $on; $s = $ui["Nav$g"].Parent; Set-Vis $s $on; $m = $h - $rest - $top * $nav; $s.MaxHeight = if ($one -and $m -ge 3 * $nav) { $m } else { [double]::PositiveInfinity }
        [Windows.Automation.AutomationProperties]::SetItemStatus($b, $(if ($on) { 'Open' } else { 'Closed' })); if ($mine -eq $g -and -not $on) { $b.SetResourceReference([Windows.Controls.Control]::BorderBrushProperty, 'Acc') } else { $b.BorderBrush = [Windows.Media.Brushes]::Transparent }
    }
}
# A page has been opened, from the menu or from a link: its group opens
function Open-NavGroup([string]$Name) { $g = Get-NavGroup $Name; if ($g) { $script:navPick = $null; Save-Menu $g $true }; Set-Menu; if ($g) { $ui["Nav$Name"].BringIntoView() } }
foreach ($g in $navGroups) { $ui["Nav${g}H"].Add_Click({ $x = $this.Name -replace '^Nav|H$'; $on = [bool]$this.IsChecked; $script:navPick = if ($on) { $x } else { '' }; Save-Menu $x $on; Set-Menu }) }
if ($ui.NavTeam) { $ui.NavTeam.Height = 32 }; $ui.NavScroll.Add_SizeChanged({ if ($_.HeightChanged) { Set-Menu } })
$forms = 'PDelete', 'PSettings'
function Set-Layout {
    $w = $ui.Root.ActualWidth - 236; $h = $ui.Root.ActualHeight; if ($w -lt 100) { return }; $tight = $w -lt 880 -or $h -lt 680; $m = if ($tight) { New-Object Windows.Thickness 18, 12, 18, 0 } else { New-Object Windows.Thickness 28, 20, 28, 0 }; if ($ui.Host.Margin -ne $m) { $ui.Host.Margin = $m; $ui.JobBar.Padding = New-Object Windows.Thickness $m.Left, 10, $m.Left, 10 }
    $ui.TopQ.Width = if ($w -lt 700) { 226 } else { 270 }; $x = if ($w -lt 700) { 276 } else { 334 }; foreach ($k in 'ClinTabs', 'ClHeadGo') { $ui[$k].Margin = New-Object Windows.Thickness 14, 0, $x, 0 }
    # In a small window the name of a step stands above its ring, so that it is on one line
    $small = $w -lt 700; foreach ($c in $ovCard.Values) { [Windows.Controls.DockPanel]::SetDock($c.g, $(if ($small) { 'Bottom' } else { 'Left' })); $c.w.FontSize = if ($small) { 13 } else { 14 }; $c.w.TextWrapping = if ($small) { 'NoWrap' } else { 'Wrap' }; $c.b.Height = if ($small) { 126 } else { 106 }; $c.b.Content.Height = $c.b.Height - 24; $c.g.HorizontalAlignment = 'Left' }
    Set-Menu
    $in = $w - 2 * $m.Left; foreach ($k in $forms) { $ui[$k].HorizontalAlignment = 'Left'; $ui[$k].Width = [Math]::Floor([Math]::Min(900, $in)) - 1 }; $ui.Tiles.Columns = if ($in -ge 1180) { 8 } elseif ($in -ge 560) { 4 } else { 2 }
    $n = [int][Math]::Max(2, [Math]::Min(7, [Math]::Floor(($in - 34) / 230))); if ($ui.ExPick.Tag -ne $n) { $ui.ExPick.Tag = $n }
    $ui.SrvGrid.MaxHeight = [Math]::Max(120, $h * 0.32); $ui.AskBox.MaxHeight = [Math]::Max(300, $h - 50); $ui.AskBox.Width = [Math]::Min(560, $ui.Root.ActualWidth - 60)
    $side = if ($in -ge 960) { 'Right' } else { 'Bottom' }; foreach ($k in 'SndR', 'JobR') { [Windows.Controls.DockPanel]::SetDock($ui[$k], $side); $ui[$k].Margin = $(if ($side -eq 'Right') { New-Object Windows.Thickness 14, 0, 0, 0 } else { New-Object Windows.Thickness 0, 2, 0, 0 }); $ui[$k].MaxWidth = $(if ($side -eq 'Right') { $in * 0.6 } else { [double]::PositiveInfinity }) }
}
$ui.Root.Add_SizeChanged({ Set-Layout })
function Save-Place { $h = Get-Handle; if ($h -eq [IntPtr]::Zero) { return }; $max = $win.WindowState -eq 'Maximized'; if ($win.WindowState -ne 'Minimized' -and $cfg.max -ne $max) { $cfg.max = $max; Save-Config }; $p = [Dm.Fit]::Look($h); if ($p) { $cfg.win = $p; Save-Config } }

# ---------------------------------------------------------------- folders and rights
# Waits for a disk or a share while the window still moves and shows progress. Returns the answer, '' = fine
$waiting = $false
function Wait-For($Away, [int]$Seconds = 45) {
    if (-not $Away.Wait(60)) {
        $script:waiting = $true; $ui.Root.IsHitTestVisible = $false; $old = $win.Cursor; $win.Cursor = [Windows.Input.Cursors]::AppStarting; $w = [Diagnostics.Stopwatch]::StartNew(); $frame = New-Object Windows.Threading.DispatcherFrame; $t = New-Object Windows.Threading.DispatcherTimer; $t.Interval = [TimeSpan]::FromMilliseconds(30)
        $t.Tag = @($Away, $frame, $w, $Seconds); $t.Add_Tick({ $x = $this.Tag; if ($x[0].Ready -or $x[2].Elapsed.TotalSeconds -gt $x[3]) { $this.Stop(); $x[1].Continue = $false } }); $t.Start()
        try { [Windows.Threading.Dispatcher]::PushFrame($frame) } finally { $t.Stop(); $script:waiting = $false; $ui.Root.IsHitTestVisible = $true; $win.Cursor = $old }
        if (-not $Away.Ready) { return "No answer within $Seconds seconds" }
    }
    $Away.Text.TrimStart('!')
}
function Test-Folder([string]$Path, [bool]$Write) { Wait-For ([Dm.Away]::Access($Path, $Write)) }
function Get-Handle { (New-Object Windows.Interop.WindowInteropHelper $win).Handle }
function Select-Folder([string]$Title, [string]$Start) { if ($Start -and [Dm.Space]::Lost($Start)) { $Start = '' }; $p = [Dm.Desk]::Folder((Get-Handle), $Title, $Start); if ($p) { Wait-For ([Dm.Away]::Unc($p)) } else { '' } }
# '' when files may be written there
function Test-Target([string]$Path) {
    if (-not $Path) { return 'Choose a folder.' }; $e = Test-AutoClash $Path; if ($e) { return $e }; if ($Path.Length -gt 3) { $Path = $Path.TrimEnd('\') }; $e = Wait-For ([Dm.Away]::Write($Path, $cfg.dicom, ($cfg.mode -eq 'open')))
    if ($e.StartsWith('?')) { $e.Substring(1) } elseif ($e) { "The program cannot write in $Path. $($e.TrimEnd('.')). $(Get-Advice $e)" } else { '' }
}
# Links, shares and short names can lead to the same folder, so the disk is asked and not only the names. Gives the numbers of the folders in the list
function Get-Clash([string]$Path, [string[]]$With) { $e = Wait-For ([Dm.Away]::Clash($Path, $With)); if ($e -match '^[\d,]*$') { @($e -split ',' | Where-Object { $_ } | ForEach-Object { [int]$_ }) } else { @(0..($With.Count - 1)) } }
# A folder of Auto send cannot be used for anything else: what is put there is sent and moved away. '' or why not
function Test-AutoClash([string]$Path) { $l = @(foreach ($a in $cfg.auto) { if ($a) { $a.dir; $a.handled; $a.problems } }) | Where-Object { $_ }; if (-not $Path -or -not @($l).Count) { return '' }; $h = @(Get-Clash $Path ([string[]]@($l))); if ($h.Count) { "Auto send uses $(@($l)[$h[0]]). Files there are sent and moved away, so choose a folder that is not in it or around it." } else { '' } }
function Test-Room([string]$Path, [double]$Need) { $f = [Dm.Space]::Free($Path); if ($f -lt 0) { return '' }; if ($Need -gt $f * 0.95) { "!Needs $(Size $Need), but only $(Size $f) is free." } else { "Needs $(Size $Need). $(Size $f) is free." } }
function Restart-Program([switch]$Admin) {
    if ($send -or $job) { Show-Error 'Wait until the job is done, or stop it first.'; return }
    # Network drives like Z: are not there for an administrator, and an administrator may not reach the share either
    if ($Admin) { try { $u = Wait-For ([Dm.Away]::Unc($ScriptPath)); if ($u.StartsWith('\\')) { $c = [IO.Path]::Combine($DataDir, 'DICOM-Migrator.ps1'); [IO.File]::Copy($ScriptPath, $c, $true); $script:ScriptPath = $c }; $script:DataDir = Wait-For ([Dm.Away]::Unc($DataDir)); if ($SharedArg -and -not [Dm.Shared]::IsWeb($SharedArg)) { $script:SharedArg = Wait-For ([Dm.Away]::Unc($SharedArg)) } } catch { Show-Error "The program could not be copied to $DataDir. $($_.Exception.InnerException.Message)"; return } }
    Close-Auto; Save-Config -Now; Stop-Sql; if ($state) { $state.Dispose(); $script:state = $null }; Stop-Life; Unlock-Data; $e = Wait-For ([Dm.Away]::Start((New-Start -Admin:$Admin -Wait))) 100000
    if (-not $e) { $script:quit = $true; $win.Close(); return }
    [void](Lock-Data 2); Open-Auto; Start-Life; if ($cfg.dicom) { Open-Data }; Show-Error $(if ($Admin) { 'The program was not restarted. An administrator has to approve it. You can go on as an ordinary user.' } else { "The program was not restarted: $e" })
}

# ---------------------------------------------------------------- lists. What is selected, the place in the list and the cell being written in stay when rows are read again
$scrolls = @{}
function Get-Scroll($e) { $k = "$($e.Uid)$($e.Name)"; if ($scrolls[$k]) { return $scrolls[$k] }; $q = New-Object Collections.Queue; $q.Enqueue($e); while ($q.Count) { $x = $q.Dequeue(); if ($x -is [Windows.Controls.ScrollViewer]) { $scrolls[$k] = $x; return $x }; for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($x); $i++) { $q.Enqueue([Windows.Media.VisualTreeHelper]::GetChild($x, $i)) } } }
function Get-Boxes($e) { for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($e); $i++) { $x = [Windows.Media.VisualTreeHelper]::GetChild($e, $i); if ($x -is [Windows.Controls.TextBox]) { $x } else { Get-Boxes $x } } }
function Edit-Rows($Grid, [scriptblock]$Change) {
    $sv = Get-Scroll $Grid; $y = if ($sv) { $sv.VerticalOffset } else { 0 }; $f = [Windows.Input.Keyboard]::FocusedElement; $row = $null
    if ($f -is [Windows.Controls.TextBox] -and $Grid.IsAncestorOf($f)) { $row = $f.DataContext; $b = $f.GetBindingExpression([Windows.Controls.TextBox]::TextProperty); $path = $b.ParentBinding.Path.Path; $text = $f.Text; $at = $f.CaretIndex }
    & $Change; if ($sv -and $y -and $sv.VerticalOffset -ne $y) { $sv.ScrollToVerticalOffset($y) }
    if ($row -and -not $f.IsKeyboardFocused -or ($row -and -not [object]::ReferenceEquals($f.DataContext, $row))) { $Grid.UpdateLayout(); $c = $Grid.ItemContainerGenerator.ContainerFromItem($row); if ($c) { foreach ($t in @(Get-Boxes $c)) { $b = $t.GetBindingExpression([Windows.Controls.TextBox]::TextProperty); if ($b -and $b.ParentBinding.Path.Path -eq $path) { $t.Text = $text; [void]$t.Focus(); $t.CaretIndex = [Math]::Min($at, $text.Length) } } } }
}
# Long lists are sorted by the engine
$sorting = @{}
function Start-Order($Grid, $Col) {
    $src = $Grid.ItemsSource; if ($null -eq $src -or $src.Count -lt 2) { return }; $n = $Grid.Name; $sorting[$n] = @{ g = $Grid; c = $Col; d = "$($Col.SortDirection)" -eq 'Ascending'; s = $src }; $win.Cursor = [Windows.Input.Cursors]::AppStarting
    Start-Look "sort $n" (New-Object Dm.OrderJob($src, $Col.SortMemberPath, $sorting[$n].d)) { param($j, $k) $win.Cursor = $null; $s = $sorting[$k.Substring(5)]; if (-not [object]::ReferenceEquals($s.g.ItemsSource, $s.s)) { return }; $s.g.ItemsSource = $j.Sorted; foreach ($c in $s.g.Columns) { $c.SortDirection = $null }; $s.c.SortDirection = $(if ($s.d) { 'Descending' } else { 'Ascending' }) }
}
function Set-Rows($Grid, $Rows) { $sorting.Remove($Grid.Name); foreach ($c in $Grid.Columns) { if ($null -ne $c.SortDirection) { $c.SortDirection = $null } }; $Grid.ItemsSource = $Rows }

# ---------------------------------------------------------------- jobs. The work runs on its own threads in the engine
$looks = @{}   # short work for the pages. A new one takes the place of the one before it
function Start-Look([string]$Name, $j, [scriptblock]$Done) { if ($looks[$Name]) { $looks[$Name].j.Stop = $true }; $looks[$Name] = @{ j = $j; d = $Done }; [void]$j.Start() }
$meter = $null; $sendMeter = $null; $jobBytes = 0.0; $sendBytes = 0.0; $guard = $null
function Start-Work($j, [scriptblock]$Done, [double]$Bytes = 0, [string]$Root = $cfg.dicom) {
    if ($script:job) { Show-Error 'Another job is running. Wait until it is done, or stop it first.'; return }
    [Dm.Speed]::Files = $cfg.files; [Dm.Speed]::Low = $cfg.low; $script:jobDone = $Done; $script:jobBytes = $Bytes; $script:jobRoot = $Root; Start-Job2 $j; Update-Bar; Update-Page
}
function Start-Job2($j) { $script:job = $j; $script:meter = New-Object Dm.Meter; $script:guard = $null; if ($state -and $state.Rep -and ($j -is [Dm.VerifyJob] -or ($script:jobRoot -and [Dm.Win]::Inside($script:jobRoot, $cfg.dicom)))) { [void]$state.Rep.Begin($j, '', $(if ($j -is [Dm.VerifyJob]) { Get-PacsText } else { '' })) }; [void]$j.Start(); if ($script:jobRoot -and -not (($j -is [Dm.EditJob] -or $j -is [Dm.TestJob]) -and $j.Saved) -and ($j -is [Dm.Scanner] -or $j -is [Dm.EditJob] -or $j -is [Dm.TestJob] -or $j -is [Dm.UncopyJob] -or $j -is [Dm.TagSave] -or $j -is [Dm.SortJob] -or $j -is [Dm.RepairJob] -or $j -is [Dm.FixJob] -or $j -is [Dm.FilesJob] -or $j -is [Dm.PickJob] -or $j -is [Dm.ConvertJob])) { $script:guard = New-Object Dm.Guard($j, $script:jobRoot) } }
function Get-Left($j, $m, [double]$Total, [double]$Bytes) {
    if ($j -is [Dm.Sender] -or $j -is [Dm.TeamSend]) { return Get-SendLeft }
    $s = $m.Left($Total - $j.Done, $(if ($Bytes -gt 0) { [Math]::Max(0, $Bytes - $j.Bytes) } else { -1 }))
    if ($s -gt 0 -and ($j -is [Dm.Sender] -or $j -is [Dm.TeamSend])) { $cap = 0.0; foreach ($n in $j.Target.Nodes) { if ($n.MaxGbDay -le 0) { $cap = -1; break }; $cap += $n.MaxGbDay * 1e9 }; if ($cap -gt 0) { $s = [Math]::Max($s, 86400 * ($Bytes - $j.Bytes) / $cap) } }; $s
}
# One row of the bar. k: Snd = the sending, Job = everything else
$barInk = @{}
function Update-Row([string]$k, $j, $m, [double]$bytes) {
    $isSend = $k -eq 'Snd'; $isScan = $j -is [Dm.Scanner]; $gone = -not $isSend -and $script:guard -and $script:guard.Gone
    $total = $j.Total; if ($isScan) { $total = $j.Found }; $t = $j.Title; if ($total -gt 0) { $t += ": $(N $j.Done) of $(N $total)" + $(if ($isScan -and -not $j.Listed) { ' found so far' } elseif ($bytes -gt 0 -and $j.Bytes -gt 0) { ", $(Size $j.Bytes) of $(Size ([Math]::Max($bytes, $j.Bytes)))" }) } elseif ($j.Done) { $t += ": $(N $j.Done)" }; if ($j.Failed) { $t += ", $(N $j.Failed) failed" }; if ($j.Now) { $t += "   $($j.Now)" }
    $r = ''; $ink = 'Mut'; if ($isSend -and $script:state -and $script:state.Problem) { $r = "What has been sent cannot be saved. $($script:state.Problem.TrimEnd('.')).$(if ($script:state.Problem -match 'disk|space|write') { " Free some space on the disk with $DataDir." })"; $ink = 'Err' }
    elseif ($gone) { $r = "$($script:guard.Gone) cannot be reached. Continues when it is back."; $ink = 'Err' } elseif ($j.Wait) { $r = $j.Wait; $ink = 'Err' } elseif ($j.Stop) { $r = 'Stopping...' } elseif ($j.Paused) { $r = if ($isSend -and $clock -and $clock.Text) { $clock.Text } elseif ($j.Settling) { 'Pausing. The last images are on their way' } else { 'Paused' } }
    elseif ($m -and $j.Done -gt 0 -and $m.Files -gt 0) {
        $f = if ($m.Files -lt 10) { $m.Files.ToString('0.0', $inv) } else { N $m.Files }; $r = "$f $(if ($isSend) { 'images' } else { 'files' })/s"; if ($m.Mb -gt 0) { $r += ", $(if ($m.Mb -lt 10) { $m.Mb.ToString('0.0', $inv) } else { N $m.Mb }) MB/s" }
        if ($total -gt $j.Done -and (-not $isScan -or $j.Listed)) { $s = Get-Left $j $m $total $bytes; if ($s -gt 0) { $r += ", about $(Span $s) left"; if ($s -ge 600) { $r += ", done $([Dm.Meter]::Clock([DateTime]::Now, $s))" } } }
    }
    $ui["${k}T"].Text = $t; $ui["${k}R"].Text = $r; if ($barInk[$k] -ne $ink) { $barInk[$k] = $ink; Set-Ink $ui["${k}R"] $ink }; $v = if ($total -gt 0) { 100 * $j.Done / $total } else { 0 }; $ui["${k}P"].Value = $v
    $ui["${k}Pause"].Content = if ($isSend -and $clock -and $clock.Shut -and -not $clock.Held) { 'Send now' } elseif ($j.Paused) { 'Continue' } else { 'Pause' }; $ui["${k}Pause"].IsEnabled = -not $j.Stop -and -not $gone; $ui["${k}Stop"].IsEnabled = -not $j.Stop; @{ v = $v / 100; s = $(if ($ink -eq 'Err') { 'Error' } elseif ($j.Paused) { 'Paused' } elseif ($total -gt 0) { 'Normal' } else { 'Indeterminate' }) }
}
$task = New-Object Windows.Shell.TaskbarItemInfo; $win.TaskbarItemInfo = $task
function Update-Bar {
    $j = $script:job; $s = $script:send; Set-Vis $ui.JobBar ([bool]($j -or $s)); Set-Vis $ui.SndBar ([bool]$s); Set-Vis $ui.OneBar ([bool]$j); Set-Vis $ui.BarLine ([bool]($j -and $s)); $b = $null
    if ($j) { $b = Update-Row 'Job' $j $script:meter $script:jobBytes; Set-Vis $ui.JobPause ($j -is [Dm.Trial] -or $j -is [Dm.Scanner] -or $j -is [Dm.EditJob] -or $j -is [Dm.TestJob] -or $j -is [Dm.UncopyJob] -or $j -is [Dm.TagSave] -or $j -is [Dm.SortJob] -or $j -is [Dm.RepairJob] -or $j -is [Dm.FixJob] -or $j -is [Dm.FilesJob] -or $j -is [Dm.PickJob] -or $j -is [Dm.ConvertJob] -or $j -is [Dm.ExportJob] -or $j -is [Dm.ListSave] -or $j -is [Dm.RestoreJob] -or $j -is [Dm.DeleteJob] -or $j -is [Dm.CloneJob] -or $j -is [Dm.CloneList] -or $j -is [Dm.RelayJob]); if ($j -is [Dm.CloneJob]) { Update-CloneBar } elseif ($j -is [Dm.RelayJob]) { $ui.JobR.Text = $ui.JobR.Text -replace 'files/s', 'images/s' } elseif ($j -is [Dm.RelayRead] -or $j -is [Dm.RelayLearn]) { $ui.JobR.Text = $ui.JobR.Text -replace 'files/s', $(if ($j.Total) { '/s' } else { 'studies/s' }) -replace ' /s', '/s' }; Set-Vis $ui.JobStop ($j -isnot [Dm.LoadJob] -and $j -isnot [Dm.NameJob]); if ($j -is [Dm.LoadJob] -or $j -is [Dm.NameJob] -or $j -is [Dm.Prep]) { $b = $null } }
    if ($s) { $b = Update-Row 'Snd' $s (Get-SendSpeed) $script:sendBytes }; $st = if ($b) { $b.s } else { 'None' }; if ("$($task.ProgressState)" -ne $st) { $task.ProgressState = $st }; if ($b -and [Math]::Abs($task.ProgressValue - $b.v) -ge 0.002) { $task.ProgressValue = $b.v }
}
function Switch-Pause($j) { if ($j) { $j.Paused = -not $j.Paused; Write-AppLog 'info' "$($j.Title): $(if ($j.Paused) { 'paused' } else { 'continues' })"; Update-Bar } }
$ui.JobPause.Add_Click({ Switch-Pause $script:job }); $ui.SndPause.Add_Click({ Switch-Pause $script:send }); $ui.JobStop.Add_Click({ if ($script:job) { $script:job.Stop = $true; Update-Bar } }); $ui.SndStop.Add_Click({ if ($script:send) { $script:send.Stop = $true; Update-Bar } })
function Complete-Job {
    $j = $script:job; $d = $script:jobDone; if ($j -is [Dm.Prep] -and $j.Next -and -not $j.Stop -and -not $script:closing) { [void]$book.Drain($j.Log, 2000); Start-Job2 $j.Next; return }
    $script:job = $null; $script:jobDone = $null; $script:guard = $null; while ($book.Drain($j.Log, 2000) -ge 2000) { }; if ($script:closing) { return }
    # The folder with unpacked files can be gone on purpose. Then the user has to say so, because its images leave the list
    if ($j -is [Dm.Scanner] -and $j.Error -like 'The folder with unpacked files is missing*') { Write-AppLog 'warn' $j.Error; Show-Ask 'The folder with unpacked files is gone' @((Get-Unpacked), 'Connect the disk or share and scan again, if the folder should be there.', 'If you removed it on purpose, scan without it. Its images leave the list and are not sent. The archives can be unpacked again.') 'Scan without it' { Start-Scan -ForgetUnpacked } }
    elseif ($j -is [Dm.Scanner] -and $j.Error -like 'The folder with repaired files is missing*') { Write-AppLog 'warn' $j.Error; Show-Ask 'The folder with repaired files is gone' @(($j.Error -replace '^[^:]*: ' -replace '\. Connect the disk.*$'), 'Connect the disk or share and scan again, if the folder should be there.', 'If you removed it on purpose, scan without it. The damaged originals come back in the list and can be repaired again.') 'Scan without it' { Start-Scan -ForgetUnpacked } }
    elseif ($j.Error) { Write-AppLog 'error' "$($j.Title): $($j.Error)"; if ($d -and $j -is [Dm.MendJob] -and $j.Result) { & $d $j }; Show-Fail "$($j.Title) stopped" $j.Error } elseif ($j -isnot [Dm.Prep] -and $d) { & $d $j }; Update-Page
}
$inTick = $false; $lastTick = [DateTime]::UtcNow; $diskV = 0; $closeAt = $null
function Invoke-Tick {
    $script:tickN++; if ($script:inTick) { return }; $script:inTick = $true
    try {
        $now = [DateTime]::UtcNow; $gap = ($now - $script:lastTick).TotalSeconds; $script:lastTick = $now; if ($gap -gt 90 -and ($job -or $send)) { Write-AppLog 'warn' "The computer was asleep for about $(Span $gap). The job continues" }
        $new = 0; foreach ($j in $script:job, $script:send) { if ($j) { $new += $book.Drain($j.Log, 500) } }; if ($new -and $page -eq 'Log') { $sv = Get-Scroll $ui.LogGrid; if ($sv -and $sv.VerticalOffset -gt 0) { $sv.ScrollToVerticalOffset($sv.VerticalOffset + $new) } }
        # the time to prepare the list says nothing about the speed
        if ($script:job -is [Dm.CloneJob]) { Update-CloneJob } elseif ($script:job -is [Dm.CloneList] -and $page -eq 'Clone' -and $tickN % 5 -eq 0) { Update-Page }; if (Test-Relaying) { Update-RelayJob }; Update-RelayTicks; if ($script:job) { $script:meter.Add(($job.Paused -or [bool]$job.Wait -or $job.Prepared -eq $false), $job.Done, $job.Bytes) }; if ($script:send) { $script:sendMeter.Add(($send.Paused -or [bool]$send.Wait -or $send.Prepared -eq $false), $send.Done, $send.Bytes) }
        if ($script:job -is [Dm.SortJob]) { Update-SortAsk }; if ($script:tickN % 5 -eq 0) { Update-Look; Update-Working; if ($shared.ready -or $shared.show) { Update-Shared }
            if (-not $Test) { Save-Place }; Update-Team; Update-Sql; Sync-Auto; Update-Share; Update-Life; if ($script:send) { Update-Sending }; if ($page -eq 'Verify' -and $ui.RepTab.IsChecked) { Read-Report }; if ([IO.File]::Exists($ShowFile)) { try { [IO.File]::Delete($ShowFile) } catch { }; Show-Front }
            if ($diskV -ne [Dm.Space]::Version) { $script:diskV = [Dm.Space]::Version; if (-not $send -or $page -ne 'Send') { Update-Page } }
            if ($saver.Problem -and -not $saveTold) { $script:saveTold = $true; Write-AppLog 'warn' "The settings could not be saved: $($saver.Problem)"; Show-Fail 'The settings could not be saved' $saver.Problem }
        }
        if ($script:dirtyAt -and $script:tickN - $script:dirtyAt -ge 4) { $script:dirtyAt = 0; $script:saveTold = $script:saveTold -and [bool]$saver.Problem; Write-Config }
    } finally { $script:inTick = $false }
    $script:inDone = $true
    try {
        foreach ($k in @($looks.Keys)) { $l = $looks[$k]; if ($l -and -not $l.j.Running) { $looks.Remove($k); if ($l.j.Error) { Write-AppLog 'error' "$($l.j.Title): $($l.j.Error)"; if ($k -like 'sort*') { $win.Cursor = $null } } elseif (-not $l.j.Stop) { & $l.d $l.j $k } } }
        if ($script:send -and -not $script:send.Running) { $s = $script:send; $script:send = $null; while ($book.Drain($s.Log, 2000) -ge 2000) { }; if (-not $script:closing) { Complete-Sending $s } }
        if ($script:job -and -not $script:job.Running) { Complete-Job }
    } finally { $script:inDone = $false }
    if ($script:closing -and ((-not $script:job -and -not $script:send -and -not ($script:helper -and $script:helper.Running)) -or [DateTime]::UtcNow -gt $script:closeAt)) { $script:quit = $true; $script:closing = $false; [void]$win.Dispatcher.BeginInvoke([Action] { $win.Close() }) }
    Update-Follow; Update-HomeTick; Update-Bar
}
function Show-Front { if ($win.WindowState -eq 'Minimized') { $win.WindowState = 'Normal' }; $win.Topmost = $true; [void][Dm.Desk]::Front((Get-Handle)); [void]$win.Activate(); $script:topAt = $script:tickN }
