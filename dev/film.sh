#!/bin/bash
# The filmed 1.0.0 tests (TESTLIST-1.0.0.md): each run goes through dev/duo.sh (the second PC's test server, SiegeOne and
# SiegeTwo), with every game filming itself (the driver's SIEGE_RECORD) into dev/clips/raw/<run>/ as <game folder>_<time>.mp4
# plus a .marks.tsv of every log line at its second of the film. dev/cut_clips.py cuts the clips from them afterwards.
#
#   film.sh <run> [max seconds]
#     show    R2: SiegeOne's siege, filmed: all four events, Raiders and Black Division, every tactic and objective made
#             certain, a stolen gun brought back, sentry, cameras, sensors, shutters, a blast shield; the end-of-raid
#             screens (after-action report) and the hideout after it
#     hideout R1: the threat board and F12's settings at the menu, the siege's areas, a Surveillance build, then walking:
#             the sentry, a shutter's switch, a monitor, the Security station, the front door, the Defences tab
#     modes   R5: Decline (twice) and Hideout Raided, a practice siege with the wave countdown hidden, an endless one on Hard
#             left with F10 after wave 2, the threat board again, the hideout
#     coop    R3+R4: SiegeOne hosts, SiegeTwo joins through Fika and goes down in wave 1 (watching the cameras), the host
#             goes down in the last wave (Hideout Overrun); then SiegeOne's hideout walked: what's broken, the repairs
#     radio   R6: a Customs raid with the radio while the invasion comes due; down after "Signal lost.", home to what
#             they took
#     decline R5's Decline alone: the alert's Decline pressed twice, Hideout Raided, the threat board
#     sharedstart, sharedsiege   R7, R8: duo.sh's own scenarios, filmed
#   (duo.sh clean afterwards, as for any duo.sh run)
cd "/d/Tushonka - Hideout Siege" || exit 1
RUN="$1"; MAX="${2:-1500}"
FF=$(python -c "import imageio_ffmpeg; print(imageio_ffmpeg.get_ffmpeg_exe())" 2>/dev/null)
[ -f "$FF" ] || { echo "no ffmpeg (pip install imageio-ffmpeg)"; exit 1; }
OUT="dev/clips/raw/$RUN"
mkdir -p "$OUT"; rm -f "$OUT"/*
export SIEGE_RECORD="$FF" SIEGE_RECORD_DIR="$(cygpath -w "$PWD/$OUT")"
case "$RUN" in
  show)
    export DUO_SEED=1 SIEGE_SHOW=1 SIEGE_ALWAYS=1 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-40} SIEGE_BREAK=25 SIEGE_RESULTS=next SIEGE_OPENHIDEOUT=1
    export SIEGE_WAVES="4 scavs,3 scavs + 2 raiders,3 raiders,2 pmcs + 2 raiders,bd" SIEGE_EVENT="Smoke,Surge,Silent,Collapse"
    export DUO_END="HIDEOUT CHECK|siege map failed|Local game matching failed"
    bash dev/duo.sh solo "$MAX" ;;
  hideout)
    export DUO_SEED=1 SEED_SURVEILLANCE=3 SIEGE_BOARD=1 SIEGE_SETTINGS=1 SIEGE_HIDEOUT_WALK=1
    bash dev/duo.sh hideout "$MAX" ;;
  modes)
    export DUO_SEED=1 SIEGE_DECLINE=1 SIEGE_BOARD=1 SIEGE_MODES="practice,endless" SIEGE_LOOPS=2 SIEGE_SHOW=1 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-25}
    export SIEGE_BREAK=10 SIEGE_RESULTS=next SIEGE_OPENHIDEOUT=1 SIEGE_WAVES="3 scavs,3 scavs,3 raiders"
    export DUO_END="HIDEOUT CHECK|siege map failed|Local game matching failed"
    bash dev/duo.sh solo "$MAX" ;;
  coop)
    export DUO_SEED=1 SIEGE_SHOW=1 SIEGE_ALWAYS=1 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-35} SIEGE_BREAK=20 SIEGE_RESULTS=next SIEGE_OPENHIDEOUT=1 SIEGE_HIDEOUT_WALK=1
    export SIEGE_WAVES="4 scavs,3 raiders,3 scavs + 2 raiders,bd"
    export DUO_HOST_ENV="SIEGE_DIE=last SIEGE_BAGS=1" DUO_CLIENT_ENV="SIEGE_DIE=1"
    export DUO_END="Hideout walk done|siege map failed|Local game matching failed"
    bash dev/duo.sh coop "$MAX" ;;
  radio)
    export DUO_SEED=1 SEED_NEXT=${SEED_NEXT:-720} SIEGE_RADIO=1 SIEGE_NORMAL=bigmap SIEGE_RAID_DIE=1 SIEGE_RESULTS=next SIEGE_OPENHIDEOUT=1 SIEGE_BOARD=1
    export DUO_END="HIDEOUT CHECK|siege map failed|Local game matching failed"
    bash dev/duo.sh solo "$MAX" ;;
  decline)
    export DUO_SEED=1 SIEGE_BOARD=1 SIEGE_DECLINE=1 DUO_END="Areas tour done|never appeared"
    bash dev/duo.sh hideout "$MAX" ;;
  sharedstart)
    export DUO_HOST_ENV="SIEGE_SHARED_LOCK=1"
    bash dev/duo.sh sharedstart "$MAX" ;;
  sharedsiege)
    export SIEGE_SHOW=1 SIEGE_AUTOKILL=${SIEGE_AUTOKILL:-30}
    bash dev/duo.sh sharedsiege "$MAX" ;;
  *) sed -n 2,20p "$0"; exit 1 ;;
esac
echo "--- films"
ls -la "$OUT"
