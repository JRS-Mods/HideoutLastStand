#!/bin/bash
# The siege's hideout areas in the game: straight into the hideout, pictures of the overview and of each area selected.
# The profile, the invasion state and the settings go back as they were, and the clean build goes in. Args: [profile id].
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
# PIT Fireteams keeps each profile's teammates (and their gear) in a database a raid writes to: kept and put back too.
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }
mkdir -p "$KEEP" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"; [ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
[ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
# Surveillance at 2 (shutters on every doorway), a loaded sentry case in the stash and a sentry placed, for the pictures.
python - "$PROFILE" "$DECOR" <<'PYSET'
import json, sys
profile, decor = sys.argv[1:3]
d = json.load(open(profile, encoding='utf-8'))
pmc = d['characters']['pmc']
areas = pmc['Hideout']['Areas']
areas[:] = [a for a in areas if a.get('type') != 50]
areas.append({'type': 50, 'level': 2, 'active': True, 'passiveBonusesEnabled': True, 'completeTime': 0, 'constructing': False, 'slots': [], 'lastRecipe': ''})
inv = pmc['Inventory']
case = '6a5e6e1e00000000000f0001'
# Its box: a PKTM 250-round belt with 150 rounds of 7.62x54R PS gzh (four stacks; the top is fired first).
belt = '6a5e6e1e00000000000f0002'
inv['items'] = [i for i in inv['items'] if i['_id'] not in (case, belt) and i.get('parentId') not in (case, belt)]
inv['items'].append({'_id': case, '_tpl': '6a5e6e1e00000000000a0002', 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': 0, 'y': 60, 'r': 'Horizontal'}})
inv['items'].append({'_id': belt, '_tpl': '65785979bec02a3fe82c181e', 'parentId': case, 'slotId': 'main', 'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}})
for n, count in enumerate((40, 40, 40, 30)):
    inv['items'].append({'_id': '6a5e6e1e00000000000f001%d' % n, '_tpl': '59e77a2386f7742ee578960a', 'parentId': belt, 'slotId': 'cartridges', 'location': n, 'upd': {'StackObjectsCount': count}})
json.dump(d, open(profile, 'w', encoding='utf-8'))
try: dec = json.load(open(decor, encoding='utf-8'))
except Exception: dec = {}
dec['testsentry01'] = {'Source': 'mod:hideoutsiege.turret', 'Owner': '', 'Position': [8.5, 0.92, 29.5], 'Rotation': [0.0, 1.0, 0.0, 0.0]}
json.dump(dec, open(decor, 'w', encoding='utf-8'))
PYSET
rm -f "$L"
SIEGE_TOKEN=$TOKEN SIEGE_HIDEOUTONLY=1 SIEGE_CHEAP_AREAS=1 bash dev/cycle.sh "Areas tour done" ${SIEGE_WAIT:-420} | grep -E "MARKER|TIMED|EXITED|FAILED" | cut -c1-200
sleep 3
cp "$L" dev/last_test_areas.log
rm -f dev/last_test_shots/areas_* dev/last_test_shots/hideout_*; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/{areas_,hideout_}* dev/last_test_shots/ 2>/dev/null
# Saved without the siege's areas in the profile, and with them in the mod's state.
python - "$PROFILE" "$STATE" "$TOKEN" <<'PYCHECK'
import json, sys
profile, state, token = sys.argv[1:4]
d = json.load(open(profile, encoding='utf-8'))
types = [a.get('type') for a in d['characters']['pmc']['Hideout']['Areas']]
print('Profile file has the siege areas:', [t for t in types if t in (50, 51, 52)] or 'none')
try: s = json.load(open(state, encoding='utf-8')).get(token, {}).get('Areas')
except Exception: s = None
print('State keeps:', (s or 'nothing')[:200])
PYCHECK
grep -a "HideoutUpgrade\|siege's areas\|Surveillance, Shutter" $SPT/BepInEx/siege_server.log | cut -c1-200 | tail -5; grep -a "for a test" $SPT/BepInEx/siege_server.log | head -1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
rm -f "$DECOR"; [ -f "$KEEP/decor.json" ] && cp "$KEEP/decor.json" "$DECOR"
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && { [ ! -f "$KEEP/decor.json" ] || cmp -s "$KEEP/decor.json" "$DECOR"; } && rm -rf "$KEEP" && echo "Profile and settings are back as they were."
grep -aE "\[areas\]|\[siege\] .*(entr|Sentry|sentr)|\[test\] (Shutters|Sentry arc|Areas|No area|Selecting|Leaving|Building|The build|Can.t build|After finishing|The profile says)|Hideout Last Stand: the Surveillance|There is no stage|Exception" dev/last_test_areas.log | cut -c1-260 | head -30
grep -a "Surveillance, Shutter\|couldn't add the siege's areas" $SPT/BepInEx/siege_server.log | cut -c1-200 | head -3
