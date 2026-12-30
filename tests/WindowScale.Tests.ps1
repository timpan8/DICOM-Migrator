# Opens the real window on an invented catalogue with millions of images and measures how long it ever stops answering.
# No image files are needed. -App measures another build of the program with the same steps.
param([string]$Work = (Join-Path $env:TEMP 'dm-scale'), [int]$Images = 5000000, [int]$Limit = 100, [int]$Port = 21361, [string]$App = '', [switch]$Shots, [int]$Theme = 1, [int]$W = 1180, [int]$H = 780)
. "$PSScriptRoot\Own.ps1"
$ErrorActionPreference = 'Stop'; $here = Split-Path -Parent $PSScriptRoot; if (-not $App) { $App = "$here\DICOM-Migrator.ps1" }
if (-not (Test-Path -LiteralPath "$Work\cat\catalog.bin") -and (Test-Path -LiteralPath $Work)) { Remove-Item -LiteralPath $Work -Recurse -Force }
if (Test-Path -LiteralPath "$Work\app") { Remove-Item -LiteralPath "$Work\app" -Recurse -Force }; [void](New-Item -ItemType Directory "$Work\app", "$Work\pic", "$Work\cat", "$Work\work" -Force)
$base = @{ mode = 'hybrid'; dicom = 'D:\DICOM'; work = "$Work\work"; theme = $Theme; rae = 'NEWPACS'; nodes = @(@{ host = '127.0.0.1'; port = "$Port"; share = '50' }) }
[IO.File]::WriteAllText("$Work\app\settings.json", (@{ theme = $Theme } | ConvertTo-Json))
. $App -Test -DataDir "$Work\app"
$u = ($EngineSource -split 'namespace Dm')[0]; $dll = (Get-ChildItem "$Work\app\engine\*-$($PSVersionTable.PSVersion.Major).dll")[0].FullName; $cs = $u + [IO.File]::ReadAllText("$PSScriptRoot\Gen.cs") + "`n" + ([IO.File]::ReadAllText("$PSScriptRoot\TestPacs.cs") -replace "(?m)^\s*public static void Fake.*$", "") + @'

namespace Dm
{
    // Asks the window for a sign of life all the time and remembers the longest wait
    public sealed class Beat
    {
        readonly SynchronizationContext c; readonly AutoResetEvent ev = new AutoResetEvent(false); public double Max; public int Over; public volatile bool Stop;
        public Beat(SynchronizationContext c) { this.c = c; Thread t = new Thread(delegate() { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (!Stop) { double a = w.Elapsed.TotalMilliseconds; this.c.Post(delegate(object o) { ev.Set(); }, null); ev.WaitOne(); double d = w.Elapsed.TotalMilliseconds - a; if (d > Max) Max = d; if (d > 100) Over++; Thread.Sleep(2); } }); t.IsBackground = true; t.Priority = ThreadPriority.AboveNormal; t.Start(); }
        public void Reset() { Max = 0; Over = 0; Pause = 0; }
        // The longest time when nothing at all ran in the process, which is the memory cleaning of .NET or a busy computer, not the window's own work
        public double Pause; public void Watch() { Thread t = new Thread(delegate() { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (!Stop) { double a = w.Elapsed.TotalMilliseconds; Thread.Sleep(2); double b = w.Elapsed.TotalMilliseconds - a; if (b > Pause) Pause = b; } }); t.IsBackground = true; t.Priority = ThreadPriority.Highest; t.Start(); }
    }
    // Pretends to send: marks images as sent at a steady pace while the real sender is paused
    public sealed class Pretend
    {
        public volatile bool Stop; public Pretend(Job j, State st, Catalog c, int perTick) { Thread t = new Thread(delegate() { int n = 0; foreach (Rec r in c.Files) { if (Stop) return; if (!r.Ok || r.Sent) continue; if (n % 997 == 5) { st.Bad(r, "The PACS is out of space"); Interlocked.Increment(ref j.Failed); j.Log.Enqueue("error|" + r.Path + ": The PACS is out of space"); } else st.Sent(r, "test"); Interlocked.Increment(ref j.Done); Interlocked.Add(ref j.Bytes, r.Size); if (++n % perTick == 0) Thread.Sleep(10); } }); t.IsBackground = true; t.Start(); }
    }
    public static class Many2 { public static void Half(State st, Catalog c, int n) { foreach (Rec r in c.Files) { if (!r.Ok) continue; if (n-- <= 0) break; st.Sent(r, "test"); } } }
}
'@
if ($PSVersionTable.PSVersion.Major -ge 6) { $ref = @($dll) + @('System.Collections', 'System.Collections.Concurrent', 'System.Linq', 'System.Net.Primitives', 'System.Net.Sockets', 'System.Net.Security', 'System.Threading', 'System.Threading.Thread', 'System.Runtime', 'System.IO.Compression', 'System.Security.Cryptography', 'Microsoft.Win32.Primitives', 'netstandard', 'System.Net.NameResolution'); Add-Type -TypeDefinition $cs -ReferencedAssemblies $ref -IgnoreWarnings -WarningAction SilentlyContinue } else { Add-Type -TypeDefinition $cs -ReferencedAssemblies $dll, 'System.Core', 'System.IO.Compression' }
if (-not (Test-Path -LiteralPath "$Work\cat\catalog.bin")) { Write-Host "Making a catalogue with $Images images"; $c = [Dm.Gen]::Big($Images, "$Work\cat"); $c.Save(); $st = New-Object Dm.State("$Work\cat", 'pacs'); [Dm.Many2]::Half($st, $c, [int]($Images * 0.4)); $st.Dispose(); $c = $null; $st = $null; [GC]::Collect() }

# ---------------------------------------------------------------- the window runs exactly as it does for a user
$script:res = New-Object Collections.ArrayList; $script:bad = 0
$beat = New-Object Dm.Beat (New-Object Windows.Threading.DispatcherSynchronizationContext($win.Dispatcher, [Windows.Threading.DispatcherPriority]::Input)); $beat.Watch(); $script:gc2 = [GC]::CollectionCount(2)
function Run-Ui([int]$ms) { $f = New-Object Windows.Threading.DispatcherFrame; $t = New-Object Windows.Threading.DispatcherTimer; $t.Interval = [TimeSpan]::FromMilliseconds($ms); $t.Add_Tick({ $t.Stop(); $f.Continue = $false }.GetNewClosure()); $t.Start(); [Windows.Threading.Dispatcher]::PushFrame($f) }
function Busy { $script:job -or ($script:looks -and $script:looks.Count) }
function Time([string]$Name, [scriptblock]$Do, [int]$Ms = 700, [switch]$Idle) {
    Run-Ui 250; $beat.Reset(); $sw = [Diagnostics.Stopwatch]::StartNew(); try { . $Do } catch { $script:bad++; Write-Host "FAIL $Name`: $($_.Exception.Message)" -ForegroundColor Red }; Run-Ui $Ms; if ($Idle) { while (Busy) { Run-Ui 100; if ($sw.Elapsed.TotalMinutes -gt 15) { throw "$Name never ended" } }; Run-Ui 500 }
    $m = [Math]::Round($beat.Max); [void]$res.Add([pscustomobject]@{ Action = $Name; LongestMs = $m; Over100 = $beat.Over; Seconds = [Math]::Round($sw.Elapsed.TotalSeconds, 1) }); Write-Host ('{0,6} ms  {1,3} over 100  {4,5} ms all stood still, {5} big cleanings  {2,6:0.0} s  {3}' -f $m, $beat.Over, $sw.Elapsed.TotalSeconds, $Name, [Math]::Round($beat.Pause), ([GC]::CollectionCount(2) - $script:gc2)) -ForegroundColor $(if ($m -gt $Limit) { 'Yellow' } else { 'Gray' }); $script:gc2 = [GC]::CollectionCount(2); if ($m -gt $Limit) { $script:bad++ }
}
function Click($b) { if (-not $b.IsEnabled) { throw "The button '$($b.Content)' is off" }; $b.RaiseEvent((New-Object Windows.RoutedEventArgs ([Windows.Controls.Primitives.ButtonBase]::ClickEvent))) }
function Shot($n) { if (-not $Shots) { return }; Run-Ui 300; $r = $ui.Root; $b = New-Object Windows.Media.Imaging.RenderTargetBitmap ([int]$r.ActualWidth), ([int]$r.ActualHeight), 96, 96, ([Windows.Media.PixelFormats]::Pbgra32); $d = New-Object Windows.Media.DrawingVisual; $c = $d.RenderOpen(); $c.DrawRectangle($win.Resources['Nav'], $null, (New-Object Windows.Rect 0, 0, $r.ActualWidth, $r.ActualHeight)); $c.DrawRectangle((New-Object Windows.Media.VisualBrush $r), $null, (New-Object Windows.Rect 0, 0, $r.ActualWidth, $r.ActualHeight)); $c.Close(); $b.Render($d); $p = New-Object Windows.Media.Imaging.PngBitmapEncoder; $p.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b)); $s = [IO.File]::Create("$Work\pic\$n.png"); $p.Save($s); $s.Close() }
function Sort-By($grid, [int]$col) { $h = $grid.Columns[$col]; $m = [Windows.Controls.DataGrid].GetMethod('PerformSort', [Reflection.BindingFlags]'Instance,NonPublic'); [void]$m.Invoke($grid, @($h)) }

foreach ($k in $base.Keys) { $cfg[$k] = $base[$k] }; $nodeRows[0].Host = '127.0.0.1'; $nodeRows[0].Port = "$Port"; $ui.SrvRae.Text = 'NEWPACS'; $h1 = Get-Home; [void][IO.Directory]::CreateDirectory($h1); Get-ChildItem "$Work\cat" -File | Copy-Item -Destination $h1
$win.ShowActivated = $false; $win.Topmost = $false; $win.Left = 40; $win.Top = 40; $win.Width = $W; $win.Height = $H; $win.Show(); Set-Theme; Set-Vis $ui.Guide $false; $timer.Start(); Show-Page 'Scan'; Run-Ui 800
Time 'Open 5 million images' { Open-Data } -Idle; Shot '01-scan'
foreach ($p in 'Overview', 'Clinics', 'Change', 'Send', 'Verify', 'Tags', 'Sort', 'Delete', 'Export', 'Log', 'Settings') { Time "Page $p" { Show-Page $p }; Shot "02-$p" }
foreach ($p in 'Overview', 'Clinics', 'Change', 'Send', 'Sort') { Time "Page $p again" { Show-Page $p } }
foreach ($q in '1', 'pat', 'clinic 4', '2016-02', 'pat 77 clinic', 'nosuch') { Time "Search '$q'" { $ui.TopQ.Text = $q; Run-Ui 300; $sq = [Diagnostics.Stopwatch]::StartNew(); while (Busy) { Run-Ui 20 }; Write-Host "        found $($found.Found) after 300 + $($sq.ElapsedMilliseconds) ms, memory $([int]([Diagnostics.Process]::GetCurrentProcess().PrivateMemorySize64 / 1MB)) MB" } }; Shot '02-search'; Close-Find; Time 'Overview while the names are counted' { Show-Page 'Overview' } -Idle
Show-Page 'Clinics'; Run-Ui 300
Time 'Clinic of one name changed' { $board.Join([Dm.NameRow[]]@($nameRows[3]), 'Example group'); Update-Page }; Time 'Clinic name searched' { $ui.ClinQ.Text = 'clinic 4' }; Time 'Search cleared' { $ui.ClinQ.Text = '' }; Time 'Clinics sorted' { $board.ByName = $true }; $board.ByName = $false
if ($ui.ClinAccept.IsVisible) { Time 'Suggestions accepted' { Click $ui.ClinAccept } }; Shot '03-clinics'
Time 'Same clinic for 100 names' { $board.Join([Dm.NameRow[]]@($nameRows[10..109]), 'Example group'); Update-Page }
Show-Page 'Send'; Run-Ui 300; Time 'AE title typed, 6 letters' { foreach ($t in 'C', 'CL', 'CLI', 'CLIN', 'CLINI', 'CLINIC') { $clinicRows[1].Ae = $t; Run-Ui 60 } }; Time 'Address typed, 9 letters' { foreach ($i in 1..9) { $nodeRows[0].Host = '127.0.0.1'.Substring(0, $i); Run-Ui 60 } }
$pacs = New-Object Dm.TestPacs($Port)
Time 'Sending starts' { $script:sr = Start-Sending; if ("$sr".StartsWith('!')) { throw $sr }; if ($script:send) { $script:send.Paused = $true } } -Ms 4000
$script:send.Paused = $true; $pr = New-Object Dm.Pretend($script:send, $script:state, $script:cat, 25); Time 'Sending for 15 seconds' { } -Ms 15000; Shot '04-sending'
Time 'Pages while sending' { foreach ($p in 'Clinics', 'Problem', 'Log', 'Send') { Show-Page $p; Run-Ui 800 } }; if (-not $sendFiles) { $script:sendFiles = $true; Update-Page }; Time 'List of errors while sending' { } -Ms 8000; Shot '05-errors'
$pr.Stop = $true; Time 'Sending stops' { $script:send.Stop = $true; while ($script:send) { Run-Ui 100 } }; if ($ui.Ask.Visibility -eq 'Visible') { Close-Ask }
Time 'Failed images on Send' { Show-Page 'Send'; $script:sendFiles = $true; Update-Page } -Idle; Time 'Repair files' { Show-Page 'Repair' } -Idle; foreach ($k in 'zip', 'dup', 'other', 'broken') { Time "Fix files, $k" { Show-Files $k } -Idle }; Time 'Problem files, all ticked' { $fileLists.broken.list.All($true); Update-FileTicks $fileLists.broken } -Idle; Show-Files 'dup'; Time 'Duplicates, another rule' { $ui.DupKeep.SelectedIndex = 1 } -Idle; Shot '06-fix'
Show-Page 'Verify'; $ui.VerSent.IsChecked = $false; Time 'Verify, 500,000 studies' { Click $ui.VerGo } -Idle; if ($ui.Ask.Visibility -eq 'Visible') { throw $ui.AskB.Children[0].Text }; Shot '07-verify'
Time 'Verify, all studies' { $ui.VerShow.SelectedIndex = 1 } -Idle; Time 'Verify, only differences' { $ui.VerShow.SelectedIndex = 0 } -Idle; Time 'Verify sorted by patient' { Sort-By $ui.VerGrid 2 } -Idle; Time 'Verify, scrolled to the end' { $ui.VerGrid.ScrollIntoView($ui.VerGrid.Items[$ui.VerGrid.Items.Count - 1]) }
function Select-Save([string]$Name, [string]$Fmt) { "$Work\$Name.$Fmt" }
Time 'Verify report saved' { $ui.RepTab.IsChecked = $true } -Idle; Time 'Report, clinics' { $ui.VerTab.IsChecked = $true; $ui.RepTab.IsChecked = $true } -Idle
Show-Page 'Export'; $ui.ExFmt.SelectedIndex = 1; foreach ($i in 'studies', 'names', 'problems') { foreach ($k in $exBox.Keys) { $exBox[$k].IsChecked = $k -eq $i }; Time "Export, $i" { Click $ui.ExGo } -Idle }; Shot '08-export'
if (Get-Command Set-Names -ErrorAction SilentlyContinue) { Time 'Names read again' { Set-Names } -Idle }
$errs = @($logRows | Where-Object { $_.L -eq 'error' -and $_.X -notlike 'D:\DICOM\*' } | Select-Object -First 5 | ForEach-Object X); if ($errs.Count) { $bad++; Write-Host ('In the log: ' + ($errs -join "`n")) -ForegroundColor Red }
$beat.Stop = $true; $script:quit = $true; $timer.Stop(); if ($state) { $state.Dispose() }; $win.Close(); $pacs.Close(); Write-Host ("Memory {0:N0} MB. {1} steps, {2} over {3} ms, longest {4} ms (PowerShell {5})" -f ([Diagnostics.Process]::GetCurrentProcess().PrivateMemorySize64 / 1MB), $res.Count, $bad, $Limit, ($res | Measure-Object LongestMs -Maximum).Maximum, $PSVersionTable.PSVersion); if ($bad) { exit 1 }; exit 0
