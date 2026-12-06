#!/bin/bash
# The smoke event in a siege (SIEGE_EVENT=Smoke: wave 2): the ventilation cut, and the attackers throwing their smoke
# grenades at you while it's off. Pictures 3, 20 and 45 s in with the frame rate then, and the frame rate through the siege.
# The profile, the invasion state, the settings, PIT's teammates and Fika go back as they were, and the clean build goes in.
# Args: [profile id]. Refuses to start while the game or the server is open.
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep; T=$SPT/_fika_parked_for_test
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }

mkdir -p "$KEEP" "$T" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"
mv $SPT/BepInEx/plugins/Fika "$T/client" && mv $SPT/SPT_Runtime/user/mods/fika-server "$T/server"
mv $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll "$T/" 2>/dev/null
sed -i 's#^if \[ -f fika/HideoutSiege.Fika.csproj \]; then#if false; then#' dev/cycle.sh
rm -f "$L"
export SIEGE_TOKEN=$TOKEN SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_BREAK=8 SIEGE_LOOPS=1 SIEGE_TELEMETRY=${SIEGE_TELEMETRY:-20} SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-150}
export SIEGE_EVENT=Smoke SIEGE_ROLL=${SIEGE_ROLL:-241224778}
bash dev/cycle.sh "NEVERMATCHES" 1 | grep -E "FAILED|error" | cut -c1-200
start=$SECONDS
while [ $((SECONDS-start)) -lt ${SIEGE_WAIT:-1500} ]; do
  grep -aqE 'Won, wave|Lost, wave' "$L" 2>/dev/null && { echo "SIEGE DONE after $((SECONDS-start))s"; break; }
  tasklist | grep -qi EscapeFrom || { echo "GAME GONE after $((SECONDS-start))s"; break; }
  sleep 5
done
sleep 10
cp "$L" dev/last_test_smoke.log
rm -f dev/last_test_shots/smoke_*; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/smoke_* dev/last_test_shots/ 2>/dev/null

# Everything back as it was.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
sed -i 's#^if false; then#if [ -f fika/HideoutSiege.Fika.csproj ]; then#' dev/cycle.sh
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
mv "$T/client" $SPT/BepInEx/plugins/Fika && mv "$T/server" $SPT/SPT_Runtime/user/mods/fika-server
mv "$T/HideoutSiege.Fika.dll" $SPT/BepInEx/plugins/HideoutSiege/ 2>/dev/null
rmdir "$T"
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && [ -d $SPT/BepInEx/plugins/Fika ] && rm -rf "$KEEP" && echo "Profile, settings and Fika are back as they were."
grep -aE "\[siege\] (.*ventilation|.*threw smoke|A smoke throw|Fighting, wave|Won|Lost|.*smoke for)|\[test\] (Pictured the smoke|The smoke)|\[Error  :Tushonka|Smoke:" dev/last_test_smoke.log | cut -d: -f2- | cut -c1-200 | tail -40
echo "== frame rate by wave"
grep -aoE "phase=[A-Za-z]+ wave=[0-9]+/[0-9]+ left=[0-9]+ fps=[0-9]+" dev/last_test_smoke.log | awk '{print $2, $1, $4}' | uniq -c | head -60
grep -a "smoke for a" $SPT/BepInEx/siege_server.log 2>/dev/null | cut -c1-120 | sort | uniq -c | head
