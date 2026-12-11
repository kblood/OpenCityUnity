#!/bin/bash
# usage: ZIP=Builds/<zip> smoke2.sh RUN "route options" TIERS...   (GPUOPTS=--local for this PC)
# As smoke2.sh plus, with QUIET=N, a wait until the CPU load averages under N % for 20 s. As smoke.sh, but a local run only waits for free unity-run slots, then queues on the GPU lock like any job; keeper.ps1
# keeps this run's own gpu-run node out of Idle while it is queued and logs the slots held during the run.
cd C:/Devstuff/GameDev/temp/ocu-perf
R=$1; OPTS=$2; shift 2
WARM=${WARM:-300}; FRAMES=${FRAMES:-1200}
GR=C:/Devstuff/GameDev/temp/oc-perf/scripts/gpu-run.mjs
PR=C:/Devstuff/GameDev/temp/perf-raw
code=0
for t in "$@"; do
  l=$(echo $t | tr A-Z a-z)
  RL=$PR/$R-$l.run.log; KL=$PR/$R-$l.keeper.log; : > $RL; : > $KL
  if [ "$GPUOPTS" = "--local" ]; then
    n=0; while ls /c/UnitySlots/.locks/*.held >/dev/null 2>&1; do
      [ $n -eq 0 ] && echo "[smoke] $R waiting for slots: $(ls /c/UnitySlots/.locks/*.held 2>/dev/null | tr '\n' ' ')"; n=1; sleep 15; done
  fi
  [ "$GPUOPTS" = "--local" ] && [ -n "$QUIET" ] && echo "[smoke] $R $(powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$(cygpath -w $PR/quiet.ps1)" -Below $QUIET -Window 10 -MaxMinutes 60) $(date +%H:%M:%S)"
  echo "[smoke] $R $t start $(date +%H:%M:%S) gpu lock owners $(ls /c/Devstuff/GameDev/OpenCity/.build-lock-v4/owner-*.json 2>/dev/null | wc -l) queue $(ls /c/Devstuff/GameDev/OpenCity/.build-lock-v4-queue/ticket-*.json 2>/dev/null | wc -l)"
  OPENCITY_LOCK_ROOT=C:/Devstuff/GameDev/OpenCity node $GR --artifact=$ZIP --lane=perf $GPUOPTS -- \
    OpenCity.exe -screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -force-d3d12 $UNITYARGS -logFile test-results/$R/$l/player.log -- \
    --smoke look --tier=$t --warmup $WARM --frames $FRAMES --out test-results/$R/$l $OPTS > $RL 2>&1 &
  np=$!; wp=$(cat /proc/$np/winpid 2>/dev/null)
  echo "[smoke] $R $t node pid $wp"
  [ -n "$wp" ] && [ "$GPUOPTS" = "--local" ] && powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$(cygpath -w $PR/keeper.ps1)" -NodePid $wp -RunLog "$(cygpath -w $RL)" -OutLog "$(cygpath -w $KL)" </dev/null >/dev/null 2>&1 &
  kp=$!
  wait $np; c=$?
  wait $kp 2>/dev/null
  cat $RL; cat $KL
  echo "[smoke] $R $t exit $c $(date +%H:%M:%S)"; [ $c -ne 0 ] && code=$c
  mkdir -p $PR/$R/$l && cp -r test-results/$R/$l/. $PR/$R/$l/ 2>/dev/null && rm -rf test-results/$R/$l
done
rmdir test-results/$R 2>/dev/null
exit $code
