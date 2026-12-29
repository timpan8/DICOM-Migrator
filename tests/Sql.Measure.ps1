# What the built-in database costs a scan: no database, on, and on with all tags. Files of 3, 60 and 500 KB, on 2 processors as on a small server.
# Run it when the computer has nothing else to do. Below 5 percent for "on" is the limit for having it chosen from the start. -Quick only shows that it works
param([int]$Cpu = 2, [switch]$Quick)
$load = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average; if ($load -gt 20) { "NOTE: the processors are $([int]$load) % busy already. The times cannot be trusted, only the processor time" }
foreach ($x in @(3000, 20000), @(60000, 20000), @(500000, 4000)) { $n = if ($Quick) { 300 } else { $x[1] }; & "$PSScriptRoot\SqlBuiltIn.Tests.ps1" -Only '^Scan of' -Scan $n -Sizes $x[0] -Cpu $Cpu | Where-Object { $_ -notlike 'SQLite*' } }
