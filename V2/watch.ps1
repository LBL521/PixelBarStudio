param([int]$seconds=90,[string]$log='')
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class BarMetrics {
 [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr process,int flag);
}
"@
$p=Get-Process -Name PixelBarV2
$start=$p.CPU
$clock=[Diagnostics.Stopwatch]::StartNew()
$data=for($i=0;$i -le $seconds;$i++){
 if($i){Start-Sleep -Milliseconds 1000}
 $p.Refresh()
 if($p.HasExited){throw 'Exited'}
 [PSCustomObject]@{sample=$i;pid=$p.Id;private=[math]::Round($p.PrivateMemorySize64/1MB,2);ws=[math]::Round($p.WorkingSet64/1MB,2);handles=$p.HandleCount;threads=$p.Threads.Count;gdi=[BarMetrics]::GetGuiResources($p.Handle,0);user=[BarMetrics]::GetGuiResources($p.Handle,1);hidden=($p.MainWindowHandle -eq 0);cpu=$p.CPU}
}
if($log){$data|Export-Csv -LiteralPath $log -Encoding UTF8}
$data|Where-Object {($_.sample%15) -eq 0 -or $_.sample -eq $seconds}|Format-Table -AutoSize
"avg CPU % "+[math]::Round(100*($p.CPU-$start)/$clock.Elapsed.TotalSeconds/[Environment]::ProcessorCount,3)
$data|Measure-Object -Property private,handles,threads,gdi,user -Minimum -Average -Maximum|Format-Table Property,Minimum,Average,Maximum
