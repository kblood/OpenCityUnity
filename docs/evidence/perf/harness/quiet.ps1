# Waits until this PC's CPU load (Win32_Processor LoadPercentage, all cores) averages under -Below % over the last
# -Window samples taken 2 s apart, or -MaxMinutes pass. Prints the average it started at.
param([double]$Below = 35, [int]$Window = 10, [double]$MaxMinutes = 40)
$q = New-Object System.Collections.Generic.Queue[double]
$end = (Get-Date).AddMinutes($MaxMinutes)
while ($true) {
  $l = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
  $q.Enqueue([double]$l); if ($q.Count -gt $Window) { [void]$q.Dequeue() }
  $avg = ($q | Measure-Object -Average).Average
  if ($q.Count -ge $Window -and $avg -lt $Below) { "quiet: CPU {0:N1} % over the last {1} samples" -f $avg, $Window; exit 0 }
  if ((Get-Date) -gt $end) { "not quiet after $MaxMinutes min: CPU {0:N1} %" -f $avg; exit 1 }
  Start-Sleep -Seconds 2
}
