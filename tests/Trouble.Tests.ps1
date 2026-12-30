# PACS connection test against invented servers on this computer. Every ending in the spec is produced, or judged from facts when it needs a real network
# -Window: the page in the built program instead, with pictures in -Work
param([int]$Port = 21900, [switch]$Show, [switch]$Window, [string]$Work = (Join-Path $env:TEMP 'dm-trouble'))
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'
$fake = @"
using System; using System.IO; using System.Net; using System.Net.Sockets; using System.Threading;
// Answers every connection with the same bytes, or passes it on to another port after a while
public sealed class Fake
{
    readonly TcpListener l; public int Seen;
    public Fake(int port, byte[] answer, bool stay, int delay, int forward)
    {
        l = new TcpListener(IPAddress.Loopback, port); l.Start(100); Go(delegate() { while (true) { Socket s = l.AcceptSocket(); Interlocked.Increment(ref Seen); Go(delegate() { try { Serve(s, answer, stay, delay, forward); } finally { s.Close(); } }); } });
    }
    static void Go(ThreadStart a) { Thread t = new Thread(delegate() { try { a(); } catch (Exception) { } }); t.IsBackground = true; t.Start(); }
    static void Pipe(Socket a, Socket b) { byte[] x = new byte[65536]; int n; while ((n = a.Receive(x)) > 0) b.Send(x, n, SocketFlags.None); b.Shutdown(SocketShutdown.Send); }
    static void Serve(Socket s, byte[] answer, bool stay, int delay, int forward)
    {
        byte[] x = new byte[65536]; if (forward > 0) { Thread.Sleep(delay); using (Socket o = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) { o.Connect(IPAddress.Loopback, forward); Go(delegate() { Pipe(s, o); }); Pipe(o, s); } return; }
        if (answer != null) { s.Receive(x); Thread.Sleep(delay); s.Send(answer); } if (stay) while (s.Receive(x) > 0) { } else if (answer != null) Thread.Sleep(100);
    }
    public void Close() { l.Stop(); }
}
"@
Add-Type -TypeDefinition $fake -IgnoreWarnings
if ($Window) {
    $here = Split-Path -Parent $PSScriptRoot; $winWork = $Work; if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; [void](New-Item -ItemType Directory "$Work\pic", "$Work\app" -Force); $tp = $Port
    [IO.File]::WriteAllText("$Work\app\settings.json", '{ "theme": 1 }'); . "$here\DICOM-Migrator.ps1" -Test -DataDir "$Work\app"; $dll = (Get-ChildItem "$Work\app\engine\*-$($PSVersionTable.PSVersion.Major).dll")[0].FullName
    $cs = ($EngineSource -split 'namespace Dm')[0] + ([IO.File]::ReadAllText("$PSScriptRoot\TestPacs.cs") -replace '(?m)^\s*public static void Fake.*$', ''); if ($PSVersionTable.PSVersion.Major -ge 6) { $ref = @($dll) + @('System.Collections', 'System.Collections.Concurrent', 'System.Linq', 'System.Net.Primitives', 'System.Net.Sockets', 'System.Net.Security', 'System.Threading', 'System.Threading.Thread', 'System.Runtime', 'System.IO.Compression', 'System.Security.Cryptography', 'Microsoft.Win32.Primitives', 'netstandard', 'System.Net.NameResolution'); Add-Type -TypeDefinition $cs -ReferencedAssemblies $ref -IgnoreWarnings -WarningAction SilentlyContinue } else { Add-Type -TypeDefinition $cs -ReferencedAssemblies $dll, 'System.Core', 'System.IO.Compression' }
    function Pump([int]$ms) { $e = [DateTime]::Now.AddMilliseconds($ms); do { Invoke-Tick; $f = New-Object Windows.Threading.DispatcherFrame; [void]$win.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::ApplicationIdle, [Action] { $f.Continue = $false }); $w = [Diagnostics.Stopwatch]::StartNew(); [Windows.Threading.Dispatcher]::PushFrame($f); if ($w.ElapsedMilliseconds -gt $script:hung) { $script:hung = $w.ElapsedMilliseconds }; Start-Sleep -Milliseconds 15 } while ([DateTime]::Now -lt $e) }
    function Ready { $e = [DateTime]::Now.AddSeconds(40); do { Pump 60 } while (($tr.busy -or $script:job) -and [DateTime]::Now -lt $e); if ($tr.busy -or $script:job) { throw 'The check did not finish' }; Pump 100 }
    function Click($b) { if (-not $b.IsEnabled -or -not $b.IsVisible) { throw "The button '$($b.Content)' is off" }; $b.RaiseEvent((New-Object Windows.RoutedEventArgs ([Windows.Controls.Primitives.ButtonBase]::ClickEvent))); Pump 80 }
    function Shot($n) { Pump 200; $r = $ui.Root; $w = [int]$r.ActualWidth; $h = [int]$r.ActualHeight; $b = New-Object Windows.Media.Imaging.RenderTargetBitmap $w, $h, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32); $d = New-Object Windows.Media.DrawingVisual; $c = $d.RenderOpen(); $a = New-Object Windows.Rect 0, 0, $w, $h; $c.DrawRectangle($win.Resources['Nav'], $null, $a); $v = New-Object Windows.Media.VisualBrush $r; $v.ViewboxUnits = 'Absolute'; $v.Viewbox = $a; $c.DrawRectangle($v, $null, $a); $c.Close(); $b.Render($d); $p = New-Object Windows.Media.Imaging.PngBitmapEncoder; $p.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b)); $s = [IO.File]::Create("$winWork\pic\$n.png"); $p.Save($s); $s.Close() }
    function Get-Texts($e) { for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($e); $i++) { $x = [Windows.Media.VisualTreeHelper]::GetChild($e, $i); if ($x -is [Windows.Controls.TextBlock]) { $x.Text } else { Get-Texts $x } } }
    function Size-To([int]$w, [int]$h) { $win.Width = $w; $win.Height = $h; Pump 150 }
    $bad = 0; $good = 0; $hung = 0; function Is($n, $g, $w) { if ("$g" -ceq "$w") { $script:good++ } else { $script:bad++; Write-Host "FAIL $n`: got '$g', want '$w'" -ForegroundColor Red } }
    $rsa = New-Object Security.Cryptography.RSACng 2048; $rq = New-Object Security.Cryptography.X509Certificates.CertificateRequest('CN=dm-test', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1); $c = $rq.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(1)); $pfx = New-Object Security.Cryptography.X509Certificates.X509Certificate2($c.Export('Pfx', 'x'), 'x')
    $pacs = New-Object Dm.TestPacs($tp); $sec = New-Object Dm.TestPacs($tp + 12); $sec.Cert = $pfx; $mute = New-Object Fake(($tp + 6), $null, $true, 0, 0); $mean = New-Object Fake(($tp + 1), ([byte[]](3, 0, 0, 0, 0, 4, 0, 1, 1, 3)), $false, 0, 0)
    [Dm.TroubleJob]::CommonPorts = [int[]]@($tp, ($tp + 48)); $win.ShowActivated = $false; $win.Topmost = $false; $win.Left = 0; $win.Top = 0; $win.Show(); Set-Theme; Set-Vis $ui.Guide $false; Size-To 1180 780
    # ---- from the menu, with an address of its own
    $ui.NavTrouble.IsChecked = $true; Pump 100; Is 'page' $page 'Trouble'; Is 'no servers: own address' $tr.own $true; Shot '01-empty'; $ui.TrHost.Text = "127.0.0.1:$($tp + 1)"; Click $ui.TrGo; Is 'button stops' $ui.TrGo.Content 'Stop'; Ready; Is 'port in the address' $ui.TrPort.Text ($tp + 1); Is 'own AE title' $ui.TrHead.Text 'The PACS does not know this program'; Is 'no button' $ui.TrFix.Visibility 'Collapsed'; Shot '02-unknown'
    Save-Trouble "$winWork\report.txt"; Is 'report saved' ([IO.File]::ReadAllText("$winWork\report.txt") -match 'does not know this program') $true
    $ui.TrHost.Text = '127.0.0.1'; $ui.TrPort.Text = "$($tp + 12)"; Click $ui.TrGo; Ready; Is 'TLS button' $ui.TrFix.Content 'Turn on TLS...'; Click $ui.TrFix; Is 'asks about the certificate' $ui.AskT.Text 'Trust this certificate?'; Shot '03-certificate'; Click $ui.AskOk; Ready; Is 'works after TLS' $ui.TrHead.Text 'Everything works'; Is 'settings are not touched by a typed address' "$($cfg.tls) $($cfg.thumb)" 'False '
    $ui.TrPort.Text = "$($tp + 6)"; $tr.tls = $false; Click $ui.TrGo; Pump 900; Shot '04-running'; $w = [Diagnostics.Stopwatch]::StartNew(); Click $ui.TrGo; Is 'stop answers at once' ($w.ElapsedMilliseconds -lt 1500) $true; Is 'stopped' "$($tr.busy) $($ui.TrMsg.Text)" 'False Stopped.'; Pump 1200; Is 'the old check does not come back' $ui.TrRes.Visibility 'Collapsed'
    # ---- from the Send page: a test that fails, then the way to the answer
    $nodeRows[0].Host = '127.0.0.1'; $nodeRows[0].Port = "$($tp + 40)"; $ui.SrvRae.Text = 'PACS'; $cfg.dicom = ''; Show-Page 'Send'; Pump 100; Is 'nothing to find out yet' $ui.SrvWhy.Visibility 'Collapsed'; Click $ui.SrvTest; Ready; Is 'link in the test' ($ui.AskB.Children[$ui.AskB.Children.Count - 1].Content) 'Find out why...'; Shot '05-test'; $link = $ui.AskB.Children[$ui.AskB.Children.Count - 1]; Click $ui.AskOk; Is 'link on the page' $ui.SrvWhy.IsVisible $true; Shot '06-send'
    Click $ui.SrvTest; Ready; $link = $ui.AskB.Children[$ui.AskB.Children.Count - 1]; Click $link; Is 'question closed, check runs' "$page $($ui.Ask.Visibility) $($tr.busy) $($tr.own)" 'Trouble Collapsed True False'; Ready; Is 'right port' $ui.TrFix.Content "Use port $tp"; $row = $ui.TrSteps.ItemContainerGenerator.ContainerFromIndex(3); Is 'the steps follow the check' (@(Get-Texts $row) -join ' ' -match 'Port \d+ Refused') $true
    foreach ($s in @(980, 620), @(1024, 700), @(1180, 780), @(1920, 1040)) { Size-To $s[0] $s[1]; Shot "07-port-$($s[0])x$($s[1])" }; $cfg.theme = 2; Set-Theme; Size-To 1180 780; Shot '08-port-dark'; Size-To 980 620; Shot '08-port-dark-980x620'; Size-To 1180 780
    Click $ui.TrFix; Ready; Is 'the button changed the server' "$($nodeRows[0].Port) $($ui.TrHead.Text)" "$tp Everything works"; Shot '09-works-dark'; $cfg.theme = 1; Set-Theme; Show-Page 'Send'; Is 'server is fine again' "$($ui.SrvWhy.Visibility) $($nodeRows[0].Status)" 'Collapsed Ready'
    # ---- TLS on a server that is added, together with another one
    Add-Node $null; $nodeRows[1].Host = '127.0.0.1'; $nodeRows[1].Port = "$($tp + 12)"; $nodeRows[1].Status = 'The connection was cut'; Update-Page; Is 'names the server' $ui.SrvWhy.Content "Find out why 127.0.0.1, port $($tp + 12) does not work..."; Click $ui.SrvWhy; Ready; Click $ui.TrFix; Is 'says that it is for all' (($ui.AskB.Children | ForEach-Object Text) -join ' ' -match 'all your servers') $true; Click $ui.AskOk; Ready; Is 'TLS saved' "$($cfg.tls) $($cfg.thumb -eq $pfx.Thumbprint) $($ui.SrvTls.IsChecked) $($ui.TrHead.Text)" 'True True True Everything works'
    $ui.TrWhich.SelectedIndex = 0; Pump 60; Is 'choosing another server clears the answer' "$($ui.TrRes.Visibility) $($tr.node -eq $nodeRows[0])" 'Collapsed True'; $ui.TrWhich.SelectedIndex = 2; Pump 60; Is 'own address again' "$($tr.own) $($ui.TrOwn.Visibility)" 'True Visible'
    # A page that fits never scrolls, and a wide window does not stretch it
    Click $ui.TrGo; Ready; foreach ($s in @(980, 620), @(1024, 700), @(1180, 780), @(1920, 1040)) { Size-To $s[0] $s[1]; $sv = [Windows.Media.VisualTreeHelper]::GetParent($ui.TrRes); while ($sv -isnot [Windows.Controls.ScrollViewer]) { $sv = [Windows.Media.VisualTreeHelper]::GetParent($sv) }; Write-Host "$($win.ActualWidth)x$($win.ActualHeight): page $([int]$ui.PTrouble.ActualWidth), card $([int]$ui.TrRes.ActualWidth), hidden by scrolling $([int]$sv.ScrollableHeight)"; Is 'at most 900 wide' ($ui.TrRes.ActualWidth -le 902) $true; if ($s[1] -ge 780) { Is "no scrolling at $($s[0])x$($s[1])" ([int]$sv.ScrollableHeight) 0 } }
    Is 'log without errors' (@($logRows | Where-Object L -eq 'error' | ForEach-Object X) -join ' | ') ''; $script:quit = $true; $win.Close(); $pacs.Close(); $sec.Close(); $mute.Close(); $mean.Close(); $pfx.Reset(); $rsa.Dispose(); Unlock-Data
    Write-Host "$good passed, $bad failed, longest stop of the window $hung ms (PowerShell $($PSVersionTable.PSVersion))"; if ($bad) { exit 1 }; return
}
. "$PSScriptRoot\Load.ps1"
$bad = 0; $good = 0; $none = [int[]]@(($Port + 48), ($Port + 49)); $longest = 0
function Is($n, $g, $w) { if ("$g" -ceq "$w") { $script:good++ } else { $script:bad++; Write-Host "FAIL $n`: got '$g', want '$w'" -ForegroundColor Red } }
function Check([int]$p, [int[]]$others = $none, [bool]$tls = $false, [string]$thumb = '', [string]$called = 'PACS', [string]$to = '127.0.0.1') {
    $j = New-Object Dm.TroubleJob $to, $p, $tls, $thumb, 'MIGRATOR', $called, $null; $j.Ports = $others; $w = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); while ($j.Running) { Start-Sleep -Milliseconds 20 }
    $s = $w.Elapsed.TotalSeconds; if ($s -gt $script:longest) { $script:longest = $s }; if ($s -gt 15) { Is "time for port $p" $s 'under 15' }; if ($Show) { Write-Host ('{0,5:0.0} s  {1}' -f $s, $j.Result.Head); $j.Report() | Out-Host }; $j
}
function States($j) { ($j.Steps | ForEach-Object State) -join ' ' }
$no = { param($result, $source, $reason) , [byte[]](3, 0, 0, 0, 0, 4, 0, $result, $source, $reason) }
$pacs = New-Object Dm.TestPacs($Port); $close = New-Object Collections.ArrayList

# ---- works
$j = Check $Port; Is 'works' $j.Result.Code 'works'; Is 'works: all steps' (States $j) 'ok ok ok ok ok ok ok ok'; Is 'works: only the set port is used' ($j.Report() -match "Port 2194") $false; Is 'nothing is sent' $pacs.Got 0; Is 'level' $j.Result.Level 'ok'
$pacs.RefuseTs = '1.2.840.10008.1.2.5'; $j = Check $Port; Is 'RLE is told but no fault' "$($j.Result.Code) $($j.Steps[7].Detail)" 'works Accepts uncompressed, JPEG, JPEG lossless, JPEG 2000. Not RLE'
$pacs.RefuseTs = '1.2.840.10008.1.2,1.2.840.10008.1.2.1,1.2.840.10008.1.2.5,1.2.840.10008.1.2.4.50,1.2.840.10008.1.2.4.70,1.2.840.10008.1.2.4.90'; $j = Check $Port; Is 'accepts nothing at all' $j.Result.Code 'echo'; $pacs.RefuseTs = ''
# ---- AE titles
$pacs.Accept = 'RIGHT'; $j = Check $Port; Is 'wrong AE title of the PACS' $j.Result.Code 'called'; Is 'the AE step fails' (States $j) 'ok ok ok ok ok bad skip skip'; Is 'right AE title' (Check $Port -called 'RIGHT').Result.Code 'works'; Is 'no AE title given' (Check $Port -called '').Result.Head 'The PACS wants to be called by its AE title'; $pacs.Accept = ''
[void]$close.Add((New-Object Fake(($Port + 1), (& $no 1 1 3), $false, 0, 0))); $j = Check ($Port + 1); Is 'own AE title is not known' $j.Result.Code 'calling'; Is 'says what to add' ($j.Result.Do -match 'MIGRATOR with the address 127\.0\.0\.1') $true
# ---- busy, refused without a reason, cancelled
[void]$close.Add((New-Object Fake(($Port + 2), (& $no 2 3 2), $false, 0, 0))); Is 'too many connections' (Check ($Port + 2)).Result.Code 'busy'
[void]$close.Add((New-Object Fake(($Port + 3), (& $no 2 3 1), $false, 0, 0))); Is 'busy for a moment' (Check ($Port + 3)).Result.Code 'busy'
[void]$close.Add((New-Object Fake(($Port + 4), (& $no 1 1 1), $false, 0, 0))); Is 'refused without a reason' (Check ($Port + 4)).Result.Code 'refused'
[void]$close.Add((New-Object Fake(($Port + 5), [byte[]](7, 0, 0, 0, 0, 4, 0, 0, 0, 0), $false, 0, 0))); Is 'cancelled' (Check ($Port + 5)).Result.Code 'refused'
# ---- nothing listens, silent, closes at once, garbage, a web server
$j = Check ($Port + 40); Is 'nothing listens' $j.Result.Code 'nothing'; Is 'nothing listens: steps' (States $j) 'ok ok ok bad skip skip skip skip'
[void]$close.Add((New-Object Fake(($Port + 6), $null, $true, 0, 0))); $j = Check ($Port + 6); Is 'silent' $j.Result.Code 'silent'
[void]$close.Add((New-Object Fake(($Port + 7), $null, $false, 0, 0))); $j = Check ($Port + 7); Is 'closes at once' $j.Result.Code 'blocked'; Is 'names this computer' ($j.Result.Do -match '127\.0\.0\.1') $true
$g = New-Object byte[] 400; (New-Object Random 7).NextBytes($g); $g[0] = 0x55; [void]$close.Add((New-Object Fake(($Port + 8), $g, $false, 0, 0))); Is 'garbage' (Check ($Port + 8)).Result.Code 'other'
[void]$close.Add((New-Object Fake(($Port + 9), [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 400 Bad Request`r`nConnection: close`r`n`r`n"), $false, 0, 0))); Is 'a web server' (Check ($Port + 9)).Result.Code 'other'
[void]$close.Add((New-Object Fake(($Port + 10), [byte[]](2, 0, 0, 0, 0, 200, 1, 2, 3), $true, 0, 0))); Is 'half an answer' ((Check ($Port + 10)).Result.Code -match '^(silent|other)$') $true
# ---- slow
[void]$close.Add((New-Object Fake(($Port + 11), $null, $false, 3000, $Port))); $j = Check ($Port + 11); Is 'slow' "$($j.Result.Code) $($j.Steps[6].State)" 'slow warn'
# ---- another port. The set port refuses, is something else, or is silent
$j = Check ($Port + 40) ($none + $Port); Is 'other port' "$($j.Result.Code) $($j.Result.Fix) $($j.Result.Port) $($j.Result.Tls)" "port port $Port False"
$j = Check ($Port + 9) ($none + $Port); Is 'other port when a web server answers' "$($j.Result.Code) $($j.Result.Port)" "port $Port"
$j = Check ($Port + 40) ([int[]]@(($Port + 9), ($Port + 7))); Is 'other ports that are no PACS' "$($j.Result.Code) $($j.Result.Fix)" 'nothing '
$j = Check ($Port + 40) ([int[]]@(($Port + 1), $Port)); Is 'the port that lets us in wins' $j.Result.Port $Port
# ---- TLS. The certificate is made in memory and never installed
$rsa = New-Object Security.Cryptography.RSACng 2048; $rq = New-Object Security.Cryptography.X509Certificates.CertificateRequest('CN=dm-test', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1); $c = $rq.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(1)); $pfx = New-Object Security.Cryptography.X509Certificates.X509Certificate2($c.Export('Pfx', 'x'), 'x')
$sec = New-Object Dm.TestPacs($Port + 12); $sec.Cert = $pfx
try {
    $j = Check ($Port + 12); Is 'TLS only' "$($j.Result.Code) $($j.Result.Fix) $($j.Result.Tls) $($j.Result.Thumb -eq $pfx.Thumbprint)" 'tls tls True True'
    $j = Check ($Port + 12) -tls $true; Is 'certificate not trusted' "$($j.Result.Code) $($j.Result.Fix) $($j.Result.Cert)" 'cert cert CN=dm-test'; Is 'certificate: steps' (States $j) 'ok ok ok ok bad ok ok ok'
    Is 'certificate trusted by fingerprint' (Check ($Port + 12) -tls $true -thumb $pfx.Thumbprint).Result.Code 'works'
    $j = Check ($Port + 40) ([int[]]@(($Port + 48), ($Port + 12))); Is 'other port with TLS' "$($j.Result.Code) $($j.Result.Port) $($j.Result.Tls)" "port $($Port + 12) True"
    $sec.Accept = 'RIGHT'; Is 'wrong AE title with TLS' (Check ($Port + 12) -tls $true -thumb $pfx.Thumbprint).Result.Code 'called'
} finally { $sec.Close(); $pfx.Reset(); $rsa.Dispose() }
$j = Check $Port -tls $true; Is 'TLS is on but not used' "$($j.Result.Code) $($j.Result.Fix) $($j.Result.Tls)" 'plain plain False'
# ---- a name with 70 letters cannot exist, so Windows says no without asking anybody
$j = Check $Port -to ('x' * 70); Is 'name not found' "$($j.Result.Code) $(States $j)" 'name ok bad skip skip skip skip skip skip'
# ---- the formats of scanned files
$pacs.RefuseTs = '1.2.840.10008.1.2.4.90'; Is 'refused format is no fault without files' (Check $Port).Result.Code 'works'
$dir = Join-Path $Work 'scan'; if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }; [void](New-Item -ItemType Directory "$dir\in", "$dir\home" -Force); [Dm.Gen]::Many("$dir\in", 60, 2000, $true); $s = New-Object Dm.Scanner("$dir\in", "$dir\home", $false, $null); [void]$s.Start(); while ($s.Running) { Start-Sleep -Milliseconds 20 }
function Files { $j = New-Object Dm.TroubleJob '127.0.0.1', $Port, $false, '', 'MIGRATOR', 'PACS', $s.Result; $j.Ports = $none; [void]$j.Start(); while ($j.Running) { Start-Sleep -Milliseconds 20 }; $j }
$pacs.RefuseTs = ''; $j = Files; Is 'accepts the files' "$($j.Result.Code) $($j.Steps[7].Detail)" 'works Accepts everything in your files'; $pacs.RefuseTs = '1.2.840.10008.1.2.4.50,1.2.840.10008.1.2.4.70,1.2.840.10008.1.2.4.90'; $j = Files; Is 'JPEG in the files is refused' "$($j.Result.Code) $($j.Result.Level)" 'formats warn'; Is 'names the format' ($j.Result.Do -match 'does not accept: JPEG') $true; if ($Show) { $j.Report() | Out-Host }; $pacs.RefuseTs = ''
# ---- stop, the whole time and the report
$j = New-Object Dm.TroubleJob '127.0.0.1', ($Port + 6), $false, '', 'MIGRATOR', 'PACS', $null; $j.Ports = $none; [void]$j.Start(); Start-Sleep -Milliseconds 900; $w = [Diagnostics.Stopwatch]::StartNew(); $j.Stop = $true; while ($j.Running) { Start-Sleep -Milliseconds 5 }; Is 'stops at once' ($w.ElapsedMilliseconds -lt 1500) $true; Is 'stopped' "$($j.Result.Code) $($j.Steps[7].State)" 'stopped skip'
$j = New-Object Dm.TroubleJob '127.0.0.1', ($Port + 6), $false, '', 'MIGRATOR', 'PACS', $null; $j.Ports = $none; $j.LimitMs = 2500; $w.Restart(); [void]$j.Start(); while ($j.Running) { Start-Sleep -Milliseconds 5 }; Is 'the limit is kept' ($w.ElapsedMilliseconds -lt 4000) $true; Is 'still a conclusion' $j.Result.Code 'silent'
$r = (Check $Port).Report(); Is 'report' ($r -match 'Everything works' -and $r -match 'AE title MIGRATOR' -and $r -match 'OK      Image formats' -and $r -match 'No images were sent') $true; Is 'report is plain text' ($r -match '[^\x09\x0A\x0D\x20-\x7E]') $false
# ---- needs a real network, so only the conclusion is tested, not the check in front of it
function Judge([hashtable]$h) { $f = New-Object Dm.Facts; $f.Host = 'pacs.example'; $f.Port = 104; $f.Calling = 'MIGRATOR'; $f.Called = 'PACS'; $f.Own = '192.0.2.7'; foreach ($k in $h.Keys) { $f.$k = $h[$k] }; $f.Judge() }
Is 'no network' (Judge @{ Adapter = $false; Dns = 'none' }).Code 'net'; Is 'no gateway' (Judge @{ Gateway = $false; Dns = 'none' }).Code 'net'; Is 'no route' (Judge @{ Route = $false }).Code 'net'; Is 'the DNS is silent' (Judge @{ Dns = 'silent' }).Code 'dns'
Is 'firewall, answers ping' (Judge @{ Reach = 'silent'; Ping = $true }).Code 'firewall'; Is 'firewall, another port answers' (Judge @{ Reach = 'silent'; Alive = $true }).Code 'firewall'; Is 'nothing answers' (Judge @{ Reach = 'silent' }).Code 'down'; Is 'stopped on this computer' (Judge @{ Reach = 'denied' }).Head 'This computer stops the connection'
Is 'no gateway is fine when the port answers' (Judge @{ Gateway = $false; Reach = 'refused' }).Code 'nothing'; Is 'some formats' (Judge @{ Set = $(Check $Port).F.Set; No = 1; Kinds = 5; NoNames = 'RLE' }).Level 'warn'; Is 'no formats' (Judge @{ Set = $(Check $Port).F.Set; No = 5; Kinds = 5 }).Level 'bad'
$pacs.Close(); foreach ($x in $close) { $x.Close() }
Write-Host ("$good passed, $bad failed, longest check {0:0.0} s (PowerShell $($PSVersionTable.PSVersion))" -f $longest); if ($bad) { exit 1 }; exit 0
