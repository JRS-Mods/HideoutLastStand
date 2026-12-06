#!/bin/bash
# The shared hideout's live layouts, with two games on this PC: BuildOne (F:\SPT) and BuildTwo (F:\SPT_CoopTest), on the shared
# hideout as it is (see dev/LiveTest.cs for what's tried). Everything they change is put back afterwards: both profiles, the
# shared folder, state.json, both games' BepInEx config files (settings and layouts) and PIT's teammates.
cd "/d/Tushonka - Hideout Siege" || exit 1
ONE=6a5e6e1e000000000000b001; TWO=6a5e6e1e000000000000b002
SPT=/f/SPT; COOP=/f/SPT_CoopTest; L=$SPT/BepInEx/LogOutput.log; L2=$COOP/BepInEx/LogOutput.log; KEEP=$SPT/_siege_live_keep
SERVERMOD=$SPT/SPT_Runtime/user/mods/HideoutSiege.Server; PROFILES=$SPT/SPT_Runtime/user/profiles
PIT=$SPT/SPT_Runtime/user/mods/pitFireTeam-ServerMod/Resources/teammates
D="$LOCALAPPDATA/Microsoft/dotnet/dotnet.exe"
tasklist | grep -qiE "EscapeFromTarkov|SPT.Server" && { echo "The game or the SPT server is open: close them first."; exit 1; }
[ -e "$KEEP" ] && { echo "$KEEP is still there from a run that didn't finish: put its files back first."; exit 1; }
mkdir -p "$KEEP/cfg1" "$KEEP/cfg2" "$KEEP/pit" dev/last_test_shots
cp "$PROFILES/$ONE.json" "$KEEP/one.json"; cp "$PROFILES/$TWO.json" "$KEEP/two.json"
[ -f "$SERVERMOD/state.json" ] && cp "$SERVERMOD/state.json" "$KEEP/state.json"
cp -r "$SERVERMOD/shared" "$KEEP/shared"
cp $SPT/BepInEx/config/jrs.* "$KEEP/cfg1/"; cp $COOP/BepInEx/config/jrs.* "$KEEP/cfg2/"
for id in $ONE $TWO; do [ -f "$PIT/$id.db" ] && cp "$PIT/$id.db" "$KEEP/pit/"; done
cp "$L" "$KEEP/game1_before.log" 2>/dev/null; cp "$L2" "$KEEP/game2_before.log" 2>/dev/null
echo "--- kept everything in $KEEP"

out=$("$D" build dev/HideoutSiege.Dev.csproj -c Release --nologo 2>&1)
echo "$out" | grep -q "Build succeeded" || { echo "DRIVER BUILD FAILED"; echo "$out" | grep error | sort -u | head; exit 2; }
mkdir -p $SPT/BepInEx/plugins/HideoutSiege.Dev; cp dev/bin/Release/HideoutSiege.Dev.dll $SPT/BepInEx/plugins/HideoutSiege.Dev/
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev/shots $SPT/BepInEx/plugins/HideoutSiege.Dev/shots_client
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -ServerOnly >/dev/null 2>&1
echo "--- server up"
rm -f "$L" "$L2"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\live2_launch.ps1' -Token $ONE -Role a
start=$SECONDS
while [ $((SECONDS-start)) -lt 300 ]; do grep -aq "Pressing SHARED HIDEOUT" "$L" 2>/dev/null && break; sleep 4; done
echo "--- A pressed SHARED HIDEOUT after $((SECONDS-start))s; starting B"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\live2_launch.ps1' -Token $TWO -Role b -Second
start=$SECONDS
while [ $((SECONDS-start)) -lt 900 ]; do
  grep -aq "Shared tour done" "$L" 2>/dev/null && grep -aq "Shared tour done" "$L2" 2>/dev/null && { echo "BOTH DONE after $((SECONDS-start))s"; break; }
  tasklist | grep -qi EscapeFrom || { echo "BOTH GAMES GONE after $((SECONDS-start))s"; break; }
  sleep 5
done
sleep 3
cp "$L" dev/last_test_live_a.log; cp "$L2" dev/last_test_live_b.log 2>/dev/null
rm -f dev/last_test_shots/live_*
cp $SPT/BepInEx/plugins/HideoutSiege.Dev/shots/live_* dev/last_test_shots/ 2>/dev/null
for f in $SPT/BepInEx/plugins/HideoutSiege.Dev/shots_client/live_*; do [ -f "$f" ] && cp "$f" "dev/last_test_shots/b_$(basename "$f")"; done
grep -a "HideoutSiege.Server\|HideoutExtensions" $SPT/SPT_Runtime/user/logs/spt/spt$(date +%Y%m%d).log | tail -40 > dev/last_test_live_server.log
taskkill //F //IM EscapeFromTarkov.exe >/dev/null 2>&1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File 'D:\Tushonka - Hideout Siege\dev\run.ps1' -Stop >/dev/null 2>&1
sleep 5

echo "--- putting everything back"
cp "$KEEP/one.json" "$PROFILES/$ONE.json"; cp "$KEEP/two.json" "$PROFILES/$TWO.json"
rm -f "$SERVERMOD/state.json"; [ -f "$KEEP/state.json" ] && cp "$KEEP/state.json" "$SERVERMOD/state.json"
rm -rf "$SERVERMOD/shared"; cp -r "$KEEP/shared" "$SERVERMOD/shared"
for pair in "$SPT/BepInEx/config:cfg1" "$COOP/BepInEx/config:cfg2"; do
  dir=${pair%%:*}; kept=$KEEP/${pair#*:}
  for f in "$dir"/jrs.*; do [ -e "$kept/$(basename "$f")" ] || rm -f "$f"; done
  cp "$kept"/jrs.* "$dir/"
done
for id in $ONE $TWO; do [ -f "$KEEP/pit/$id.db" ] && cp "$KEEP/pit/$id.db" "$PIT/$id.db"; done
rm -rf $SPT/BepInEx/plugins/HideoutSiege.Dev
ok=1
cmp -s "$KEEP/one.json" "$PROFILES/$ONE.json" && cmp -s "$KEEP/two.json" "$PROFILES/$TWO.json" || ok=0
diff -rq "$KEEP/shared" "$SERVERMOD/shared" >/dev/null || ok=0
for pair in "$SPT/BepInEx/config:cfg1" "$COOP/BepInEx/config:cfg2"; do
  dir=${pair%%:*}; kept=$KEEP/${pair#*:}
  for f in "$kept"/jrs.*; do cmp -s "$f" "$dir/$(basename "$f")" || ok=0; done
done
[ -e $SPT/BepInEx/plugins/HideoutSiege.Dev ] && ok=0
if [ $ok = 1 ]; then mv "$KEEP" "$SPT/_siege_live_kept_last"; rm -rf "$SPT/_siege_live_kept_prev"; echo "Everything's back as it was (the copies are in _siege_live_kept_last)."; else echo "SOMETHING DIDN'T GO BACK: the copies are still in $KEEP"; fi

echo "--- A"; grep -aE "\[test\] live|\[areas\]|\[siege\] shared: (took|gave|the generator|brought|someone|kept|.*build was done)|Area layout|Decor: changed|Floor plan: changed" dev/last_test_live_a.log | cut -c1-400 | tail -60
echo "--- B"; grep -aE "\[test\] live|\[areas\]|\[siege\] shared: (took|gave|the generator|brought|someone|kept|.*build was done|.*lock is)|Area layout|Decor: changed|Floor plan: changed" dev/last_test_live_b.log 2>/dev/null | cut -c1-400 | tail -60
echo "--- errors"; grep -ahE "^\[Error|^\[Fatal|Exception" dev/last_test_live_a.log dev/last_test_live_b.log | grep -v ShowFikaMessage | cut -c1-260 | sort | uniq -c | sort -rn | head -12
