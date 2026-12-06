# 1.0.0 checklist

What's planned for 1.0.0, against what 0.3.1 already does. `[x]` done, `[~]` partly there, `[ ]` not started.

**Filmed test of everything, 2026-12-02:** `TESTLIST-1.0.0.md` (results, and a clip of each in `dev/clips/`). Seven bugs fixed
there; still open: the stolen gun is given to a bot that never comes in (section 2, "Stolen equipment comes back").

## Compatibility and skipping a defence

- [x] **PIT Fireteams:** AI teammates fight in the siege. (Not tested in game: whether PIT spawns them in the siege at all.)
- [x] **Vagabond:** defend only at home; Decline or be robbed while away; the siege stays out of its map travel.
- [x] **Turning down a defence costs you.**
  - [x] A **Decline** choice: they raid your stash without a fight.
  - [x] Miss the countdown while you're in a raid, and they take a % of your loot.

## 1. New defensive equipment (placed with Hideout Interiors)

Already in: sandbags, steel barricade, barbed wire, mounted gun, front door upgrades.

- [x] **Blast shields.**
- [x] **CCTV:** cameras, watched at the Security station; need power; blasts and saboteurs put them out (not gunfire).
- [x] **Intrusion alarms:** door sensors (unlock) and placed motion sensors.
- [x] **Security shutters.**
- [x] **Emergency power.**
- [x] **Automated sentry (NSV Utes):** bought at Prapor (loyalty level 2) as a case for 12.7x108 rounds; loaded before the siege and what it fires comes out of the case; placed and turned with Hideout Interiors, its arc shown on the floor in the hideout; the Security overhaul gives it range. (Not tried in game.) **Tried 2026-12-01:** a siege with one loaded case and the sentry by the front door: it took on scavs, PMCs and Glukhar with his guards, fired 54 to 60 of its 150 rounds, and the server took them out of the case. 60 degrees each way (the NSV mount's own 18 was too narrow), barrel brought level (an unmanned NSV rests raised), the arc drawn on the floor in the hideout and the gun shown on its tripod. Not yet seen: buying it at Prapor from the trader screen.
  - [x] **7.62x54R boxes, loaded at the gun (asked 2026-12-04).** The case takes one big 7.62x54R box (PK 100-round box or PKTM 250-round belt, any other mod's magazine of that calibre holding 100 or more): the server reads the rounds out of the box, top first, and takes what's fired off the top, numbering the rest again. In the hideout a placed sentry has a Load prompt (`client/SiegeSentryLoad.cs`), and a click on it on the overview does the same: the hideout inventory opens and the case's window is docked on the left. The case is picked the way the siege picks it (`SiegeGun.Plan`), so you load the one that gun fires; one another player placed fires from their case, and says so. Built, not tried in game.
  - [x] **Kills and rounds go to whoever placed it.** The game that places a sentry (Hideout Interiors' decor mode, seen once a second in the hideout) tells the server (`/hideoutsiege/sentry/placed`), kept per hideout (yours, or "shared") in `state.json`; in the siege each sentry uses its placer's case (the owner's if they have none) and the report takes the rounds out of that case; it fires as the placer's player if they're in the raid, else the host's, else any human (a headless); a kill by a sentry (its round, or it hit him in the last second) counts for the placer, even dead, and as "By the sentries". Not tried in game.

## 2. Smarter attackers

Already in: closed doors and defences get charged; attackers are steered to you under SAIN; the second way in (tunnel or Emergency Wall) from wave 2; Black Division cut the power.

- [x] **Reconnaissance:** a scout in each break.
- [x] **Adaptive breach points:** by what the scout saw.
- [x] **Suppressive fire.**
- [x] **Flashbangs** through breaches (Raiders and up).
- [x] **Coordinated attacks:** the front waits for the second way's charge.
- [x] **Retreat and regroup.**
- [x] **Sabotage units:** the generator and the Intelligence Center (cameras once CCTV's in).
- [x] **Stolen equipment comes back.**

## 3. Siege events (one or two per invasion)

- [x] **Smoke-filled bunker.**
- [x] **Electrical failure:** breaker at the generator.
- [x] **Unexpected tunnel breach:** the wall caves in with no charge or warning.
- [x] **Silent infiltration.**

## 4. Security progression

Already in: Security counts most towards the defence rating, picks the front door, lowers what's taken on a defeat, unlocks the mounted gun (2+) and the door upgrades (2 and 3).

- [x] **Unlocks by Security level:** all nine, built at the Security station.
  - Level 1: basic alarms, reinforced locks, more barricades
  - Level 2: CCTV, better mounted gun, motion sensors
  - Level 3: shutters, emergency power, advanced breach detection
- [x] **Defence budget:** (enforced in the siege; Hideout Interiors' panel still shows each kind's own limit) points by Security level in place of the fixed limit per type (for example sandbags 1, steel 3, camera 2, mounted gun 8).

## 5. Optional objectives

- [x] **Protect the generator** for an extra reward.
- [x] **Stop the theft.**
- [x] **Defend the Intelligence Center** (holding it tells you who leads the next attack).
- [x] **Capture an attacker.**
- [x] **Recover stolen supplies.**

## 6. After the siege

- [x] **After-action report.** (Was: Now only on a defeat (**Hideout Overrun**: what was taken, what was wrecked, the state you're in). Missing: a report after a win, kills, ammo spent, damage taken, entrances breached, how each defence did.)
- [x] **Damage that stays.** (Was: Now a defeat drops one station a level. Missing: blown walls, barricades and cameras staying damaged until repaired with materials.)
- [x] **Threat board** (main menu).

## 7. Smaller additions

- [x] **Wave countdown toggle.**
- [x] **Invasion frequency presets** (casual, normal, hardcore).
- [x] **Kill counter:** on the HUD, team and yours.
- [x] **Where they're breaching:** on-screen markers.
- [x] **Practice mode:** try a layout with nothing at risk.
- [x] **Difficulty presets:** wave size, AI strength and losses together.
- [x] **Random prep time.**
- [x] **Repair barricades between waves** with materials you carry.
- [x] **Reinforcements** mid-wave.
- [x] **Endless mode:** survive as long as you can, with records.
- [x] **Fika spectating** through the cameras (as long as Fika keeps a dead player in the raid: untested).
- [x] **Security console** at the Security station.

## 8. Security monitors and the security radio (replace the tablet, 2026-12-01)

The user didn't like the tablet (a screen over the view, with no hands). In its place:

- [x] **Security monitors** (`client/SiegeMonitor.cs`): a wall screen and a desk monitor, placed with Hideout Interiors (up to 4). They show your cameras live, one after another every 6 s, in the hideout and in a siege (in a siege only with the cameras' power), from one small shared feed drawn 5 times a second and only within 15 m of a monitor. In a siege each one is a Security console (E: the cameras full screen, the shutters, the battery). **Tried 2026-12-01:** a desk monitor in a siege showed a placed camera's live picture and was a console.
- [x] **Security radio** (`client/SiegeRadio.cs`): the tablet item (same id, so a tablet you have is now a radio), renamed, ordered at the Security station, kept in a special slot. On a raid it talks (subtitles with a squelch): when they're next expected and who leads them, the countdown at 60/30/10/5 minutes, a radio check on its key (the old tablet key), and if they come while you're out, the break-in chatter then "Signal lost." for the rest of the raid. Quiet in a siege. **Tried 2026-12-01** (`dev/radio.sh`, a Customs raid): "next contact expected in about 5:44", the 5-minute call, the break-in chatter and "Signal lost."; with the invasion already in, "they're at the hideout now! Get back here!".
- [x] The tablet's on-screen device is unhooked (`SiegeTablet` is no longer updated or drawn); its code is left for now.
- [ ] The tablet's own pages that have no new home yet: the floor-plan map (`SiegePlan`), the raid map and the Tasks page, and the shutters-down-while-away setting (to move to the Security console).

<details><summary>The tablet, as it was</summary>


Written and building; none of it has been tried in the game yet.

- [~] **A tablet for the special slot:** take it out in a raid (F6) to see when the next invasion is due, and in a siege to watch your cameras from anywhere.
  - [x] The item itself (server): ordered at the Security station (Security 1), sent by message when it's ready, goes in a special slot. It's the Signal Jammer's kind of item underneath.
  - [x] In a raid: the invasion countdown, who leads it, your defences, your record.
  - [x] In a siege: the cameras live, the wave, the power, the objectives, the last report.
  - [x] **Night vision and thermal cameras:** two more builds at the Security station (night vision at Security 2 after CCTV, thermal at 3 after that). F5 steps the cameras' picture through the ones you have, at the monitor and on the tablet. Night vision lights the dark in green; thermal shows anyone a camera has in sight white-hot. Not tried in the game.
  - [x] In a raid: each camera's last picture (taken as a siege starts in your own hideout).
  - [~] **The break-in, watched from a raid:** when the countdown runs out while you're away, the tablet buzzes and shows them breaking in; then static, NO SIGNAL, and the signal's gone until you're home.
    - [ ] The film itself (MP4, H.264 and AAC, 1280×720, 8 to 15 seconds, ending before the static), as `assets/video/breakin.mp4`: scavs blowing the front door and looting the stash.
    - [x] Playing it on the tablet's screen, and the cut to static. Until there's a film, a made-up feed over the front camera's last picture.
  - [x] The screen's frame: `assets/tablet/frame.png`, rendered face on from `assets/rugged tablet 3d model.zip` with the screen cut out (`tools/tablet/make_tablet.ps1`). Its side buttons light as their keys are pressed (the mouse is the game's in a raid, so they can't be clicked).
  - [x] A map page: the hideout's floor plan, drawn from the floor the siege walked, with the front door, your cameras, yourselves and where they last got in. A raid shows it as it was at your last siege. Motion sensors aren't on it.
  - [x] **The tablet's own model and icon:** an asset bundle built with Unity from the model (`tools/tablet/make_bundle.ps1`, which needs Unity Hub open and signed in), handed to the game by the server. 2 by 1 in the stash. Not seen in the game yet: if it shows wrong, deleting the server mod's `bundles` folder puts the Signal Jammer's look back.
  - [ ] **In the hand:** pulling it out needs hand animations made for it, which a model alone doesn't give. F6 brings it straight up.


</details>

## 9. Translations

Written and building; not tried in the game yet, and no language but English has a file.

- [x] **Localisation strings:** every line the mod shows (HUD, prompts, notifications, reports, the Security console, the threat board, the tablet, settings) read from a JSON file per language, picked to match the game's language, falling back to English where a line or a language is missing.
  - [x] `en.json` with all the strings moved out of the code: `locales/client` (390 lines) and `locales/server` (72). `tools/locales/check.py` checks them against the code, and the build runs it.
  - [~] Follows the game's language setting, including a change mid-session. What's on screen follows at once; the settings' descriptions and the names in Hideout Interiors' panel follow at the next start.
  - [x] Server-side text (messages, the names of what you build, the map, the stash box and the tablet), in the language each player's game is in.
  - [x] A note in the README on how to add a translation.
  - [ ] Translations themselves.

## 10. Areas of the siege's own (asked for 2026-11-14/15)

Real hideout areas in the bottom bar (types 50, 51, 52: server `SiegeAreas.cs` adds them to the hideout's areas, the locales and every profile; client `SiegeAreas.cs` makes their templates from the Security's and their scene parts from the Library's), each put in one of your built extension rooms with no area in it (not a range, not the tunnel). Placeholder icons. Tried 2026-11-15: in the bar, named, selectable, the camera goes to their room.

- [~] **Surveillance** (4 levels: CCTV, motion sensors, night vision, thermal). The old builds of those count as built at those levels.
- [~] **Shutter control** (1 level, Security 2): shutters fitted to every doorway, dropped by any alarm (motion sensor, front door), or from the tablet in a siege; set from the tablet on a raid to be down if they come while you're out (they take half as much). **Tried 2026-12-01:** 10 shutters fitted to the hideout's doorways in the hideout and in the siege, all 10 dropped on the first alarm.
- [~] **Barracks** (1 level): with PIT Fireteams, every hired teammate is brought into the siege. **Locked until it has an empty extension room** (2026-12-01): no icon in a doorway, the game's locked look, and it can't be built until there's a room (Surveillance keeps its spot either way). Seen in the shared hideout's test: "52 ... locked until there's one".
- [x] Building them: tried 2026-12-01 through the area's own UpgradeAction (what the panel's button calls): Surveillance 2 to 3, the area and the profile both at 3.
- [ ] Default furniture for each, from a layout you decorate (Hideout Interiors) and we ship.
- [ ] Removing the mod leaves the areas in profiles: check the game ignores them, or strip them.
- [x] The automated sentry is back (2026-11-30), bought at Prapor: see section 1.
- [x] Motion sensors: just an alarm where they are (every player hears it), and the shutters drop.
- [x] Ventilation smoke floods the whole hideout from the Vents, room by room; bots see 4 m in it.
- [x] Front door's repair and upgrades at the Security station; the dark band in front of the door is gone.
- [x] Stuck attackers aren't moved through walls; Hideout Extensions' doorways open and walkable in a siege (every room reachable but the West hall).
- [~] **PIT Fireteams in a siege:** teammates were stuck waiting to start: ABPS set the siege's bot limit to 0 (now raised to 30), and their gear wasn't loaded, so they never had a gun in hand (now loaded, and they take up a weapon). The test profile's teammates only had a bayonet, which a bot can't start with, so it's not yet seen working with armed teammates.
- [ ] Attackers breaching into a room that isn't built (needs a log from a siege where it happens).

## 11. Shared hideout (asked for 2026-11-30)

**Review fixes, 2026-12-01:** sentries only shoot attackers (never PIT teammates, who now also count as in the line of fire); racks stay your own size inside the shared hideout; hideout requests from people inside take turns on the server (and the save waits its turn); layout files stay the shared ones until the shared hideout has unloaded; a resent sentry report can't take rounds twice; a shared rack's things are never left without a place if the message fails; a player who fails to show is tried again after 30 s, puppets are kept (not reloaded) while you're in the overview and looks are cached; positions are only sent when you move (or once a second); a player's own hideout request always brings crafts up to date; a refused request is answered the way SPT answers its own errors; after a reload for an out-of-date hideout, what you asked for carries on.
**Tried 2026-12-01 with two games on this PC** (`dev/shared2.sh`): both pressed SHARED HIDEOUT, walked in and saw each other's character where they stood; leaving put each back in their own hideout with levels, bonuses, stash and racks as before. The shared hideout starts from a Standard edition's hideout whoever is first in. Not yet tried: an upgrade by one seen by the other, shared Interiors layouts between two players, the shared invasion.

A **SHARED HIDEOUT** button on the main menu, beside HIDEOUT: one hideout every player on the server shares, with everything the hideout does. Your own is never touched. See `PLAN-shared-hideout.md`. All written and building; **none of it tried in the game yet**.

- [x] **A. Swap in and out.** The server (`server/SharedHideout.cs`) keeps one shared hideout in `shared/hideout.json` (made the first time from a new profile's starting hideout) and puts it in a player's profile as their Hideout when they go in (the same object for everyone inside); their own hideout, bonuses and racks are put aside and put back when they leave, the game closes, a raid starts, or their game goes quiet for 90 s. Their profile is never saved while they're inside (a prefix on the server's save), so the file on disk is always their own; nothing is allowed at all if that guard couldn't be put in. One tick a second for everyone inside, so crafts and fuel don't go faster with more players. A rack someone else built in there, that you'd put things in, is sent to you by message when you leave. Client: the button, the reload (the game's own `AfterErrorHandler`), the panel (who's in, LEAVE), HIDEOUT and PLAY put yours back first. Not tried in game.
  - [ ] If the button looks wrong in the game's menu layout, the IMGUI fallback only draws when the clone couldn't be made.
- [x] **B. Seeing each other.** Everyone inside is told where the others are, five times a second in the hideout; each is the game's own character model in their own gear, walking as they walk, with their name over their head. Not tried in game.
- [x] **C. Layouts.** Hideout Interiors' decorations and things, Hideout Extensions' moved areas and floor plans and this mod's rooms use `*.shared.json` files while you're inside; the server keeps the latest of each, fetched as you go in and each reload, and sent when saved (quiet for 1.5 s). Last writer wins. Not tried in game.
- [x] **D. Invasion.** The shared hideout has its own schedule and record (`state.json`, "shared"); inside it, the menu alert is the shared hideout's, Defend starts the siege with the swap kept, and the others join through Fika as for any co-op siege. A defeat knocks one shared station down a level, and each defender loses what their own defeat would take by the shared hideout's Security, picked at random from among their most valuable things (stash, racks, mannequins; asked for 2026-12-02, not tried in game); whoever dies loses what they carried and comes round hurt. A win pays each player's objectives and their stash boxes as usual. Everyone's put back in their own hideout afterwards. Not tried in game.
  - [ ] A player already inside who joins the host through Fika's own screens is put back in their own hideout as the raid starts (they help as any friend does); only the host defends from inside.
- [x] **The SHARED HIDEOUT button sits under HIDEOUT:** same size, one step down (the menu's own spacing, measured from the neighbours), and the buttons below it move down by that much (put back if ours goes); a layout group gets it by sibling order instead. Not tried in game.
- [x] **E. One editor at a time.** A lease lock on the server (`server/SharedHideoutLocks.cs`, `/hideoutsiege/shared/lock` and `/unlock`): `decor` (Hideout Interiors' decor mode), `extensions` (Hideout Extensions' build panel and floor plan) and `area:<type>` (a station's panel, upgrade or install). Lapses after 20 s unheard (the position poll counts) and goes when its holder leaves; the server refuses hideout requests for a station someone else holds. The game asks off the main thread before opening any of them, says who's at it if refused, reloads first if the hideout is out of date, gives the lock back when it closes, and the top panel says who's doing what. Not tried in game.
- [x] **F. How it starts (asked 2026-12-02).** The first press of SHARED HIDEOUT on a server with no shared hideout asks how it starts (`client/SharedStart.cs`): a copy of a hideout on the server (yours first, then the rest by levels, from a list) or from scratch. The server (`server/SharedHideoutStart.cs`, `/hideoutsiege/shared/start`, `enter` with `From`) copies the areas at their levels with their slots emptied (no fuel, filters or GPUs), no crafts, no builds under way, finished improvements (the front door's upgrades), the walls and floor, the siege's areas and the bonuses bar stash rows; the layouts that player's game last sent (`/hideoutsiege/shared/own`, sent from the menu once a minute if changed, kept in `shared/profiles/<id>/`) become the shared ones, and their sentry placers the shared hideout's. Someone who chose while another started it goes into theirs and is told. The Fika headless isn't in the list. Test: `dev/duo.sh sharedstart`. Not tried in game.
- [ ] Shared hideout "Invade now" as a menu button (the F12 **Invade my hideout now** does it, while inside).
