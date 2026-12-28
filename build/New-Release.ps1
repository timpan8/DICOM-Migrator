# Makes the files that an update needs, beside a built DICOM-Migrator.ps1: version.txt for a source, and .sha256 for "Update from file"
#   powershell -File New-Release.ps1 -File DICOM-Migrator.ps1 -Out <folder> -News 'One line', 'One more'
param([Parameter(Mandatory = $true)][string]$File, [Parameter(Mandatory = $true)][string]$Out, [string[]]$News = @())
$ErrorActionPreference = 'Stop'; $File = (Resolve-Path -LiteralPath $File).ProviderPath; $m = [regex]::Match([IO.File]::ReadAllText($File), "(?m)^\`$AppVersion = '([0-9][0-9.]*)'"); if (-not $m.Success) { throw 'The file has no version. Build it first' }
[void](New-Item -ItemType Directory -Force $Out); $Out = (Resolve-Path -LiteralPath $Out).ProviderPath; $to = Join-Path $Out 'DICOM-Migrator.ps1'; if ($File -ne $to) { Copy-Item -LiteralPath $File -Destination $to }
$sha = (Get-FileHash -LiteralPath $to -Algorithm SHA256).Hash.ToLowerInvariant(); [IO.File]::WriteAllText("$to.sha256", "$sha  DICOM-Migrator.ps1`n")
[IO.File]::WriteAllText((Join-Path $Out 'version.txt'), (@("version: $($m.Groups[1].Value)", 'file: DICOM-Migrator.ps1', "sha256: $sha") + @($News | ForEach-Object { "news: $_" }) -join "`n") + "`n"); "Version $($m.Groups[1].Value) in $Out"
