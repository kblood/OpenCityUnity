# Runs tools/private-desktop.ps1 as background work: below normal priority and not on every CPU thread. The editor and its
# shader compilers (one per thread, 100 % CPU for a cold build) inherit both, so game runs and the desktop stay responsive.
# OPENCITY_EDITOR_AFFINITY: the affinity mask (decimal), empty for no limit. A limit that cannot be set never stops the run.
try {
  $me = [System.Diagnostics.Process]::GetCurrentProcess()
  $me.PriorityClass = 'BelowNormal'
  if ($env:OPENCITY_EDITOR_AFFINITY -match '^[1-9]\d*$') { $me.ProcessorAffinity = [IntPtr][long]$env:OPENCITY_EDITOR_AFFINITY }
  [Console]::Error.WriteLine("[editor-background] priority $($me.PriorityClass), affinity mask $($me.ProcessorAffinity)")
} catch { [Console]::Error.WriteLine("[editor-background] not limited: $($_.Exception.Message)") }
& (Join-Path $PSScriptRoot 'private-desktop.ps1')
exit $LASTEXITCODE
