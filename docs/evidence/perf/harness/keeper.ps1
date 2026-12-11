# Sidecar for one smoke2.sh run (its own processes only). A leftover guard on this PC (test-cpu-cap.ps1, running since
# 2026-12-06) pins every node.exe under a gpu-run.mjs tree to logical cores 12-15 at Idle priority, and the player the
# job starts inherits both. This keeper:
#  - keeps the run's own gpu-run node out of Idle while it waits for the GPU lock (logged);
#  - once the run's own player (OpenCity.exe under that node) appears, gives it what gpu-run's governor means it to have:
#    BelowNormal and every logical core (the governor's job-object CPU cap stays as it is), and logs what it found;
#  - logs the unity-run slots held when the lock is taken and whenever they change. Exits when the node exits.
param([int]$NodePid, [string]$RunLog, [string]$OutLog)
$held = $false; $lastSlots = $null; $player = $null
$full = [IntPtr]([int64][math]::Pow(2, [Environment]::ProcessorCount) - 1)
function Write-Note([string]$s) { Add-Content -Path $OutLog -Value ("[keeper] {0} {1}" -f (Get-Date -Format HH:mm:ss), $s) }
function Find-Player {
  $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name
  $byId = @{}; foreach ($p in $all) { $byId[[int]$p.ProcessId] = $p }
  foreach ($p in $all) {
    if ($p.Name -ne 'OpenCity.exe') { continue }
    $id = [int]$p.ParentProcessId; $n = 0
    while ($id -and $n -lt 12) { if ($id -eq $NodePid) { return [int]$p.ProcessId }; $q = $byId[$id]; if (-not $q) { break }; $id = [int]$q.ParentProcessId; $n++ }
  }
  return $null
}
while ($true) {
  $p = Get-Process -Id $NodePid -ErrorAction SilentlyContinue
  if (-not $p) { Write-Note "node $NodePid gone"; break }
  if (-not $held) {
    try { if ($p.PriorityClass -eq 'Idle') { $p.PriorityClass = 'BelowNormal'; Write-Note "node $NodePid Idle -> BelowNormal" } } catch {}
    if ((Test-Path $RunLog) -and (Select-String -Path $RunLog -Pattern '\[lock\] held' -Quiet)) {
      $held = $true
      Write-Note ("lock held; node priority {0}, affinity 0x{1:X}" -f $p.PriorityClass, [int64]$p.ProcessorAffinity)
    }
  }
  if ($held) {
    if (-not $player) { $player = Find-Player }
    if ($player) {
      $g = Get-Process -Id $player -ErrorAction SilentlyContinue
      if ($g) {
        try {
          $was = "{0} 0x{1:X}" -f $g.PriorityClass, [int64]$g.ProcessorAffinity
          $changed = $false
          if ($g.PriorityClass -eq 'Idle') { $g.PriorityClass = 'BelowNormal'; $changed = $true }
          if ([int64]$g.ProcessorAffinity -ne [int64]$full) { $g.ProcessorAffinity = $full; $changed = $true }
          if ($changed) { $g.Refresh(); Write-Note ("player {0}: {1} -> {2} 0x{3:X}" -f $player, $was, $g.PriorityClass, [int64]$g.ProcessorAffinity) }
          elseif (-not $script:told) { Write-Note ("player {0}: {1}, left as it is" -f $player, $was); $script:told = $true }
        } catch { Write-Note "player $player : $($_.Exception.Message)" }
      }
    }
    $slots = (Get-ChildItem 'C:\UnitySlots\.locks' -Filter '*.held' -ErrorAction SilentlyContinue | ForEach-Object Name) -join ' '
    if ($slots -ne $lastSlots) { Write-Note ("slots held: [{0}]" -f $slots); $lastSlots = $slots }
    Start-Sleep -Seconds 2
  } else { Start-Sleep -Seconds 2 }
}
