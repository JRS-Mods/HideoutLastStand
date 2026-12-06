#!/bin/bash
# The frame-rate benchmark (dev/Bench.cs, SIEGE_BENCH): one solo siege on the given profile, full screen at the monitor's
# own resolution, the same waves every run. You can't be hurt and don't shoot; each attacker has SIEGE_AUTOKILL seconds.
# The profile, the invasion state, the settings, PIT's teammates, the graphics settings and Fika go back as they were
# afterwards, and the clean build is put back in. Results: dev/last_bench_<label>.log ("[bench]" lines).
# Args: <label> [profile id]. Refuses to start while the game or the server is open. Never run it with a trailing &.
cd "/d/Tushonka - Hideout Siege" || exit 1
LABEL="${1:-run}"; TOKEN="${2:-6af864d87d91570b6c5dbbdc}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep; T=$SPT/_fika_parked_for_test
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
GFX=$SPT/SPT_Runtime/user/sptSettings/Graphics.ini
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }

mkdir -p "$KEEP" "$T"
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"
cp "$GFX" "$KEEP/Graphics.ini"
# Full screen (borderless) at the main display's own resolution, the rest of the graphics settings as they are.
python -I dev/bench_gfx.py "$GFX" || { echo "couldn't set the graphics"; }
mv $SPT/BepInEx/plugins/Fika "$T/client" && mv $SPT/SPT_Runtime/user/mods/fika-server "$T/server"
mv $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll "$T/" 2>/dev/null
sed -i 's#^if \[ -f fika/HideoutSiege.Fika.csproj \]; then#if false; then#' dev/cycle.sh
rm -f "$STATE" "$L"

export SIEGE_TOKEN=$TOKEN SIEGE_BENCH=1 SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_BREAK=10 SIEGE_LOOPS=1 SIEGE_TELEMETRY=30 SIEGE_GAS=0 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-45}
export SIEGE_WAVES="${SIEGE_WAVES:-6 scavs,3 raiders + 3 pmcs,4 pmcs + 3 rogues}"
bash dev/cycle.sh "NEVERMATCHES" 1 | grep -E "FAILED|error" | cut -c1-200
start=$SECONDS
while [ $((SECONDS-start)) -lt ${SIEGE_WAIT:-1200} ]; do
  grep -aq "\[bench\] Done\." "$L" 2>/dev/null && { echo "BENCH DONE after $((SECONDS-start))s"; break; }
  [ "$(grep -acE 'Won, wave|Lost, wave' "$L")" -ge 1 ] && { echo "SIEGE OVER after $((SECONDS-start))s"; sleep 10; break; }
  tasklist | grep -qi EscapeFrom || { echo "GAME GONE after $((SECONDS-start))s"; break; }
  sleep 5
done
sleep 5
cp "$L" "dev/last_bench_$LABEL.log"

# Everything back as it was.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
sed -i 's#^if false; then#if [ -f fika/HideoutSiege.Fika.csproj ]; then#' dev/cycle.sh
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
cp "$KEEP/Graphics.ini" "$GFX"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
mv "$T/client" $SPT/BepInEx/plugins/Fika && mv "$T/server" $SPT/SPT_Runtime/user/mods/fika-server
mv "$T/HideoutSiege.Fika.dll" $SPT/BepInEx/plugins/HideoutSiege/ 2>/dev/null
rmdir "$T"
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E "error|Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && cmp -s "$KEEP/Graphics.ini" "$GFX" && [ -d $SPT/BepInEx/plugins/Fika ] && rm -rf "$KEEP" && echo "Profile, settings, graphics and Fika are back as they were."
echo "--- results"
grep -a "\[bench\]" "dev/last_bench_$LABEL.log" | cut -d']' -f2- | cut -c1-900
grep -aE "\[siege\] .*(flashbang|smoke|threw|throw)" "dev/last_bench_$LABEL.log" | cut -d']' -f2- | cut -c1-200 | head -12
echo "--- errors"
grep -aE "^\[(Error|Fatal)" "dev/last_bench_$LABEL.log" | cut -c1-220 | sort | uniq -c | sort -rn | head -8
