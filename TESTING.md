# Test checklist

## Before you start

1. **Update the Fika server.** The installed 2.4.0 server is too old for the 2.4.6 client, so Fika closes the game on launch. Run this once in PowerShell, with the game and server closed:

   ```powershell
   & "D:\Tushonka - Hideout Siege\tools\update-fika-server.ps1"
   ```

   If it won't run, install `Fika.Server.Release.2.4.2.zip` from the Fika-Server-CSharp releases page by hand.

2. **Log in as `siegedev`** in the launcher. Your three real profiles won't load while their mods are parked. `siegedev` is a copy of `us2` with the modded items removed, full hideout, and an AK, armour and a rig.

## What to try

- [ ] The red "HIDEOUT IS BEING INVADED" banner appears at the top of the main menu, in the same dark style as the game's menus. Hovering **Start the Defense** and **Later** lights them up, and clicking anywhere on each one works.
- [ ] When you aren't invaded, the main menu shows a small "NEXT INVASION" countdown, which turns into the banner when it reaches 0.
- [ ] In the raid, a small readout sits a little below the top of the screen: BREACH and a timer, then the wave, hostiles left and the break timer. Announcements are smaller, and pickups show a small line lower down, only on your own screen.
- [ ] **Later** hides it. It comes back after your next raid.
- [ ] **Start the Defense** goes to the raid screen showing "Your Hideout". Choose Host Raid, then Start Raid.
- [ ] The security camera shows one scav walking down to your front door, setting a charge and walking back up, with no running, sliding or stutter, without jumping back up the stairs, and never through the door or a wall. Space skips it, and the charge is still on the door.
- [ ] Nobody's inside the hideout before the door blows (no "was inside the front door" in the log), and no attacker goes through a wall or a shut door during the fight ("Kept a ... from going through a wall" in the log shows where one would have).
- [ ] The scav on the camera has his gun on his back and the D-BREACH charge in his hand, hanging naturally, not floating or through his leg.
- [ ] He kneels and it moves from his hand on to the door without changing size: the right way up, label facing out, its back flat on the door, about handle height. It doesn't sink into the door or float off it.
- [ ] He has a gun in his hands again when he comes through the door after the blast.
- [ ] A scav breaching an inner door does the same: gun away, charge on, gun back as he leaves.
- [ ] No reloading or dropping sounds before the camera comes on.
- [ ] Once it's on the door its red lamp blinks and glows.
- [ ] Starting the camera, the door blowing and each wave starting don't freeze the game. The loading screen is about 10 seconds longer to pay for this.
- [ ] You wake up by the bed, facing down the hideout, without your own body in shot, and can move, shoot and take damage from then on.
- [ ] Guns hang on the weapon racks where your real hideout shows them, against the rack and side on, with magazines flat in the space left over. You can reach and **Take** every one.
- [ ] Armour, rig, backpack and helmet are at the gear rack, and **Take** puts each one on. Nothing needs searching.
- [ ] With an unbuilt rack, those things are on the floor by the bed instead.
- [ ] Guns fire straight away if you had a loaded magazine or spare. Meds and injectors are in your pockets with their quick slots still set.
- [ ] In co-op, you can see your friend's whole body, not just arms, and they can see yours.
- [ ] The hideout stays lit until you use the generator: "Turn off the generator" appears when you look at it, and the lights go out and come back for everyone.
- [ ] With the generator off, scavs switch on the light on their gun if they have one (and off when the power's back). Scavs without a light are all but blind: you can get within a few metres. FPS holds up better than it did with the red alarm.
- [ ] Taking any item leaves you able to look around within a second, including your first gun.
- [ ] Mannequins: each stands on its stand, dressed as in your real hideout. Looking at one offers the whole loadout or each piece, and what you take comes off it.
- [ ] Magazines on the rack can be taken between waves, or swapped for your emptiest when you've no room.
- [ ] Rack gear: guns on your real weapon racks appear in the siege, with matching stash magazines. **Back up your profile before testing this one.**
- [ ] After the raid: anything left on the racks is still on your real racks. Anything you took and died with is gone. Anything you took and extracted with is on you, and gone from the racks, with no duplicate.
- [ ] Quit or crash mid-siege: nothing has gone from your racks or stash.
- [ ] Medstation and Nutrition Unit: looking at them offers the action during prep and breaks, once per break, and says why not otherwise. Health and energy really change.
- [ ] Mounted gun (Security 2+, placed with Hideout Interiors): it stands where you put it with its tripod, Operate works, it fires and hits, and leaving it gives you your own gun back. A client sees it and the shots.
- [ ] With no mounted gun placed in Hideout Interiors, there's no gun in the siege ("No mounted gun" in the log).
- [ ] Second way in (Emergency Wall door built, wave 3+): a warning, a charge, a blast, then attackers from the side you aren't on. Nobody's visibly standing frozen beforehand.
- [ ] Bullets don't go through the doors, either way.
- [ ] With Hideout Extensions: every room you've built is there, with its doors and lamps, and none you haven't. Areas you moved are where you put them, and if you moved the Rest Space you wake up by its beds.
- [ ] With Hideout Extensions: attackers can follow you into the rooms, and switching the generator off darkens the rooms' lamps as well.
- [ ] With Hideout Interiors: things you moved or hid are as you left them, and your decorations are there.
- [ ] In co-op with those mods: the other player sees the host's rooms, layout and decorations, not their own.
- [ ] No stutter between waves: the breaks run as smoothly as the fights.
- [ ] Waves 1 and 2 are scavs and wave 3 onward is Black Division, whatever the defence rating (3 to 5 waves by rating). "WAVE 3 - BLACK DIVISION" shows when they first come.
- [ ] "THEY'VE CUT THE POWER" before wave 3 and never before a scav wave. After it the generator says "They've cut the power" and won't switch back on, for the rest of the raid, even if you'd switched it off yourself first. In co-op, neither player can switch it back on. The mounted gun stops by itself while it's out.
- [ ] Hideout Interiors' decor panel has Mounted gun in its Defences tab; placed, it's where the siege's gun stands and the way it faces. A second one won't go in ("1 of 1").
- [ ] Die in a siege: the most valuable stash things are gone (fewer with a better Security), you're badly hurt (less with a better Medstation), and you can start a raid straight away once you've healed. No RECOVERING on the menu.
- [ ] After losing, through the end-of-raid screens with NEXT: after the experience screen, HIDEOUT OVERRUN (laid out like the raid statistics) lists what was taken with each one's value, your health, energy and hydration, and your Security and Medstation, each section with its icon and its own heading. NEXT goes on to the heal screen, BACK back to the experience screen. Skip the screens with Main menu and it's on the main menu instead. It's shown once. The invasion banner doesn't show while the menu's still loading after a raid, and Start the Defense never leaves a blank menu.
- [ ] Take Mannequin 1's whole loadout, then die: it's gone from your real mannequin (the server log says how many items were taken). Take it and survive: it's on you, not on the mannequin. Leave it: still on the mannequin.
- [ ] A rig or backpack from your gear rack or a mannequin opens without searching, with everything in it shown.
- [ ] Attackers keep coming at you, and nobody jams in the tunnel round the earth bank.
- [ ] Through the tunnel wall: everyone who comes through it gets to you. Nobody's left standing still in the room it opens into (if one is, the log has "had no way to" with where it was).
- [ ] With two or more of Hideout Extensions' rooms built: over a few invasions the tunnel isn't always in the same room ("This invasion's tunnel goes to the ..." in the log). In co-op, both players see it in the same place.
- [ ] Raiders, Rogues and Black Division have night vision down while it's dark (and in co-op, the other player sees it too).
- [ ] The tunnel (wave 2 on, with Hideout Extensions' rooms): a ragged, scorched hole; a dug tunnel behind it with a bank of earth; nobody visible waiting before they come round it.
- [ ] Before the tunnel's wall is blown, you can't tell where it'll be: the wall's paint band and texture carry straight across ("The tunnel's hole is covered: the ... carried on over it" in the log).
- [ ] Nobody waiting to come through the tunnel turns up in the room next to it ("not where he waits" in the log shows one that was moved back).
- [ ] You can't walk into the tunnel once it's open, or through the cultist room's gate once it's blown: you stop where you were and "You can't go that way" shows. You never end up under the map ("Kept you out of" in the log).
- [ ] On the security camera, the scav walks down the steps with his feet on them (not floating at the landing's height), sets the charge and walks back up.
- [ ] Hideout Interiors' decor panel has a Defences tab (after Other, before Hidden) with Sandbags, Steel barricade, Barbed wire and Mounted gun, each showing "N of M". Past the limit it won't put another in and says why; deleting one frees a place.
- [ ] Sandbags in the siege stop bullets and attackers go round them.
- [ ] Steel barricade: bullets stop on the plate but go through the slit; you can stand between its props right up to the slit and shoot through it; attackers go round it. It looks right (olive plate, slit with a hood, props behind).
- [ ] Barbed wire: walking into it slows you to a crawl, stops you sprinting, and hurts your legs as you push on ("Caught in the wire"); out of it you're back to normal. Attackers walk into it and are slowed too. Bullets go through it.
- [ ] Sandbags or a steel barricade put in a doorway or out on the stairs aren't there in the siege (the log says why), and nothing jams.
- [ ] A wall of sandbags and steel built right across a room or corridor, you behind it: "THEY'RE BREACHING YOUR DEFENCES", one walks up, sets a charge on a piece of it, backs off, and that piece blows ("has been blown" in the log); they come through the gap. Sandbags stacked on blown ones come down with them. A wall with a way round it isn't blown, and nobody's ever moved to the other side of one.
- [ ] "THEY'RE BREACHING" / "THEY'RE BREACHING YOUR DEFENCES" only shows once he's kneeling at the door or the defence, never while he's still on his way.
- [ ] Kill the attacker going to breach a door or your defences while he's setting it: "BREACH STOPPED", nothing blows, and a few seconds later another one goes. Kill him on his way: nothing's said and nothing blows. Kill him after it's on: it still blows.
- [ ] A charge never appears on a door or defence with nobody kneeling at it ("didn't get to" in the log when one gave up).
- [ ] No freeze as the cinematic starts (your custom walls, floor and ceiling are already in) or when the security camera's REC dot first shows.
- [ ] With SAIN: hide somewhere out of sight; attackers come looking rather than waiting at the stairs, and fight as SAIN once they see you.
- [ ] With Black Division: its troops and raiders arrive armed (no "came without weapons" warning in the log).
- [ ] Attackers wait out of sight past the cultist room's gate, not at the top of the stairs. At the breach the gate blows with the front door and they come down the stairs.
- [ ] From wave 3 with Hideout Extensions' rooms built: "THEY'RE COMING THROUGH A WALL", a charge goes off in a room's wall, rubble, and attackers come in through the hole from a tunnel.
- [ ] Hide in an extension room behind its door: attackers blow every door between you and them.
- [ ] Mounted gun: with nobody on it, it turns slowly to attackers in front of it and fires short bursts that don't wipe a wave on their own; it stops when it's out (30 rounds a wave), and never fires through one of you. Operate still works.
- [ ] Front door upgrades: in the hideout, the prompt at the front door shows the cost and builds it. In the siege, a reinforced door holds the first charge ("THE DOOR HELD"), and its bars come off as it takes hits.
- [ ] Nobody attacks during the 60 seconds. The front door won't open, and the charge beeps for the last 10, with its lamp blinking faster and staying on just before it blows.
- [ ] The door blows and the attackers run down and through it one after another, without jamming on the stairs or popping through the door. Later waves come the same way.
- [ ] Every gun is on a rack, none left on the floor by the bed.
- [ ] Walk out of the blown door during a break, or shoot someone waiting up the stairs: the next wave starts straight away.
- [ ] Standing near the door when it blows blinds and concusses you for a few seconds. Staying back at the beds doesn't.
- [ ] Shut the Emergency Wall's door between you and them: nobody should come through it until one walks up, sets a charge, backs off and it blows.
- [ ] Looking at a station, lamp or radio during the siege doesn't freeze or crash anything, and neither does what's behind a gun when you take it.
- [ ] Taking your first gun, first magazine and first piece of gear doesn't freeze the game. You're held still for a moment as you reach for it, the same as any pickup in a raid.
- [ ] After winning **and** after losing, the Hideout opens normally, and another siege starts from there.
- [ ] The beep, static, siren and explosion sound right. This hasn't been heard yet, because all testing was muted.
- [ ] Fighting feels fair: try it with real gear and see whether attackers are too fast, too many, or too quiet.
- [ ] Bodies can be looted, and what you take is kept after leaving.
- [ ] Winning gives the server's time to loot (ten minutes unless config.json says otherwise; "Loot them..." line), F8 leaves sooner, and no reward message arrives from Prapor.
- [ ] Stash station: Open stash shows an empty grid called Stash. Put loot in, win or lose: it's in your real stash afterwards, with nothing doubled. With a full stash, what doesn't fit comes by system message.
- [ ] Take a backpack from a gear stand, fill it, drop it, fill another: after the raid that loot is in your stash and the bags are still on your stands.
- [ ] Lose a Black Division siege: several things taken (4 at Security 3), and Hideout Overrun has a "Wrecked in your hideout" section (Security, Vents or Illumination down a level, or the front door's top upgrade). The hideout shows it at the lower level.
- [ ] Dying ends the raid as a normal death after about 9 seconds.
- [ ] A friend can join through Fika's server browser.
- [ ] A normal raid plays as usual afterwards.

To get the banner again straight away: F12 > Tushonka: Hideout Last Stand > Testing > Invade my hideout now.

## The tablet and translations (new, never run in the game)

- [ ] The game starts, and the log has `[siege] Language: English.`
- [ ] The HUD, the menu alert, the threat board and F12 read as they did before.
- [ ] Copy `locales\en.json` to `ru.json` beside the plugin, change a line or two, set the game to Russian and restart: those lines change, the rest stay English.
- [ ] The server log has `the security tablet is in the game (N special slots take it)`, N above 0.
- [ ] At the Security station: **order a security tablet** is offered. Ordered, it comes by message half an hour later (the next time you're in the hideout after that), and it can be ordered again.
- [ ] The tablet goes in a special slot.
- [ ] The server log says the tablet uses the Signal Jammer's model. Its icon loads in the stash (not a spinning circle) and it can be dropped and picked up in a raid.
- [ ] The flea market has no Security tablet offers (after a server restart), and the server mod folder has no `bundles` folder.
- [ ] With the tablet up: the game's pointer shows; moving the mouse doesn't turn you and clicking doesn't shoot. Clicking a page opens it, the wheel over the pages goes through them, the case's buttons work (power closes, up/down page, menu goes home), the X and a click off the tablet put it away. Escape puts it away without opening the game's menu. Afterwards, looking and shooting work as before.
- [ ] The **Tasks** page (raids only): your started tasks, this map's first, with a bar for each part that counts. Kill a scav for a kill task: within a second or two its count goes up and the part ticks amber (done this raid). A task that becomes ready to hand in goes green, to the top, and the number by **Tasks** counts it.
- [ ] The **Map** page (raids only): "Surveying the area" once per map, then the map from above with you (amber, a line the way you face) and your extracts. Wheel zooms on you, drag moves, **ON ME** comes back. The next raid on the same map shows it straight away (from `config\HideoutSiege\maps`). In a siege it's the hideout's floor plan as before.
- [ ] Threat board: the new panel. CLOSE, the X, Escape and a click off the panel shut it, and none of them press the menu's EXIT (or anything else) underneath. Practice, Endless and the alert's buttons don't click the menu behind them either.
- [ ] Security cameras look like the game's own camera on a dark post, and the picture at the monitor and on the tablet comes from its lens.
- [ ] A security shutter has its texture (no "Couldn't load the shutter's model" in the log).
- [ ] With cameras, sensors or shutters placed but not built: as the siege starts, a line says which aren't built yet; the tablet's Hideout page says so too. Built: the tablet's plan shows the sensors, red when one sees movement, and the Hideout page says when.
- [ ] On the Cameras page, the < and > buttons switch cameras (live in a siege, the last pictures in a raid), and the mode button steps through night vision and thermal.
- [ ] In a raid with it on you, Left Ctrl+T brings it up; without it, a line says to order one. Up and down change the page. Change the shortcut in F12 and check it again.
- [ ] In a siege: the Cameras page shows your cameras live, left and right switch. The log has `Kept a picture from N of your cameras`.
- [ ] With **night vision cameras** built: F5 while watching turns the picture green and the dark parts can be made out (cut the generator to check). The hideout itself doesn't get brighter to your own eyes.
- [ ] With **thermal cameras** built: F5 again darkens the picture and people in a camera's sight show white, not ones behind a wall.
- [ ] In a raid after that: the Cameras page shows those pictures.
- [ ] The tablet's case is the picture of your model, and the screen sits inside it at any resolution.
- [ ] In a siege: the Map page shows the floor plan the right way round (walk towards the front door and your dot does too). The log has `Drew the floor plan for the tablet`.
- [ ] In a raid as the countdown runs out: the tablet buzzes, shows the break-in, then NO SIGNAL.

## With your full mod list

`F:\SPT\_mods_removed_20261105\restore.ps1` puts the parked mods back. Black Division's Breacher, Support and Lead bots came without weapons in testing, even with WTT Armory, so this log line is worth checking:

`bots came without weapons`

If it appears, those roles were replaced by Black Division assault troops, and the siege carries on.

## The siege's rooms (Hideout Extensions), the sentry and the shutters

`dev/rooms.sh` runs a siege with all three rooms and the builds in, the sentry placed with 300 rounds, the tablet and each room pictured, and puts everything back after. Tried 2026-11-15: rooms built and furnished, 11 shutters fitted and dropped on the breach, the sentry fired from its box and the server took the rounds off, every room but the West hall walkable.

- [ ] In the hideout: the three rooms are offered by Hideout Extensions (Surveillance room off the East hall, Shutter control room off the South wing, Barracks off the Annex south room), with their costs and Security levels.
- [ ] Built: the Surveillance room's desk offers CCTV, motion sensors, night vision, thermal and breach detection; they're no longer at the Security station. The Shutter control room's panel offers the shutters.
- [ ] The sentry's prompt (at the gun you placed, or a click on it on the overview) opens the inventory with its case on the left: a PK 100-round box or PKTM 250-round belt of 7.62x54R goes in, nothing else does, and it's still there after leaving the hideout. A sentry another player placed says they load it.
- [ ] In a siege: the Surveillance desk opens the console; shutters drop on the breach and on a motion sensor; the sentry stops when the box is empty, and a grenade by it knocks it out.
- [ ] PIT Fireteams with the Barracks built: all hired teammates come, and fight (known problem: PIT's setup times out in a siege, see the roadmap).

## Areas and the rolling shutters (2026-11-15)

- [ ] Server log with PIT Fireteams installed: "PIT Fireteams is installed, so every profile has the Barracks built". In the hideout the Barracks is level 1 with no build button. With PIT in `_mods_disabled`, the server still starts and the Barracks stays at level 1.
- [ ] In a siege with PIT: teammates are moved into the Barracks' room ("of your teammates start in the Barracks").
- [ ] Icons: the log line "The game's area icons: ..." gives the Security icon's size, and "Area 50's icon is ..." which of ours was used. In the bar ours are the same size and weight as the Security's and the Library's, normal and hovered. (Read from the game's files: the area icons are "Security", "Library" and so on, 28 x 28, and "icon_security" and so on, about 54 x 54 with a black shadow; neither has the hexagon in it.)
- [ ] No room for an area: it's left on the Library's spot, not out of the game. The game only sets an area up through its scene part (`HideoutController.InitHideoutAreas` goes through `_areas`), so a served area without one would most likely throw when picked in the bar. Its descriptions start with "Not in a room of its own yet" (or "Needs Hideout Extensions"), and a message says so once a game.
- [ ] Builds: no timer over 20:00.
- [ ] Shutters: fitted to every usable doorway, the right size, nothing through the walls (the box is behind the curtain, on your side). They roll like `tools/shutter`'s GIF, the bar stopping just under the box. Switch, Security console, Shutter control room console and tablet all work.
- [ ] With motion sensors: a sensor tripped drops every open shutter but the ones with one of you in the doorway. Without sensors, nothing drops by itself (not on the breach either).
- [ ] Shut out by a shutter: the first charge leaves it standing and bent with "Shutter holding"; the same attacker goes back for another; the second blows it. Defences lost goes up by one. It's offered for rebuilding.
- [ ] Co-op: both games show the same shutters, the same damage, and a late joiner sees it.

## Surveillance with the shutters, and the furnished rooms (2026-11-15, later)

Laid out without the game first: `tools/rooms/preview.py` draws a room from above with the props' real shapes, with the same sums as `SiegeFurnish` (pictures were checked for the Annex far room, the South wing and the East hall).

- [ ] Server log: "the Surveillance and Barracks areas"; a profile with Shutter control (51) loses it and the hideout loads.
- [ ] Rooms: the Barracks in the Annex far room (split by its pillar wall), Surveillance in the South wing.
- [ ] Furnished, first time in each room: log "Furnished the ... in the ...: N things"; the Barracks as bunks one side, table, sofa and TV the other; Surveillance as desks under the screens, racks, map table. Nothing upside down, through a wall or facing the wall. (Fronts were read from pictures of the props: the TV, monitors and wall screens are the likeliest to face the wrong way.)
- [ ] A room with decorations of yours already in it isn't furnished ("left as you have it"). Note: the "hi" profile's Annex far room has some, so the Barracks there stays as it is: take those out in decor mode and come back into the hideout to see the layout.
- [ ] The furniture moves in decor mode and is kept; it's in the siege's copy of the hideout.
- [ ] Siege: Surveillance level 1 fits shutters to half the doorways (log "nearest the front door"), level 2 to all. The Surveillance desk is the console.
- [ ] PIT teammates in the hideout: a few seconds in, log "[crew] N of your M PIT Fireteams teammates are about the Barracks"; they stand at the spots (by the TV, the table, between the bunks), the right way round (the model faces back along its holder, as on the profile screen: the likeliest thing to be wrong), dressed and moving like the profile screen's model, with their guns. They go when you leave the hideout, with no errors in the log, and come back next visit.
- [ ] Moving with Hideout Extensions: right-click the Surveillance or Barracks icon on the overview, move it, put it down. The furniture and the teammates go with it (the furniture is owned by the area now: the first visit swaps the earlier loose copies for owned ones, log "Furnished ..."). Next visit it's still there; the area keeps its room (`BepInEx/config/jrs.hideoutsiege.rooms.<profile>.json`).
- [ ] In a siege: log "[areas] 2 of the siege's areas in the siege's copy of the hideout" before Hideout Extensions' "area(s) moved"; the areas, their furniture and the Surveillance console are where you moved them; PIT teammates muster at the Barracks' spots.

## Compact areas and wandering teammates (2026-11-15, latest)

The areas were in the wrong scene before (the game's areas are the hideout scene's roots, so a copy went into whatever scene was active), which is why Hideout Extensions couldn't move them. `tools/rooms/preview.py <props pictures> <area> <out.png>` draws an area from above and in front.

- [ ] Each area stands against the back wall of its room, facing in, with its furniture; nothing floating, sunk or facing the wall. Log "[areas] 50 goes in the ..., with N things".
- [ ] The earlier Hideout Interiors furniture is gone (log "The N decorations an earlier version furnished the rooms with are gone").
- [ ] Right-click the Surveillance or Barracks icon on the overview: it follows the mouse with its furniture; put it down, leave and come back: it's still there. In a siege it's there too, with the Surveillance console at its desk.
- [ ] Teammates: they walk (legs moving, not sliding) between places in front of the Barracks and stand a while. If they slide, the menu model's animator isn't taking Speed/Direct_Y: note it.

## Teammates about the hideout, shutters in the hideout, wall cameras, the new siege map (2026-11-16, built, not run in game)

- [ ] Teammates: a few seconds into the hideout, log "[crew] N of your N ... live in the Barracks ..., and get about P places in the hideout through D doors". Within a minute some leave the Barracks, walk to areas and rooms elsewhere, stand facing them, and come back now and then.
- [ ] A teammate at a shut door: it swings open (the door's own sound), they walk through, and it shuts behind them once they're 2 m past, but not with you standing in it. No walking through shut doors, no stopping at a locked one.
- [ ] Shutters in the hideout, with Surveillance built: rolled up on the doorways (half at level 1, all at 2), log "security shutters fitted to the hideout's doorways (to show)". The switch rolls one down and up. Leaving and coming back: no errors, fitted again.
- [ ] Bracket camera (Defences tab, "Security camera (bracket)"): lift it onto a wall with the green arrow, push it flat with X/Z, tilt it with the rings; one on the ceiling too. In a siege the tablet's picture looks the way each head points (tilt included), and its cone on the map points the same way. A motion sensor up on a wall still trips when they walk past within 6 m.
- [ ] Siege map: walls outlined, grid, room and area names not piled on each other; it fits the hideout (not a thin strip). Wheel zooms, drag moves, FIT and ON ME work. Camera cones point the way each looks; clicking a camera opens the Cameras page on it. Sensors' rings; shutters amber when down. An attacker in front of a camera shows red.
- [ ] In a raid afterwards: the kept plan shows the cameras, sensors and shutters, "AS AT YOUR LAST SIEGE".

## Two players against the second PC (2026-12-01, run)

`dev/duo.sh <solo|coop|shared|sharedsiege|sharedstart|hideout>` runs SiegeOne (F:\SPT) and SiegeTwo (F:\SPT_CoopTest) against the test
server on the second PC (`dev/remote.sh`), so no real profile is used. `dev/duo.sh clean` when done.
`sharedstart` empties the test server's shared hideout first (`dev/remote.sh noshared`): SiegeTwo reaches the menu and sends its layouts, SiegeOne presses SHARED HIDEOUT, is asked how it starts (pictures `duo_shared_start.png` and `duo_shared_start_list.png`) and copies SiegeTwo's (`SIEGE_SHARED_FROM=me|scratch|<name or id>` for another); SiegeTwo waits until it's started, goes in without being asked, and both leave.

Run and passed: two players in the Shared Hideout (they see each other, the decor lock is taken and given back, both leave
with their own hideouts); a co-op siege of SiegeOne's hideout (5/5 won); the Shared Hideout invaded and defended by both (3/3
won, both put back in their own hideouts); a solo siege (5/5); the hideout tour (Surveillance, Barracks, 10 shutters).

Fixed from these runs: SHARED HIDEOUT over EXIT on the menu; the shared badge over the invasion alert, and the alert over
ENTER in the hideout; no invasion alert (and no way to start the defence) while walking about the hideout in first person;
a stale position answer that could put you out of the shared hideout as you went back in; the monitors and the other mods'
lookups costing up to 1 ms a frame (now about 0.06 ms in a siege).

Still to try by hand: the West Hall build card (Hideout Extensions, made to fit its text), and Esc from walking about with the
alert up.

## Filmed tests (2026-12-02)

`TESTLIST-1.0.0.md` lists everything new in 1.0.0, how each is tested and what happened. `dev/film.sh <run>` runs a test
through `dev/duo.sh` with each game filming itself (the driver's `SIEGE_RECORD`: 1280x720, 20 fps, through the ffmpeg that
comes with the Python package imageio-ffmpeg) into `dev/clips/raw/<run>/`, with a `.marks.tsv` of every log line at its
second of the film. Runs: `show` (a siege with every event, tactic and objective made certain), `hideout`, `decline`, `modes`
(practice and endless), `coop`, `radio`, `sharedstart`, `sharedsiege`. `SIEGE_SHOW` keeps the player's eyes on what's going
on in a siege; `SIEGE_ALWAYS` makes every chance come up. Afterwards:

- `python dev/cut_clips.py <run>` cuts each test's clip (`dev/clips/<run>/<id>_<name>.mp4`, a contact sheet `.jpg` of each);
  `--find <regex>` lists matching marks with their seconds.
- `python dev/clips_index.py` makes `dev/clips/index.html`, every clip with its test and result.
- `dev/duo.sh clean` when done.

Don't edit `duo.sh`, `film.sh` or `remote.sh` while one is running: bash reads them as it goes and stops part-way.
