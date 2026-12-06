#!/bin/bash
# The siege's rooms in the game: one siege with the Surveillance room, Shutter control room and Barracks built (and CCTV,
# motion sensors and shutters), the sentry placed with 300 rounds in its box, the tunnel to the Annex north room (as in the
# siege where attackers were moved through walls), the tablet pictured on every page and each room pictured. The profile,
# Hideout Interiors' decor, the invasion state, the settings and Fika go back as they were, and the clean build goes in.
# Args: [profile id]. Refuses to start while the game or the server is open.
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep; T=$SPT/_fika_parked_for_test
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
# PIT Fireteams keeps each profile's teammates (and their gear) in a database a raid writes to: kept and put back too.
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }

mkdir -p "$KEEP" "$T" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"; [ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
mv $SPT/BepInEx/plugins/Fika "$T/client" && mv $SPT/SPT_Runtime/user/mods/fika-server "$T/server"
mv $SPT/BepInEx/plugins/HideoutSiege/HideoutSiege.Fika.dll "$T/" 2>/dev/null
sed -i 's#^if \[ -f fika/HideoutSiege.Fika.csproj \]; then#if false; then#' dev/cycle.sh
# The rooms and the builds, done; the sentry placed by the main room; rounds in its box.
python - "$PROFILE" "$STATE" "$DECOR" "$TOKEN" <<'PY'
import json, sys, time
profile, state, decor, token = sys.argv[1:5]
now = int(time.time())
d = json.load(open(profile, encoding='utf-8'))
imp = d['characters']['pmc']['Hideout'].setdefault('Improvements', {})
imp['6a5e6e1e00000000000e0001'] = {'completed': True, 'improveCompleteTimestamp': now - 60}
areas = d['characters']['pmc']['Hideout']['Areas']
for t, level in ((50, 4), (51, 1), (52, 1)):
    areas[:] = [a for a in areas if a.get('type') != t]
    areas.append({'type': t, 'level': level, 'active': True, 'passiveBonusesEnabled': True, 'completeTime': 0, 'constructing': False, 'slots': [], 'lastRecipe': ''})
# An automated sentry case in the stash (as if bought from Prapor), with a 7.62x54R belt of 150 rounds loaded in it.
inv = d['characters']['pmc']['Inventory']
case = '6a5e6e1e00000000000f0001'
# Its box: a PKTM 250-round belt with 150 rounds of 7.62x54R PS gzh (four stacks; the top is fired first).
belt = '6a5e6e1e00000000000f0002'
inv['items'] = [i for i in inv['items'] if i['_id'] not in (case, belt) and i.get('parentId') not in (case, belt)]
inv['items'].append({'_id': case, '_tpl': '6a5e6e1e00000000000a0002', 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': 0, 'y': 60, 'r': 'Horizontal'}})
inv['items'].append({'_id': belt, '_tpl': '65785979bec02a3fe82c181e', 'parentId': case, 'slotId': 'main', 'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}})
for n, count in enumerate((40, 40, 40, 30)):
    inv['items'].append({'_id': '6a5e6e1e00000000000f001%d' % n, '_tpl': '59e77a2386f7742ee578960a', 'parentId': belt, 'slotId': 'cartridges', 'location': n, 'upd': {'StackObjectsCount': count}})
json.dump(d, open(profile, 'w', encoding='utf-8'))
# The sentry placed by the water collector, facing back down the hideout.
try:
    dec = json.load(open(decor, encoding='utf-8'))
except Exception:
    dec = {}
# Inside the front door (at -8.9, -8.6), turned to face it; two cameras on posts: one on the door, one by the water collector.
towards_door = [0.0, -0.934, 0.0, 0.358]
dec['testsentry01'] = {'Source': 'mod:hideoutsiege.turret', 'Owner': '', 'Position': [-3.5, 0.92, -2.5], 'Rotation': towards_door}
dec['testcamera01'] = {'Source': 'mod:hideoutsiege.cctv', 'Owner': '', 'Position': [-6.5, 0.0, -6.0], 'Rotation': towards_door}
dec['testmonitor01'] = {'Source': 'mod:hideoutsiege.monitordesk', 'Owner': '', 'Position': [8.5, 0.0, 27.5], 'Rotation': [0.0, 1.0, 0.0, 0.0]}
dec['testcamera02'] = {'Source': 'mod:hideoutsiege.cctv', 'Owner': '', 'Position': [8.5, 0.0, 29.5], 'Rotation': [0.0, 1.0, 0.0, 0.0]}
json.dump(dec, open(decor, 'w', encoding='utf-8'))
print('A loaded sentry case in the stash, a sentry and two cameras placed.')
print('The siege areas set up for the run.')
PY
rm -f "$L"
export SIEGE_TOKEN=$TOKEN SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_BREAK=8 SIEGE_LOOPS=1 SIEGE_TELEMETRY=${SIEGE_TELEMETRY:-30} SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-45} SIEGE_TABLET=1 SIEGE_ROOMSHOTS=1 SIEGE_EVENT=${SIEGE_EVENT:-Smoke} SIEGE_ROLL=${SIEGE_ROLL:-241224778}
bash dev/cycle.sh "NEVERMATCHES" 1 | grep -E "FAILED|error" | cut -c1-200
start=$SECONDS
while [ $((SECONDS-start)) -lt ${SIEGE_WAIT:-1500} ]; do
  grep -aqE 'Won, wave|Lost, wave' "$L" 2>/dev/null && { echo "SIEGE DONE after $((SECONDS-start))s"; break; }
  tasklist | grep -qi EscapeFrom || { echo "GAME GONE after $((SECONDS-start))s"; break; }
  sleep 5
done
sleep 20
cp "$L" dev/last_test_rooms.log
rm -f dev/last_test_shots/room_* dev/last_test_shots/shutter_* dev/last_test_shots/sentry* dev/last_test_shots/monitor* dev/last_test_shots/tablet_siege_*
rm -f dev/last_test_shots/smoke_*; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/{room_,shutter_,sentry,tablet_,smoke_,monitor}* dev/last_test_shots/ 2>/dev/null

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
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && { [ ! -f "$KEEP/decor.json" ] || cmp -s "$KEEP/decor.json" "$DECOR"; } && [ -d $SPT/BepInEx/plugins/Fika ] && rm -rf "$KEEP" && echo "Profile, decor, settings and Fika are back as they were."
grep -aE "\[siege\] (.*shutters|From the tunnel|.*tunnel there's no|Alarm|.*teammates|Won|Lost|They're coming early|.*motion sensors|.*cameras|Smoke|The smoke|This siege's events)|\[map\] (Rooms|.*doors stand)|\[test\] (Pictured the smoke|The smoke)|\[Error  :Tushonka|\[test\] (Pictured the siege|No )" dev/last_test_rooms.log | cut -d: -f2- | cut -c1-200 | tail -30
