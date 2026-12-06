#!/bin/bash
# PIT Fireteams' hire from inside the Shared Hideout: SHARED HIDEOUT pressed at the menu, a teammate hired as PIT's hire screen
# does it (prepare, create), then out again. PIT saves the profile and reads the file back to check the money; inside, the
# save is skipped, which used to fail the hire ("Saved player money does not match the transaction"). Says what PIT answered,
# the roubles in the game's own file after leaving, and whether the server logged that failure. The profile, the invasion
# state, the settings, Hideout Interiors' decor, PIT's data and the shared hideout's folder all go back as they were, and the
# clean build goes in. Args: [profile id] (BuildOne by default).
cd "/d/Tushonka - Hideout Siege" || exit 1
TOKEN="${1:-6a5e6e1e000000000000b001}"
SPT=/f/SPT; L=$SPT/BepInEx/LogOutput.log; KEEP=$SPT/_siege_test_keep
SERVERMOD=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server
PROFILE=$SPT/SPT_Runtime/user/profiles/$TOKEN.json; STATE=$SERVERMOD/state.json; CFG=$SPT/BepInEx/config/jrs.hideoutsiege.cfg
PITRES=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources
DECOR=$SPT/BepInEx/config/jrs.hideoutinteriors.decor.$TOKEN.json
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -f "$PROFILE" ] || { echo "No profile $TOKEN."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }
mkdir -p "$KEEP" dev/last_test_shots
cp "$PROFILE" "$KEEP/profile.json"; cp "$CFG" "$KEEP/config.cfg"; cp -r "$PITRES" "$KEEP/pitres"
[ -f "$STATE" ] && cp "$STATE" "$KEEP/state.json"; [ -f "$DECOR" ] && cp "$DECOR" "$KEEP/decor.json"
[ -d "$SERVERMOD/shared" ] && cp -r "$SERVERMOD/shared" "$KEEP/shared"
# The shared hideout's layouts as this game has them (real ones: kept, not thrown away).
mkdir -p "$KEEP/sharedcfg"; cp $SPT/BepInEx/config/*.shared.json "$KEEP/sharedcfg/" 2>/dev/null
rm -f "$L"
SIEGE_TOKEN=$TOKEN SIEGE_SHARED=1 SIEGE_PITHIRE=1 SIEGE_GOD=1 SIEGE_FAST=1 bash dev/cycle.sh "Shared tour done" ${SIEGE_WAIT:-600} | grep -E "MARKER|TIMED|EXITED|FAILED" | cut -c1-200
sleep 8
cp "$L" dev/last_test_pithire.log
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5
echo "== What PIT answered"
grep -aE "\[test\] (PIT hire|In the shared hideout|Leaving)" dev/last_test_pithire.log | cut -d: -f2- | cut -c1-400
echo "== The profile on disk after leaving"
python dev/pit_money.py "$KEEP/profile.json" "$PROFILE"
echo "== The server's log"
grep -aE "Payment persistence|TeammateHire|pitfireteam/teammate/(prepare|create|cancel)|shared: .*(went into|left)" $SPT/BepInEx/siege_server.log 2>/dev/null | cut -c1-260 | tail -12
grep -aE "Payment persistence|TeammateHire" -r $SPT/SPT_Runtime/user/logs 2>/dev/null | grep "$(date +%Y-%m-%d)" | tail -5 | cut -c1-260
# Everything back as it was.
cp "$KEEP/profile.json" "$PROFILE"; cp "$KEEP/config.cfg" "$CFG"
rm -rf "$PITRES"; cp -r "$KEEP/pitres" "$PITRES"
rm -f "$STATE"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$STATE"
rm -f "$DECOR"; [ -f "$KEEP/decor.json" ] && cp "$KEEP/decor.json" "$DECOR"
rm -rf "$SERVERMOD/shared"; [ -d "$KEEP/shared" ] && cp -r "$KEEP/shared" "$SERVERMOD/shared"
rm -f $SPT/BepInEx/config/*.shared.json; cp "$KEEP/sharedcfg/"*.shared.json $SPT/BepInEx/config/ 2>/dev/null
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\build.ps1' 2>&1 | grep -E " error |Installed|failed"
cmp -s "$KEEP/profile.json" "$PROFILE" && cmp -s "$KEEP/config.cfg" "$CFG" && diff -rq "$KEEP/pitres" "$PITRES" >/dev/null && for f in "$KEEP/sharedcfg/"*.shared.json; do cmp -s "$f" "$SPT/BepInEx/config/$(basename "$f")" || exit 1; done && rm -rf "$KEEP" && echo "Profile, settings, PIT's data and the shared folder are back as they were."
grep -aE "Exception|\[Error" dev/last_test_pithire.log | cut -c1-240 | head -10
