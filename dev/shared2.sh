#!/bin/bash
# Two players in the Shared Hideout: the main game on "hi" and the second copy (F:\SPT_CoopTest) on a throwaway copy of it,
# both pressing SHARED HIDEOUT, walking about and waiting to see each other. The throwaway profile is deleted afterwards and
# everything else goes back as it was (profile, settings, state, decor, PIT's teammates, the shared folder). Args: [profile id].
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"; TWO=6a5e6e1e00000000000c0002
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; L2=/f/SPT_CoopTest/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep
SERVERMOD=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server; PROFILES=$SPT/SPT_Runtime/user/profiles
PROFILE=$PROFILES/$TOKEN.json; STATE=$SERVERMOD/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }
[ -e "$PROFILES/$TWO.json" ] && { echo "The throwaway profile's still there from a run that didn't finish."; exit 1; }
mkdir -p "$KEEP" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"
[ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"; [ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
[ -d "$SERVERMOD/shared" ] && cp -r "$SERVERMOD/shared" "$KEEP/shared"
# The throwaway second player: "hi" with new ids and a name of its own.
python - "$PROFILE" "$PROFILES/$TWO.json" "$TOKEN" "$TWO" <<'PY'
import json, sys
src, dst, old, new = sys.argv[1:5]
d = json.load(open(src, encoding='utf-8'))
scav_old = d['characters']['scav'].get('_id')
text = json.dumps(d).replace(old, new)
if scav_old: text = text.replace(scav_old, new[:-4] + 'aaaa')
d = json.loads(text)
aid = int(d['info'].get('aid', 0)) + 7777
d['info']['aid'] = aid; d['info']['username'] = 'shared2'
for side in ('pmc', 'scav'):
    c = d['characters'].get(side) or {}
    if 'aid' in c: c['aid'] = aid
    if side == 'pmc': c.setdefault('Info', {})['Nickname'] = 'SharedTwo'; c['Info']['LowerNickname'] = 'sharedtwo'
json.dump(d, open(dst, 'w', encoding='utf-8'))
print('The second player made:', new)
PY
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\make_second_copy.ps1' | tail -1
rm -f "$L" "$L2"
export SIEGE_TOKEN=$TOKEN SIEGE_SHARED=1 SIEGE_SHARED_WAIT=200
bash dev/cycle.sh "Pressing SHARED HIDEOUT" 300 | grep -E "MARKER|TIMED|EXITED|FAILED" | cut -c1-200
rm -rf /f/SPT/BepInEx/plugins/HideoutSiege.Dev/shots_client/*
echo "--- starting the second player"
powershell.exe -NoProfile -Command "\$env:SIEGE_ROLE='client'; \$env:SIEGE_SHARED='1'; \$env:SIEGE_SHARED_WAIT='200'; \$env:SIEGE_SHARED_LOCK='${SIEGE_SHARED_LOCK:-}'; \$cfg='{\\\"BackendUrl\\\":\\\"https://127.0.0.1:6969\\\",\\\"Version\\\":\\\"live\\\",\\\"MatchingVersion\\\":\\\"live\\\"}'; Start-Process 'F:\SPT_CoopTest\EscapeFromTarkov.exe' -WorkingDirectory 'F:\SPT_CoopTest' -ArgumentList \"-token=$TWO -config=\$cfg\""
start=$SECONDS
while [ $((SECONDS-start)) -lt 600 ]; do
  grep -aq "Shared tour done" "$L" 2>/dev/null && grep -aq "Shared tour done" "$L2" 2>/dev/null && { echo "BOTH DONE after $((SECONDS-start))s"; break; }
  sleep 5
done
sleep 5
cp "$L" dev/last_test_shared.log; cp "$L2" dev/last_test_shared_client.log 2>/dev/null
rm -f dev/last_test_shots/shared_*
cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/shared_* dev/last_test_shots/ 2>/dev/null
for f in /f/SPT_CoopTest/BepInEx/plugins/HideoutSiege.Dev/shots_client/shared_* $SPT/BepInEx/plugins/HideoutSiege.Dev/shots_client/shared_*; do [ -f "$f" ] && cp "$f" "dev/last_test_shots/client_$(basename "$f")"; done
taskkill //F //IM EscapeFromTarkov.exe >/dev/null 2>&1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
python - "$KEEP/profile.json" "$PROFILE" <<'PYCHECK'
import json, sys
a, b = (json.load(open(p, encoding='utf-8'))['characters']['pmc'] for p in sys.argv[1:3])
lv = lambda p: sorted((x['type'], x['level']) for x in p['Hideout']['Areas'])
print('Own hideout levels kept:', lv(a) == lv(b), '; bonuses kept:', len(a.get('Bonuses', [])) == len(b.get('Bonuses', [])))
PYCHECK
grep -a "shared:" $SPT/BepInEx/siege_server.log 2>/dev/null | cut -c1-200 | tail -12
rm -f "$PROFILES/$TWO.json" $SPT/BepInEx/config/*.$TWO.json
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
rm -f "$DECOR"; [ -f "$KEEP/decor.json" ] && cp "$KEEP/decor.json" "$DECOR"
rm -rf "$SERVERMOD/shared"; [ -d "$KEEP/shared" ] && cp -r "$KEEP/shared" "$SERVERMOD/shared"
rm -f $SPT/BepInEx/config/*.shared.json /f/SPT_CoopTest/BepInEx/config/*.shared.json /f/SPT_CoopTest/BepInEx/config/*.$TWO.json
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && [ ! -e "$PROFILES/$TWO.json" ] && rm -rf "$KEEP" && echo "Profile, settings and the shared folder are back; the second player's gone."
echo "--- host"; grep -aE "\[siege\] shared:|\[test\] " dev/last_test_shared.log | cut -c1-220 | tail -16
echo "--- second player"; grep -aE "\[siege\] shared:|\[test\] |Exception" dev/last_test_shared_client.log 2>/dev/null | cut -c1-220 | tail -16
