# Tushonka: Hideout Last Stand

Your hideout gets attacked. An alert appears on the menus, you click **Start the Defense**, and you load into a raid set in your own hideout, with your stations at their real levels and your chosen walls, floor and ceiling. A security camera shows a scav coming down the stairs and setting a charge on your front door. You wake up in the Rest Space with a minute to get your guns off the weapon rack and your gear off the gear rack, then the door blows and they come through in waves. The stronger your defences, the tougher they get.

For SPT 5.0. Works alone or with Fika.

## What you need

| Mod | Needed? | What it does here |
|---|---|---|
| **SPT** 5.0 | **Required** | |
| **[Hideout Interiors](https://github.com/JRS-Mods/HideoutInteriors)** 2.0.0+ | **Required** | Its decor panel's **Defences** tab is where you place sandbags, steel barricades, barbed wire, blast shields, security cameras and monitors. Your moved, hidden and decorated things are in the siege as you left them, and in the shared hideout everyone's decorations show as they're made. Without it, this mod doesn't load. |
| **[Hideout Extensions](https://github.com/JRS-Mods/HideoutExtensions)** 2.0.0+ | **Required** | The siege's own areas, **Surveillance** (cameras, the camera alarm, shutters, night vision, thermal) and the **Barracks** (PIT teammates), each take one of its rooms. With its rooms built, the attackers tunnel up to one and blow through its wall as their second way in (otherwise it's your Emergency Wall door). Your built rooms and moved areas are in the siege, and in the shared hideout everyone's moves show as they happen. Without it, this mod doesn't load. |
| **Fika** 3.0+ | Optional | Co-op: the host runs the siege and everyone defends the host's hideout; everyone needs the same version of this mod. A Fika headless can host it too. Needed for the **Shared Hideout**. Tested with 3.0.0. |
| **PIT Fireteams** 1.1+ | Optional | Your AI teammates defend the hideout with you, muster in the Barracks (built for you) and walk about your hideout between raids. Attackers can't be recruited. Tested with 1.1.1. |
| **SAIN** 4.5 (with BigBrain 1.5) | Optional, harder | Smarter attackers, and suppressing fire. The siege steers them towards you when SAIN would have them sit in cover. Tested with 4.5.1. |
| **CS Gas** 2.0 | Optional, harder | In a siege that cuts the ventilation, PMCs and Black Division bring CS gas and gas masks: pack a mask yourself. Tested with 2.0.1. |
| **COMET** 1.3 (with SAIN 4.5.1) | Optional, harder | Its combat AI drives the PMCs among the attackers as it does in a raid: crossfire, grenades and cover, so they're tougher to hold off. Tested with 1.3.0. |
| **Black Division** | Optional, harder | One of the last waves you can get, from 50% defences. Without it, Raiders and Rogues come in their place. |
| ↳ MoreBots (with its patcher), WTT CommonLib, WTT ContentBackport, SAIN | Needed by Black Division | Black Division won't load without all of these, and you get Raiders and Rogues. |
| K9 Companion 1.5.3+ | Works alongside | Your dogs are shown to the other players in the shared hideout (1.5.3 or later). |
| Extra Lives | Works alongside | A siege counts as a raid to it: you start with your lives, and going down is its downed and revive. |
| WTT Armory | Works alongside | Tested with it installed. Black Division has loadouts that use it. |
| ORBIT | Works alongside | Its bot brain stays out of the siege. Your other raids aren't affected. |
| Bot Placement System, Waypoints | Works alongside | Tested with them installed. Nothing to set up. |
| Vagabond | Works alongside | You can only defend when you're at your hideout; away from it, Decline or they help themselves while you're out. The siege doesn't move you on the map. |
| Tushonka Territories | Works alongside | Its faction spawns and kill counter stay out of the siege. Your other raids aren't affected. |

**Some of these make sieges harder.** SAIN and COMET make the attackers fight smarter, CS Gas has them gas you out, and Black Division brings the toughest last wave (with WTT Armory's kit). If it's too much, turn **Difficulty** down in F12.

## How a siege goes

1. **The alert.** When your hideout is invaded, a banner appears on the menus. Click **Start the Defense**, or **Decline** to let them in: nobody's hurt, but they take a share of what your stash, weapon racks and mannequins are worth (less the better your Security station). When you're not under attack, the main menu shows a countdown to the next one. In co-op, the host starts it and the others join through Fika's server browser as usual.
2. **The security camera.** A few seconds: a scav walks down the stairwell to your front door with his gun on his back and the charge in his hand, sets it on the door and walks back up. The feed cuts out and you wake up by the bed. Space skips it. Nobody can be hurt while it plays.
3. **Get ready.** You have 60 seconds. Your guns and spare magazines are on the weapon racks, and your armour, rig, backpack and helmet are at the gear rack, with everything still in them. Just pick them up: nothing needs searching. Guns are ready to fire, with your fullest spare magazine in and a round chambered. Meds and injectors are in your pockets where they fit, so their quick slots stay set. Haven't built a weapon rack yet? You keep your guns on you. No gear stand? You keep your armour, rig, backpack and helmet on. So you can defend from your first day. The door is locked until the charge goes off, and it beeps for the last 10 seconds. Not ready after all? Leave before the door goes and it costs you nothing: what you have on you stays yours, your gear goes back to your stash, and they're still coming. Once they're in, leaving is losing.
4. **The breach.** The door blows, and so does the gate of the cultist room at the top of the stairs: the attackers have been waiting past it, out of sight, and they come through the cultist room, down the stairwell and through the front door. They know you're there. Each wave ends when all its attackers are dead, then you get three minutes to heal, reload and loot.
5. **The end.** Hold through the last wave and you have ten minutes to loot (and put what you want in your stash box: see [What it costs and pays](#what-it-costs-and-pays)) before you leave as **Survived**. Press F8 to leave sooner. If everyone dies, the raid ends as a normal death.

The door is whichever one your Security level has: wood, grille or steel. An unbuilt Security station gets the wood one. You can make it hold out longer: see [Upgrading the front door](#upgrading-the-front-door).

![The charge goes off, BREACH, and the first wave comes through the front door](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/03_breach.gif)

**The dark.** When the last wave is Black Division, they cut the power a few seconds before they come in ("THEY'VE CUT THE POWER"): every light goes out for everyone. It stays cut for the rest of the raid: the generator won't switch back on. Before that, with a generator built, you can switch the power off yourself (walk up to it and use it) and back on whenever you like, and the dark is worth it against scavs: they've nothing but the light on their gun, if they have one, and can't see past 20 metres by it. A scav without one is all but blind. Black Division (and Raiders and Rogues standing in for them) come with night vision (on their helmet's mount, or a head-strap set if they've no helmet), down while it's dark. You'll want a flashlight or night vision of your own.

![The generator goes off, the hideout goes dark, and night vision comes on](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/02_lights_out.gif)

**Blasts hurt.** Within 16 metres you're concussed for a while, and within 12 metres with a clear view you're blinded for a few seconds. Within about 4 metres on the charge's side you're wounded too, badly up close (the attackers aren't hurt by their own charges); the door or barricade it's on shields whoever's behind it. Don't stand and watch the door.

![Their charge glows red on the door beside you, then blows](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/06_blown_up.gif)

**Shutting a door won't save you.** If a closed door is the only thing keeping attackers from you, one of them walks up, sets a charge on it and backs off, and it blows 5 seconds later. Whoever's sent to do it is one who can't see any of you, and if one of you comes into sight on his way he drops it and fights. A marker shows him once he's at the door and kneeling to set it. Kill him before the charge is on (on his way, or while he kneels) and there's no breach, for a few seconds until the next one tries; once it's on, it goes off whatever happens to him. A charge only ever goes on by hand: one who can't get to the door gives up and another tries.

![WAVE 3, then THEY'RE BREACHING as one of them sets a charge on a shut door](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/05_wave_3.gif)

**Bring your own armoury.** Whatever is on your real weapon racks is on them in the siege, and your mannequins stand there dressed in their loadouts. Walk up to one to take a piece at a time or the lot with one press. You also get up to 4 spare magazines per gun from the top level of your stash, as long as they fit. Set your racks up in the real hideout before you start. Only what you take is at risk: pick something up and die, and it's gone, but anything left on the racks stays yours. In co-op, it's the host's racks.

![Taking a rifle off the weapon rack, then a mannequin's whole loadout in one press](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/01_gear_up.gif)

**Your hideout fights back.**
- **Spare magazines:** with no room for a magazine on a rack, you're offered a swap for your emptiest one, which drops on the floor.
- **Medstation and Nutrition Unit:** use each one once per break. Medstation levels 1 to 3 heal 40%, 70% or everything over about half the break (8 to 60 seconds; a wave starting cuts it short) and clear pain, tremors and the like, and the Nutrition Unit restores 30, 60 or 100 energy and hydration.
- **Defences:** Hideout Interiors' decor panel has a **Defences** tab. Put them where you like in your hideout and they're there in the siege. A hideout can only have so many of each (the panel shows how many you've got in), so you can't wall the place up solid. Nobody gets over sandbags or a steel barricade, you or the attackers. Attackers go round them where they can; where a wall of them shuts them out, they gather in front of it (fighting you over it if they can see you) and one of them walks up to the piece in the way, sets a charge on it and blows it, as they do a shut door (a marker once he's kneeling at it, the red lamp and a 5 second fuse; kill him before the charge is on and there's no breach), and the way's open for everyone after. Anything solid you put in a doorway, or out by the front door or on the stairs, sits the siege out.

  | | Most | In the siege |
  |---|---|---|
  | Sandbags | 6 | Chest high. They stop bullets, and attackers go round them. |
  | Steel barricade | 3 | Taller than you, with a firing slit at eye height: nothing gets through the plate, but you can see and shoot through the slit (and so can they). Stand between its props, right up against it. Attackers go round it. |
  | Barbed wire | 4 | Stops nothing, but anyone in it can't run, slows to a crawl and gets their legs cut as they push through. Attackers don't go round it, so put it where you want them held up in your sights. It catches you too. |
  | Blast shield | 3 | A plate on castors with a vision slot: it stops bullets, and stood behind it you're spared most of a blast. |
  | Security camera | 4 | On a post. Watched from the monitors and the Security station's console, once the Surveillance area has CCTV. While a wave's on, anyone of theirs a camera sees shows on your screen as a red blip through the walls, with the room they're in. |
  | Security camera (bracket) | 4 | The same camera on a small bracket, with no post: put it wherever you like with Hideout Interiors' arrows and rings (high on a wall, on the ceiling, on a shelf, tilted down at a doorway) and it sees the way you've pointed it. Watched the same way. |
- **Defence points:** each piece you place costs points: a sentry 8, a steel barricade or a shutter 3, a blast shield or a camera 2, anything else 1. You have 12 at Security level 0, 16 at level 1, 22 at level 2 and 28 at level 3, and 6 more with **Extra barricades** from the Security station. What's over your points sits the siege out, and a line on screen says so as it starts. Your sentries get their points first.
- **Blown defences:** between waves, walk up to where one was blown and rebuild it there with building materials you carry (packs of nails, bolts or screws, metal spare parts, insulating tape): one for sandbags or a blast shield, two for a steel barricade or a shutter. Some attackers carry them. Whatever's still blown when the siege ends stays broken in your hideout (a practice never breaks anything), and so does a blown front door or a wall they came through: there's rubble where each one was. A blown defence isn't there, in your hideout or your sieges, and a blown front door's upgrades don't hold, until it's repaired (in Hideout Interiors' decor mode a blown one shows, so you can move it or take it away; moved, it's still blown). Look down at the rubble, or go to the Security station, for **Repair the front door**, **Patch the wall** or **Rebuild your defences**: each is built from your stash like an upgrade, and costs more the more there is to repair. Or repair everything at once from the Surveillance area's screen in the overview (**Repair all**), which lists what's broken and what it takes, as any area's requirements are shown.
- **Second way in:** from wave 2, about half of each wave comes another way. With Hideout Extensions' rooms built, they've dug a tunnel up to the wall of one of them, a room picked at random each invasion (one well away from the front door, where there's a choice): as that wave starts, the wall's blown and they come through it. The hole's ragged and scorched, and through it there's a dug tunnel with a bank of earth across it; they wait round the far side of the bank, out of your sight. You can't go into the tunnel, or past the cultist room's gate where the rest wait: walking in stops you where you were. Anyone you kill in there is brought out to just your side of the way in, to be looted. The tunnel is never dug right alongside another room. Otherwise, if your Emergency Wall still has its door shut with nothing but that door leading past it, they blow it from the far side. In a hideout built out past the wall, where the far side is one of your own rooms, or if you could see them waiting there, nobody comes that way and the whole wave comes by the front door. Either way there's a warning and a short fuse, and there's never more than the one: the front door and this.

  ![THEY'RE COMING THROUGH A WALL: the second way in](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/04_through_the_wall.gif)

**Watch the red lamp.** A charge's lamp blinks and beeps faster as it counts down, and stays on just before it goes off.

**Attackers load up front.** Everyone the whole siege will send is loaded on the loading screen, which makes it about 10 seconds longer, so the game doesn't freeze when a wave arrives. Each wave then comes in during the break and waits out of sight: past the cultist room's gate, and in the tunnel or behind the Emergency Wall for those coming the second way. Leaving by the blown door during a break, or shooting one of them while they wait, starts the wave straight away.

## Losing

If you die in the siege, you lose what you carried, as in any raid, and more: while you were down they went through your stash, your weapon racks and your mannequins and took the most valuable things, wherever they were, money included (but not cases with things in them), they wrecked part of your hideout on the way out, and you come round badly hurt (and hungry and thirsty), so you'll want to heal up before your next raid. (The server can spare the stash, or the hideout's levels: see [Settings](#settings).) In the end-of-raid screens, after your experience and before the one to heal up, **Hideout Overrun** shows what they took (and what it was worth), what they wrecked, the state you came round in and what your Security and Medstation did for you; there's a message with it in your mail too.

![Hideout Overrun: what they took from your stash, what they wrecked, and the state you came round in](https://raw.githubusercontent.com/JRS-Mods/HideoutLastStand/main/screenshots/gifs/07_overrun_report.png)

The better defended the hideout they broke into, the more they take; a better Security station keeps more of it safe.

| Things taken from your stash, racks and mannequins | Security 0 | 1 | 2 | 3 |
|---|---|---|---|---|
| Defences under 25% | 3 | 2 | 2 | 2 |
| Defences 25-49% | 4 | 3 | 3 | 2 |
| Defences 50-74% | 5 | 4 | 4 | 3 |
| Defences 75%+ | 6 | 5 | 5 | 4 |

**Wrecked:** one of these goes down a level, picked at random from those they can: your Security, Vents or Illumination (never below level 1), or your front door's top upgrade. You rebuild it as you built it. Nothing else is touched: these stations hold nothing, make nothing and give no lasting bonus, so all you lose is the level.

| | Medstation 0 | 1 | 2 | 3 |
|---|---|---|---|---|
| Health left | 12% | 20% | 28% | 36% |

## The siege's areas

Two areas of the siege's own, in the bar along the bottom of the hideout screen with the game's: built and upgraded from their icons like any other. Each needs a room of its own: one of your built extension rooms (Hideout Extensions) with no area in it, not a range. The Barracks takes a room split in two by a wall on pillars if there is one (the Annex far room), and Surveillance the largest of the rest. One without a room is locked and out of sight, with no icon on the overview, and a message in the hideout says which areas have none: build another room and come back into the hideout, and it takes the room by itself. None takes more than 20 minutes to build.

| Area | Level | Gives | Needs | Build time |
|---|---|---|---|---|
| Surveillance | 1 | CCTV: the cameras you place work. Steel rolling shutters on the doorways nearest the front door (half of them) | Security 1 | 5 min |
| | 2 | The camera alarm: a camera that sees one of them drops your shutters. Shutters on every other doorway | Security 1 | 10 min |
| | 3 | Night vision cameras | Security 2 | 15 min |
| | 4 | Thermal cameras | Security 3 | 20 min |
| Barracks | 1 | With PIT Fireteams, every teammate you've hired defends the hideout in an invasion | | 10 min |

**Furniture of their own.** Each is a small area like the game's own, standing against the back wall of its room facing into it: the Barracks two bunks, lockers, a table and chairs and footlockers; Surveillance two desks of monitors, a server rack and the shutter panels. The furniture is copies of the hideout's own things and belongs to the area.

**Moving them.** Right-click a siege area's icon on the overview to move it with Hideout Extensions, like the game's own areas: its furniture goes with it, and it's where you put it in the siege too. Each area keeps the room it was first given, so where you've moved it stays put from visit to visit.

**Your teammates live there.** With PIT Fireteams and the Barracks built, the teammates you've recruited are about the hideout when you're in it, in their own clothes and gear (five at most): they walk off to one of your areas or rooms, stand a while looking at it, and go on somewhere else or back to their bunk. A shut door in their way they open as you do, and shut again behind them once they're through (not if you're standing in it). A locked door they go round. They're only to look at.

**With PIT Fireteams installed, the Barracks is already built** in every profile. If you take PIT out later it stays built (it does nothing without PIT).

**Shutters** are fitted for you, one on every doorway, rolled up: in the hideout too, where the switch rolls one up and down to show (it does nothing more there). Roll one down or up at the switch beside it (on your side), or all of them from the Security station's console or the Surveillance room's desk. With the camera alarm built (Surveillance level 2), they come down by themselves when one of your cameras sees one of them, but never on one of you standing in the doorway (`ShuttersDropOnAlarm` on the server turns that off); otherwise they only move when you work them. The shutter just inside the front door drops by itself the moment the door's blown, alarm or not. It takes one breaching charge to bring one down unless the server says more (`ChargesToBlowAShutter`); with more, the ones before the last leave it standing, bent.

Something placed (a camera, a shutter) that isn't built yet sits the siege out, and as the siege starts a line on screen says so.

## Upgrading the front door

At the Security station: your interact key shows the front door's next upgrade (and its repair, once they've blown it), what it costs, what you have of each, and how long it takes. It's built like a hideout upgrade, from your stash.

| Upgrade | Needs | Cost | Build time | In a siege |
|---|---|---|---|---|
| Reinforced front door | Security level 2 | 75,000 roubles, 4 bolts, 2 packs of nails, 1 toolset | 1 h | The first charge doesn't bring it down: another goes on, about 14 seconds later |
| Barred front door | The reinforced door, Security level 3 | 150,000 roubles, 6 bolts, 3 packs of nails, 2 packs of screws, 1 electric drill | 2 h | It takes a third charge |

Steel bars across the inside of the door show how much it's got left. In co-op it's the host's door.

## What it costs and pays

It's a real raid, so **you bring your own gear and lose it if you die**. Anything you leave on the floor stays there when you leave, and attackers will pick up what they find.

**Holding the hideout pays in what they brought.** There's no reward by message: you keep what you loot from the attackers. After the last wave you have ten minutes to strip them, and there are two ways to keep more than you can carry:

- **Your stash box:** walk up to the Stash station and **Open stash**. It's an empty box, 10 by 6 unless you change it (see [Settings](#settings)), and whatever you put in it is in your real stash afterwards. It works between waves too. **It's only kept if the hideout holds:** if you go down but the others hold out, what's in your box is still yours, and if everyone dies the attackers have every box. If your stash is full, what doesn't fit comes by message instead. You can't get at your real stash from the siege: you fight with what you brought and what's on your racks. In co-op every player has a box of their own, and what's in it goes to their own stash.
- **Bags from your racks:** fill a backpack or rig from your gear stands and drop it anywhere in the hideout, then fill the next: what you put in them goes into your stash afterwards, and the bags stay on your stands as they were.
- **Your own gear:** after holding out, anything of your own that you left lying in the hideout (the gear you came in with, laid out on the racks, and whatever you've stuffed in it) goes into your stash too. Lose, and it's lost, as in any raid.

**In co-op it's the hideout of whoever started the defence.** If they die, they pay for it: what they carried, and what's taken, wrecked and done to them (see [Losing](#losing)). A friend who dies helping loses what they carried in, as in any raid, and comes round as badly hurt as the owner would (less with a better Medstation of their own). Their own stash and hideout aren't touched, and the result doesn't count towards their own invasions. The bags from the racks and the gear left lying are only kept for the player whose hideout it is.

**Ask before you take.** What's on the racks and mannequins belongs to someone: the hideout's gear to whoever's hideout it is, and what each player came in with to that player. Look at something of another player's and you get **Ask ... for this** in place of Take. They see who's asking and for what, and press F2 to allow or F3 to decline (see [Settings](#settings)); no answer in 20 seconds and you can ask again. Once its owner is dead, anyone can take it.

## Threat levels

Your defence rating comes from Security, Emergency Wall, Intelligence Center, Shooting Range, Generator and Illumination, with Security counting most.

| Defences | Who comes | Waves | Attackers in all |
|---|---|---|---|
| Under 25% | 2 scavs · 2 scavs, 1 Raider · last wave | 3 | 4 + the last wave |
| 25-49% | 2 scavs, 1 Raider · 1 scav, 1 Raider, 1 PMC · last wave | 3 | 6 + the last wave |
| 50-74% | 2 scavs, 1 Raider · 2 Raiders, 2 PMCs · 2 Smugglers, 1 Rogue · last wave | 4 | 14 |
| 75%+ | 2 scavs, 1 Raider · 2 Raiders, 2 PMCs · 1 PMC, 2 Smugglers · 2 Smugglers, 2 Rogues · last wave | 5 | 19 |

"Attackers in all" counts Black Division as the last wave from 50% up (below that they don't come); a boss's wave is the size the table below gives.

**In co-op the waves are bigger.** Each wave is 50% bigger for every player after the first, counted as the siege starts: two of you face waves one and a half times the size, four of you two and a half times (19 attackers become 48 at the top level). One more attacker comes at a time for each extra player too, up to 10. The server's setting decides (`BiggerWavesPerExtraPlayerPercent`, see [Settings](#settings)); 0 turns it off. The extra attackers aren't known about on the loading screen, so they load as each wave gathers during the break.

Every siege builds the same way: mixed waves that get harder (scavs with a Raider among them, then Raiders and PMCs, then Smugglers and Rogues), and then the last wave. The banner says who's coming the first time they turn up. Smugglers are the game's own (the bots Acid's Bot Placement System calls Smugglers), so they need no other mod.

**The last wave is a roll of the dice.** Each invasion it's one of the bosses with his people, or Black Division, as likely as the **Last wave** sliders say (see [Settings](#settings)). Black Division are stronger than any boss, so they only come once your defences reach 50%; below that it's always a boss, and an easier one with weaker defences. The banner names who's coming:

| Last wave | Who comes | From defences |
|---|---|---|
| Black Division | 4 of them, or 5 at 75%+ | 50% |
| Reshala | Reshala, 2 guards and 3 scavs | Any |
| Killa | Killa, alone | 25% |
| Tagilla | Tagilla, alone | Any |
| Sanitar | Sanitar, 2 guards and 2 scavs | 25% |
| Glukhar | Glukhar, 3 guards and 2 Raiders | 50% |
| Kaban | Kaban, 3 guards and 2 scavs | 50% |
| Kollontay | Kollontay, 3 guards and 2 scavs | 50% |
| The Goons | Knight, Big Pipe and Birdeye | 75% |

Only Black Division cut the power: a boss's wave leaves the lights on.

**Bosses in co-op.** A boss's scavs or Raiders grow with the number of you like any wave, but there's still one boss and the guards he had. He has more health instead, by as much as the waves have grown: one and a half times with two of you, two and a half with four. That's how Killa and Tagilla, who come alone, keep up with a bigger group.

**Black Division** is TacticalToaster's mod (its assault troops and raiders). Without it, Raiders and Rogues come instead. Black Division needs MoreBots (with its patcher in `BepInEx/patchers`), SAIN 4.5, WTT CommonLib and WTT ContentBackport; if any is missing it doesn't load, and you get Raiders.

## The shared hideout

With Fika installed, the **SHARED HIDEOUT** button on the main menu, beside HIDEOUT, goes into a hideout that everyone on the server shares. Without Fika there's nobody to share it with, so the button isn't there; with Fika it's there once the server turns it on (`SharedHideout` in its config.json, off to begin with). Build, upgrade, craft, fuel and decorate in it as in your own; what one player does shows up for the others as it happens. Players in it at the same time see each other walking about and moving things. Your own hideout is put aside while you're in and put back when you leave: pressing HIDEOUT or PLAY at the menu, starting a raid or closing the game all do it, and your own profile is never saved with the shared hideout in it. Your stash, racks, mannequins and skills are yours throughout; what's built in the shared hideout is paid for from your stash.

The first time anyone on the server presses it, it asks how the shared hideout starts. **COPY AND GO IN** starts it as a copy of the hideout picked in the list: yours, or another player's on the server (each shows its stations and levels). **START FROM SCRATCH** starts it as a new Standard edition hideout. A copy has the stations at their levels, the walls and floor, the front door's upgrades, the siege's rooms, and the Hideout Extensions rooms and Hideout Interiors decorations of that hideout. It never copies what's in a station (fuel, filters, graphics cards), crafts, a build that isn't finished or what's in the racks, and the hideout copied stays as it was. Each game sends the server its own decorations and rooms from the main menu, so another player's can be copied while they're not on; if their game hasn't sent them yet (it needs this version, at the menu), only their stations are copied. Once it's started, nobody's asked again. To start over, stop the server and move `hideout.json` out of the server mod's `shared` folder.

It's invaded on its own schedule (not yours): inside it, the alert at the top is the shared hideout's, and **Start the defence** defends it. Others join through Fika as for any co-op siege. If it falls, one of its stations is knocked down a level, and everyone who defended it loses as many things as their own defeat would take (going by the shared hideout's Security), picked at random from among the most valuable in their stash, weapon racks and mannequins; if it holds, everyone is paid as usual. Practice and endless are of your own hideout, not offered inside. The shared hideout is kept in the server mod's `shared` folder.

## Other mods

What you need is in the table at the top ([What you need](#what-you-need)). In more detail:

- **SAIN:** attackers run on SAIN if it's installed. SAIN's bots hold cover while they can't see you, so the siege takes over an attacker that hasn't seen any of you for a few seconds and walks it toward the nearest of you, blowing doors on the way; once one of them has noticed you, SAIN fights. Smugglers fight with SAIN too: SAIN doesn't give them its fighting by itself, so the siege has it do so. This uses BigBrain, which SAIN needs anyway.
- **Bot mods with gear of their own:** a type whose bots come without weapons (its gear comes from a mod that isn't installed) is noticed on the loading screen, and others are sent in its place.
- **ORBIT:** ORBIT's bot brain stays out of the siege, because the hideout has none of the zones it plans routes across. Your other raids aren't affected.
- **Fika:** the host runs the siege, and everyone sees the host's hideout, the cinematic and the wave counter. A Fika headless can host it too: start the defence from the alert, then pick the headless. It's your hideout they attack, with your racks, and the result is yours. Everyone has their own stash box.
- **Tushonka Territories:** its faction spawns and kill counter stay out of the siege, which has its own attackers and isn't one of its territories. Your other raids aren't affected.
- **HollywoodFX and HollywoodGraphics:** both run in the siege as in any raid: impacts, muzzle effects, blood, explosions and the bloom. The hideout's camera has no bloom effect of its own, so the siege gives it one for them.
- **Hideout Extensions:** the rooms you've built are in the siege, with their doors and lamps, and your areas stand where you moved them. Attackers can follow you into the rooms, and you wake up wherever your Rest Space is. Needs Hideout Extensions 2.0.0 or later.
- **Hideout Interiors:** the things you've moved, given to other areas or hidden are as you left them, and your decorations are there too, and so are your Defences. Required: 2.0.0 or later.

In co-op, everyone gets the host's rooms, layout and decorations, as long as they have the same mods installed.

## Settings

Press F12 (BepInEx Configuration Manager) and look under "Tushonka: Hideout Last Stand". The ones most people want are shown straight away; tick **Advanced settings** at the top of the panel for the rest.

| Setting | Default | What it does |
|---|---|---|
| Opening cinematic | On | Plays the security camera and the wake-up. Space skips it. |
| Announcements | On | The big messages across the screen: when they sabotage something (the power, the generator, the ventilation, the Intelligence Center), and HIDEOUT HELD with the time to loot. The wave counter and timers stay either way. |
| Volume | 0.8 | The siren and stingers. |
| Leave key | F8 | Leave early after winning. |
| Wave countdown / Kill counter / Hostiles left / Breach markers | On / Off / Off / On | What the HUD shows: how long until the next wave, how many they've lost, how many of the wave are left (on the tablet too), and where they're getting in. |
| Camera blips / Camera blip beep | On | A red blip on your screen, through the walls, wherever a camera sees one of them, with the room's name; and a beep when one's picked up. |
| Stolen gun marker | On | Marks the attacker carrying a gun they took from you before. |
| Radio check key | Left Ctrl+T | With a security radio on you in a raid: a radio check. |
| Performance: Preset | Balanced | Balanced, Fast or Off: how much the siege skips drawing what you can't see. |

**Advanced:**

| Setting | Default | What it does |
|---|---|---|
| Last wave: Black Division (%) and one per boss | Black Division 20, each boss 10 | The chance each is the last wave. They always add up to 100: move one and the others make room (or take up what it gave back), keeping their sizes next to each other. Someone who can't come yet at your defence level leaves his share to those who can. 0 is never. If everyone who could come is at 0, it's an even pick among them. The host's setting counts. |
| Allow key / Decline key | F2 / F3 | In co-op, your answer when another player asks to take your gear. |
| Camera mode key / Camera preview key | F5 / F6 | Normal, night vision and thermal while watching your cameras; the live picture while placing one. |
| Performance (each setting) | as the preset | The preset's parts one by one: lights casting shadows, small things' shadows and distance, bodies, detail, props and reflections. |
| Invade my hideout now | Off | Turn on at the menu to get the alert straight away. |

### On the server

How the siege plays, and how often invasions happen, is set on the server, in `SPT_Runtime\user\mods\HideoutSiege.Server\config.json`, which is created the first time the server runs. It counts for every siege on the server, whoever hosts it (a Fika headless included), and for every player's hideout. Restart the server after changing anything here.

| Setting | Default | What it does |
|---|---|---|
| Difficulty | Normal | Easy, Normal, Hard or Hardcore: how big the waves are, how well they shoot, and how much they take if they win. |
| Frequency | (empty) | How often hideouts are invaded: Casual (6 to 12 hours), Normal (3 to 8), Hardcore (1 to 3), or empty to go by the hours below. |
| MinHoursBetween / MaxHoursBetween | 3 / 8 | Real hours between invasions, held or lost: each gap is a random time between the two. |
| InvadedOnFirstRun | true | A profile's first check starts invaded. |
| SecondsToPrepare | 60 | From waking up to the door blowing (10 to 300). |
| PreparationTimeVaries | false | On, the time to prepare is anywhere from half of it to all of it (never under 15 seconds). |
| SecondsBetweenWaves | 180 | Time to heal, reload and loot between waves (0 to 600). |
| SecondsToLootAfterWinning | 600 | You leave when this runs out (10 to 900). |
| AttackersAtOnce | 5 | How many are in at once (1 to 20). The rest wait their turn. |
| BiggerWavesPerExtraPlayerPercent | 50 | In co-op, how much bigger each wave is for every player after the first (0 to 200). 0 turns it off. |
| SiegeEvents / Objectives / SmarterAttackers / Reinforcements | true | Each turns that part of the siege off. |
| TeammatesHoldPosts | true | PIT Fireteams teammates hold posts by the front door instead of following. |
| ChargesToBlowAShutter / BreachingChargesAWave | 1 / 4 | How hard shutters are to get through (1 to 5), and how many charges each wave brings (1 to 20). |
| SecondsForAShutterToRoll | 2 | How long a shutter takes to roll up or down (0.5 to 8). |
| ShuttersDropOnAlarm | true | With the camera alarm built, every shutter that's up drops when a camera sees one of them. |
| SharedHideout | false | With Fika, the Shared Hideout (its SHARED HIDEOUT button on the main menu). Off, nobody on the server can go in, whatever their game says. |
| PracticeSieges / EndlessSieges | true / true | The sieges players start themselves from the menu: Practice and Endless. Off, its button is gone from everyone's menu and the server refuses it. |
| DowngradeStationsOnDefeat | true | Losing a siege knocks a station (or the front door's upgrade) down a level. Off, nothing is. Your own hideout's and the shared one's. |
| StealFromStashOnDefeat | true | Losing a siege costs things from the stash, weapon racks and mannequins. Off, they're left alone. A hideout nobody defends goes by `UndefendedSharePercent` instead. |
| StashBoxColumns / StashBoxRows | 10 / 6 | The size of each player's stash box in the siege: how much they can put away. |

**Items they never take.** Beside `config.json` is `blacklist.json`, made when the server starts with the Lega Medal and every case, wallet and organiser (THICC, Medicine, Money, SICC and the rest, by their parent) in it. List item template ids in it, or a parent (base class) id to cover every item of that kind:

```json
"Items": [ "5c0e874186f7745dc7616606", "5448e54d4bdc2dcc718b4568" ]
```

Nothing listed is taken when you lose a siege, from a hideout nobody defended, or by the thief; a gun or armour with something listed fitted to it is left whole. Changes count from the next time anything's taken, with no restart needed, and the server's log says if an entry isn't an item id.

## The security radio

Make one at Surveillance or the Intelligence Center (a printed circuit board, a bundle of wires and a rechargeable battery, 30 minutes); Mechanic also sends one with his first message about Surveillance. Keep it on you, in your special slot or anywhere else.

Out on a raid, it calls out as the next invasion draws near (60, 30, 10 and 5 minutes before), and **Left Ctrl+T** (the **Radio check key** in F12) asks base for a radio check: when they're due, who leads them if you've learned that, and any intel on what they're bringing. What base says shows as a line of text near the bottom of the screen, with a beep or static. If they come while you're out, you hear the break-in over the radio before the signal's lost. What they took is waiting for you when you get back.

## Translations

The mod speaks the language the game's set to, where it has that language, and English otherwise. No translations ship yet.

To add one, copy `en.json` to a file named for the language as the game names it (`ru`, `ge`, `fr`, `es`, `es-mx`, `pl`, `cz`, `sk`, `hu`, `it`, `po`, `tu`, `ro`, `ch`, `jp`, `kr`) and translate the right-hand side of each line. There are two files:

- `BepInEx\plugins\HideoutSiege\locales\en.json`: what you see in the game.
- `SPT_Runtime\user\mods\HideoutSiege.Server\locales\en.json`: messages, and the names of what you build.

Keep the `{0}`, `{1}` where something's put in, in whatever order the language wants. Leave a line out and it's said in English. The game picks up a change to its file within a second or so, so you can translate with it running and see each line in place; the server's file is read when the server starts. An `en.json` you edit there rewords the English.

[TRANSLATING.md](TRANSLATING.md) has the rest: the tools that start a translation and keep it up to date as the mod gains lines, what's still left to do, and how to send one in.

## What isn't copied

- Items on display (weapon stands, Place of Fame, mannequins) aren't shown, because the game removes that inventory from a raid.
- Production in progress isn't shown running.

## Installing

Extract the zip into your SPT folder, or build from source. That needs the .NET 10 SDK, Python (for the settings and translation checks) and an SPT 5 install. The game's, BepInEx's and SPT's assemblies come from the SP-Tushonka NuGet feed (`nuget.config`); only Fika's and BigBrain's are taken from the SPT folder. `HideoutLastStand.csproj` builds every part at once (the plugin and the server mod side by side, then the Fika link and the AI layer where Fika and BigBrain are installed) and packs `HideoutLastStand-<version>.zip` in this folder, laid out as it goes into the SPT folder:

```powershell
dotnet build HideoutLastStand.csproj                        # builds and packs
dotnet build HideoutLastStand.csproj -p:SPTPath="D:\SPT"    # against another SPT install
dotnet build HideoutLastStand.csproj -p:Install=true        # and installs it there
```

Restart the SPT server after installing or updating. To remove it, first get rid of any security radios, sentries and stash boxes you have (sell, discard or hand them over): SPT won't load a profile with items from a mod that's gone. Then delete `BepInEx\plugins\HideoutSiege` and `SPT_Runtime\user\mods\HideoutSiege.Server`.

`dev\` holds the automated test driver. It isn't part of the mod and isn't packed.
