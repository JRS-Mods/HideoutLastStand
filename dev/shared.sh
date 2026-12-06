#!/bin/bash
# The Shared Hideout in the game: SHARED HIDEOUT pressed at the menu, a walk and a picture inside, then out again. Checks the
# profile on disk still has its own hideout, bonuses and stash afterwards. The profile, the invasion state, the settings,
# Hideout Interiors' decor, PIT's teammates and the shared hideout's folder all go back as they were, and the clean build
# goes in. Args: [profile id] [1|invade].
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6af864d87d91570b6c5dbbdc}"; MODE="${2:-1}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep
SERVERMOD=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SERVERMOD/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITDB=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates/$TOKEN.db
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }
mkdir -p "$KEEP" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; [ -f "$PITDB" ] && cp "$PITDB" "$KEEP/pit.db"
[ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"; [ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
[ -d "$SERVERMOD/shared" ] && cp -r "$SERVERMOD/shared" "$KEEP/shared"
rm -f "$L"
MARK="Shared tour done"; [ "$MODE" = invade ] && MARK="Won, wave|Lost, wave"
SIEGE_TOKEN=$TOKEN SIEGE_SHARED=$MODE SIEGE_GOD=1 SIEGE_FAST=1 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-60} bash dev/cycle.sh "$MARK" ${SIEGE_WAIT:-600} | grep -E "MARKER|TIMED|EXITED|FAILED" | cut -c1-200
sleep 8
cp "$L" dev/last_test_shared.log
rm -f dev/last_test_shots/shared_*; cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/shared_* dev/last_test_shots/ 2>/dev/null
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
# The profile as the server left it: its own hideout, bonuses and stash, not the shared one.
python - "$KEEP/profile.json" "$PROFILE" <<'PYCHECK'
import json, sys
a, b = (json.load(open(p, encoding='utf-8'))['characters']['pmc'] for p in sys.argv[1:3])
def stash(p): inv = p['Inventory']; return next(i['_tpl'] for i in inv['items'] if i['_id'] == inv['stash'])
lv = lambda p: sorted((x['type'], x['level']) for x in p['Hideout']['Areas'])
print('Own hideout levels kept:', lv(a) == lv(b))
if lv(a) != lv(b): print('  before', lv(a)); print('  after ', lv(b))
print('Bonuses kept:', len(a.get('Bonuses', [])) == len(b.get('Bonuses', [])), len(a.get('Bonuses', [])), len(b.get('Bonuses', [])))
print('Stash kept:', stash(a) == stash(b), 'area stashes kept:', a['Inventory'].get('hideoutAreaStashes') == b['Inventory'].get('hideoutAreaStashes'))
PYCHECK
ls "$SERVERMOD/shared" 2>/dev/null | head; grep -a "shared:" $SPT/BepInEx/siege_server.log 2>/dev/null | cut -c1-220 | tail -15
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"; [ -f "$KEEP/pit.db" ] && cp "$KEEP/pit.db" "$PITDB"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
rm -f "$DECOR"; [ -f "$KEEP/decor.json" ] && cp "$KEEP/decor.json" "$DECOR"
rm -rf "$SERVERMOD/shared"; [ -d "$KEEP/shared" ] && cp -r "$KEEP/shared" "$SERVERMOD/shared"
rm -f $SPT/BepInEx/config/*.shared.json
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && rm -rf "$KEEP" && echo "Profile, settings and the shared folder are back as they were."
grep -aE "\[siege\] shared:|\[test\] |Exception|\[Error" dev/last_test_shared.log | cut -c1-240 | head -50
