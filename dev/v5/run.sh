#!/bin/bash
# SPT 5: builds and installs the mod and the test driver, plays practice sieges as a test profile, and reports.
#   bash dev/v5/run.sh [sieges=2] [minutes=30]
# SIEGE_* in the environment go through to the driver (see Driver.cs); god mode, fast timings and auto-kill are on unless
# set empty. Each run's logs and screenshots are kept in dev/v5/runs/<time>. It plays on this install's own server, started
# and stopped here, unless SIEGE_SERVER names another (whose profiles are SIEGE_PROFILES).
P="/c/Users/Haze_of_dream/AppData/Roaming/SPT Plugin Development/HideoutLastStand"
SPT="/c/Users/Haze_of_dream/AppData/Roaming/SPT 5"
B="$SPT/BepInEx"
RT="$SPT/SPT_Runtime"
PROFILES="${SIEGE_PROFILES:-$RT/user/profiles}"
TOKEN="${SIEGE_TOKEN:-6b2d7f6c1e7a1c3d54b8377d}"
SERVER="${SIEGE_SERVER:-https://127.0.0.1:6969}"
LOOPS="${1:-2}"; MINUTES="${2:-30}"
RUN="$P/dev/v5/runs/$(date +%m%d-%H%M%S)"

tasklist | grep -qi EscapeFromTarkov && { echo "The game is running: close it first."; exit 1; }
cd "$P" || exit 1
if ! out=$(dotnet build HideoutLastStand.csproj -c Release -p:Install=true -nologo 2>&1); then echo "BUILD FAILED"; echo "$out" | grep -E ": error " | sort -u | cut -c1-240 | head -20; exit 2; fi
for proj in dev/v5/HideoutSiege.Dev.csproj dev/v5/hang/Hang.csproj; do
  if ! out=$(dotnet build $proj -c Release -nologo 2>&1); then echo "BUILD FAILED: $proj"; echo "$out" | grep -E ": error " | sort -u | cut -c1-240 | head -20; exit 2; fi
done
mkdir -p "$B/plugins/HideoutSiege.Dev" "$RUN" "$P/dev/v5/backups"
rm -rf "$B/plugins/HideoutSiege.Dev/shots"
cp "$B/LogOutput.log" "$RUN/before.LogOutput.log" 2>/dev/null
cp dev/v5/bin/Release/HideoutSiege.Dev.dll "$B/plugins/HideoutSiege.Dev/"
cp "$PROFILES/$TOKEN.json" "$P/dev/v5/backups/$TOKEN-$(date +%m%d-%H%M%S).json" || { echo "Couldn't back up the test profile."; exit 3; }

server=""
if [ -z "$SIEGE_SERVER" ]; then
  tasklist | grep -qi "SPT.Server" && { echo "This install's SPT server is already running: close it first."; exit 1; }
  server=$(powershell -NoProfile -Command "\$p = Start-Process -FilePath '$(cygpath -w "$RT")\\SPT.Server.exe' -WorkingDirectory '$(cygpath -w "$RT")' -WindowStyle Minimized -PassThru; \$p.Id" | tr -d '\r')
  for i in $(seq 90); do netstat -ano | grep -q "127.0.0.1:6969 .*LISTENING\|0.0.0.0:6969 .*LISTENING" && break; sleep 2; done
  netstat -ano | grep -q ":6969 .*LISTENING" || { echo "The server (pid $server) didn't come up."; taskkill //PID "$server" //F >/dev/null 2>&1; exit 3; }
  trap 'taskkill //PID "$server" //F >/dev/null 2>&1' EXIT
  sleep 5
  echo "Server started (pid $server)."
fi

export SIEGE_LOOPS="$LOOPS" SIEGE_QUIT=1 SIEGE_GOD="${SIEGE_GOD-1}" SIEGE_FAST="${SIEGE_FAST-1}" SIEGE_AUTOKILL="${SIEGE_AUTOKILL-25}"
for v in SIEGE_GOD SIEGE_FAST SIEGE_AUTOKILL; do [ -z "${!v}" ] && unset $v; done
pid=$(powershell -NoProfile -Command "\$p = Start-Process -FilePath '$(cygpath -w "$SPT")\\EscapeFromTarkov.exe' -WorkingDirectory '$(cygpath -w "$SPT")' -ArgumentList '-force-gfx-jobs native -token=$TOKEN -config={''BackendUrl'':''$SERVER'',''Version'':''live'',''MatchingVersion'':''live''}' -PassThru; \$p.Id" | tr -d '\r')
echo "Game started (pid $pid), $LOOPS sieges, up to $MINUTES min. Output: $RUN"

L="$B/LogOutput.log"; T="$B/HideoutSiege.trace.log"
started=$(date +%s); result="TIMED OUT"; stale=0
sleep 30
while [ $(( $(date +%s) - started )) -lt $((MINUTES * 60)) ]; do
  if ! tasklist //FI "PID eq $pid" | grep -q "$pid"; then result="GAME CLOSED"; break; fi
  grep -aq "\[test\] All sieges done" "$L" 2>/dev/null && result="DONE"
  grep -aq "\[test\] FAILED" "$L" 2>/dev/null && { result="FAILED"; break; }
  # Frozen: the trace silent for 2 minutes and Windows says it's not responding. Its threads are read before it's closed.
  responding=$(powershell -NoProfile -Command "(Get-Process -Id $pid -ErrorAction SilentlyContinue).Responding" | tr -d '\r')
  # Only this game's trace counts: the last one's is still there while it boots.
  written=$(stat -c %Y "$T" 2>/dev/null || echo 0)
  if [ "$responding" = "False" ] && [ "$written" -ge "$started" ] && [ $(( $(date +%s) - written )) -gt 120 ]; then
    result="FROZE"
    timeout 600 dotnet "$P/dev/v5/hang/bin/Release/Hang.dll" "$pid" "$(cygpath -w "$RUN")\\hang.txt" > "$RUN/hang.err" 2>&1
    break
  fi
  [ "$result" = "DONE" ] && { sleep 15; break; }
  sleep 10
done
tasklist //FI "PID eq $pid" | grep -q "$pid" && taskkill //PID "$pid" //F >/dev/null 2>&1
sleep 3
[ -n "$server" ] && cp "$RT/user/logs/spt/$(ls -t "$RT/user/logs/spt" | head -1)" "$RUN/server.log" 2>/dev/null

cp "$L" "$RUN/" 2>/dev/null; cp "$T" "$RUN/" 2>/dev/null; cp -r "$B/plugins/HideoutSiege.Dev/shots" "$RUN/" 2>/dev/null
find "$SPT" -maxdepth 1 -name "tushonka.fault.*.log" -newermt "@$started" -exec cp {} "$RUN/" \; 2>/dev/null
echo "=== $result after $(( ($(date +%s) - started) / 60 )) min"
grep -a "\[test\]" "$RUN/LogOutput.log" | grep -v "\[test\] t phase" | cut -c1-200 | tail -30
echo "--- siege"
grep -aE "\[siege\] (Tier|Cinematic|Prep|Fighting|Won|Lost|Charge going on|Clear of the door|Couldn't|The one with)|\[map\] Ready|WRN siege|ERR siege" "$RUN/HideoutSiege.trace.log" | cut -c1-220 | tail -40
echo "--- errors by kind"
grep -aE "^\[(Error|Fatal)" "$RUN/LogOutput.log" | sed -E 's/[0-9]+/N/g' | cut -c1-200 | sort | uniq -c | sort -rn | head -15
[ -f "$RUN/hang.txt" ] && { echo "--- frozen threads (hang.txt)"; head -60 "$RUN/hang.txt" | cut -c1-200; }
echo "--- long frames: $(grep -ac ' HCH ' "$RUN/HideoutSiege.trace.log")   screenshots: $(ls "$RUN/shots" 2>/dev/null | wc -l)"
