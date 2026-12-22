#!/bin/bash
# The 2026-12-09 fixes in the game, through the player's checklist (SIEGE_FIXES, dev/Fixes1209.cs; each check logs "[fix]"
# and PASS or FAIL): a practice left from its countdown, then the menu checked for anything of it still running; the
# invasion with Surveillance at 4 (every shutter dropped as the fight starts, you hidden in the deepest room), a gun on the
# rack, a loaded sentry by the front door, PIT teammates, and four packs of bolts in your pockets for a rebuild in a break;
# its report watched on the menu and a practice launched under it (a PIT teammate killed in it, the server's log read for
# his kit); then the hideout: lamps with the lights off, tubes and bulbs, the sentry's Load, the repair spots at the rubble
# (one in a Hideout Extensions room) and a repair done there. SIEGE_WAVES defaults to three short waves. The profile, the
# invasion state, the settings, Hideout Interiors' decor, PIT's teammates and Fika go back as they were. No build of the mod at the
# end (it would repack the released 1.0.0 zip): the build cycle.sh installs is the working tree's, as installed before.
# Args: [profile id]. Refuses to start while the game or the server is open.
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep; T=$SPT/_fika_parked_for_test
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
TRACE=$SPT/BepInEx/HideoutSiege.trace.log
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }

mkdir -p "$KEEP" "$T" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"
[ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
mv $SPT/BepInEx/plugins/Fika "$T/client" && mv $SPT/SPT_Runtime/user/mods/fika-server "$T/server"
mv $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll "$T/" 2>/dev/null
sed -i 's#^if \[ -f fika/HideoutSiege.Fika.csproj \]; then#if false; then#' dev/cycle.sh
python dev/fixes1209_setup.py "$PROFILE" "$DECOR"
rm -f "$L" "$TRACE"
SLOG=$SPT/SPT_Runtime/user/logs/spt/spt$(date +%Y%m%d).log; SLOG_FROM=$( [ -f "$SLOG" ] && wc -l < "$SLOG" || echo 0 )
# FIX_SHORT=1: the practice only, then the hideout (with a blown shutter added to the damage the state already has).
# Otherwise: a practice left in its countdown, the invasion, a practice launched with its report still up, the hideout.
if [ -n "$FIX_SHORT" ]; then MODES=practice; LOOPS=1; python dev/fixes1209_setup.py --damage "$STATE" "$TOKEN" short
else MODES=practice,invasion,practice; LOOPS=3; python dev/fixes1209_setup.py --damage "$STATE" "$TOKEN"; fi
export SIEGE_TOKEN=$TOKEN SIEGE_FIXES=1 SIEGE_MODES=$MODES SIEGE_LOOPS=$LOOPS SIEGE_OPENHIDEOUT=1
# The test ends attackers left alive too long itself (never PIT teammates): the driver's auto-kill is off.
export SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_BREAK=25 SIEGE_TELEMETRY=${SIEGE_TELEMETRY:-20} SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-100000}
export SIEGE_HIDE=room SIEGE_SHUTTERDOWN=1 SIEGE_ROLL=${SIEGE_ROLL:-241224778} SIEGE_WAVES="${SIEGE_WAVES-3 pmcs,3 scavs,3 rogues}"
bash dev/cycle.sh "NEVERMATCHES" 1 | grep -E "FAILED|error" | cut -c1-200
start=$SECONDS
while [ $((SECONDS-start)) -lt ${SIEGE_WAIT:-2400} ]; do
  grep -aqE '\[fix\] Hideout checks done' "$L" 2>/dev/null && { echo "CHECKS DONE after $((SECONDS-start))s"; break; }
  tasklist | grep -qi EscapeFrom || { echo "GAME GONE after $((SECONDS-start))s"; break; }
  sleep 5
done
[ $((SECONDS-start)) -ge ${SIEGE_WAIT:-2400} ] && echo "TIMED OUT"
sleep 5
cp "$L" dev/last_test_fixes1209.log; cp "$TRACE" dev/last_test_fixes1209.trace.log 2>/dev/null
[ -f "$SLOG" ] && tail -n +$((SLOG_FROM + 1)) "$SLOG" > dev/last_test_fixes1209.server.log
rm -f dev/last_test_shots/fix_*.png; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/fix_* $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/menu_ready_* $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/hideout.png dev/last_test_shots/ 2>/dev/null
for f in dev/last_test_shots/menu_ready_* dev/last_test_shots/hideout.png; do [ -f "$f" ] && mv "$f" "dev/last_test_shots/fix_$(basename "$f")"; done
mkdir -p dev/last_test_shots/fix_run; rm -f dev/last_test_shots/fix_run/*; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/[0-9]*.png dev/last_test_shots/fix_run/ 2>/dev/null

# Everything back as it was.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
sed -i 's#^if false; then#if [ -f fika/HideoutSiege.Fika.csproj ]; then#' dev/cycle.sh
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
rm -f "$DECOR"; [ -f "$KEEP/decor.json" ] && cp "$KEEP/decor.json" "$DECOR"
mv "$T/client" $SPT/BepInEx/plugins/Fika && mv "$T/server" $SPT/SPT_Runtime/user/mods/fika-server
mv "$T/HideoutSiege.Fika.dll" $SPT/BepInEx/plugins/HideoutSiege/ 2>/dev/null
rmdir "$T"
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
cmp -s client/bin/Release/HideoutSiege.dll $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.dll && echo "The installed client is the working tree's build."
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && { [ ! -f "$KEEP/decor.json" ] || cmp -s "$KEEP/decor.json" "$DECOR"; } \
  && { [ ! -f "$KEEP/pit.db" ] || cmp -s "$KEEP/pit.db" "$PITDB"; } && [ -d $SPT/BepInEx/plugins/Fika ] && [ -f $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll ] \
  && rm -rf "$KEEP" && echo "Profile, settings, decor, PIT's teammates and Fika are back as they were."
echo "--- the checks"
grep -aE "\[fix\]" dev/last_test_fixes1209.log | cut -d']' -f2- | cut -c1-400
echo "--- the siege's own lines"
grep -aE "\[siege\] (Left before|After-action|A raid's begun|.*sit this one out|.*kept for|.*has been blown|.*is rebuilt|Couldn't use|.*things a siege broke|.*outside the front door|The scout|Kept a .* through a wall|You were killed|Started )|\[Error  :Tushonka|Exception" dev/last_test_fixes1209.log | cut -d']' -f2- | cut -c1-260 | sort | uniq -c | sort -rn | head -40
echo "--- PIT on the server"
grep -aE "come out of it as they went in|Stripped teammate|PersistDeathEscape" dev/last_test_fixes1209.server.log 2>/dev/null | cut -c1-240 | tail -8
