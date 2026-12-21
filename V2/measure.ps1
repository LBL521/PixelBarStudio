param([string]$name="PixelBarPocketPlus",[int]$seconds=30)
$p=Get-Process -Name $name -ErrorAction Stop
$start=$p.CPU
$t=[Diagnostics.Stopwatch]::StartNew()
$samples=foreach($i in 1..$seconds){Start-Sleep -Seconds 1;$p.Refresh();if($p.HasExited){throw "Exited"};[math]::Round($p.PrivateMemorySize64/1MB,2)}
"$name pid=$($p.Id) privateMiB first=$($samples[0]) last=$($samples[-1]) peak=$(($samples|Measure-Object -Maximum).Maximum) WS=$([math]::Round($p.WorkingSet64/1MB,1)) cpu%=$([math]::Round(100*($p.CPU-$start)/$t.Elapsed.TotalSeconds/[environment]::ProcessorCount,3)) seconds=$seconds threads=$($p.Threads.Count) handles=$($p.HandleCount)"
