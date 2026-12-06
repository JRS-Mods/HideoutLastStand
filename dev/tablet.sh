#!/bin/bash
# The tablet, tried in the game: a normal raid on Customs (SIEGE_NORMAL) and then a siege, each with the tablet brought up
# on every page and pictured (SIEGE_TABLET). For the Tasks page a few Customs tasks (and two for anywhere) are started
# on the profile for the run. The profile, the invasion state, the settings and Fika go back as they were afterwards,
# and the clean build is put back in. Args: [profile id] [raid|siege|both]. Refuses to start while the game or server is open.
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"; WHICH="${2:-both}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep; T=$SPT/_fika_parked_for_test
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
# PIT Fireteams keeps each profile's teammates (and their gear) in a database a raid writes to: kept and put back too.
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }

mkdir -p "$KEEP" "$T" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"
mv $SPT/BepInEx/plugins/Fika "$T/client" && mv $SPT/SPT_Runtime/user/mods/fika-server "$T/server"
mv $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll "$T/" 2>/dev/null
sed -i 's#^if \[ -f fika/HideoutSiege.Fika.csproj \]; then#if false; then#' dev/cycle.sh
# Some tasks on the go, for the Tasks page.
python - "$PROFILE" "$SPT/SPT_Runtime/SPT_Data/database/templates/quests.json" <<'PY'
import json, sys, time
profile, templates = sys.argv[1], sys.argv[2]
d = json.load(open(profile, encoding='utf-8')); q = json.load(open(templates, encoding='utf-8'))
customs = [k for k, v in q.items() if v.get('location') == '56f40101d2720b2a4d8b45d6'][:5]
anywhere = [k for k, v in q.items() if v.get('location') == 'any'][:2]
want = set(customs + anywhere); now = int(time.time())
for x in d['characters']['pmc']['Quests']:
    if x['qid'] in want: x['status'] = 2; x['startTime'] = now; x['statusTimers'] = {'2': now}
have = {x['qid'] for x in d['characters']['pmc']['Quests']}
for k in want - have: d['characters']['pmc']['Quests'].append({'qid': k, 'startTime': now, 'status': 2, 'statusTimers': {'2': now}, 'completedConditions': [], 'availableAfter': 0})
json.dump(d, open(profile, 'w', encoding='utf-8'))
print('Started for the run:', ', '.join(q[k].get('QuestName', k) for k in want))
PY

run() { # $1: what, $2: marker, rest: env
  local what=$1 marker=$2; shift 2
  rm -f "$L"
  env SIEGE_TOKEN=$TOKEN SIEGE_TABLET=1 SIEGE_TELEMETRY=30 "$@" bash dev/cycle.sh "Tablet tour done|never appeared" ${SIEGE_WAIT:-600} | grep -E "MARKER|TIMED|EXITED|FAILED|error|tablet|Mapped|map" | cut -c1-220
  sleep 3
  cp "$L" "dev/last_test_$what.log"
  cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/tablet_* dev/last_test_shots/ 2>/dev/null
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
  sleep 5
}
rm -f dev/last_test_shots/tablet_*
[ "$WHICH" != siege ] && run raid "" SIEGE_NORMAL=bigmap
[ "$WHICH" != raid ] && { rm -f "$STATE"; run siege "" SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_LOOPS=1 SIEGE_AUTOKILL=40; }

# Everything back as it was.
sed -i 's#^if false; then#if [ -f fika/HideoutSiege.Fika.csproj ]; then#' dev/cycle.sh
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
mv "$T/client" $SPT/BepInEx/plugins/Fika && mv "$T/server" $SPT/SPT_Runtime/user/mods/fika-server
mv "$T/HideoutSiege.Fika.dll" $SPT/BepInEx/plugins/HideoutSiege/ 2>/dev/null
rmdir "$T"
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && [ -d $SPT/BepInEx/plugins/Fika ] && rm -rf "$KEEP" && echo "Profile, settings and Fika are back as they were."
ls dev/last_test_shots/tablet_* 2>/dev/null
