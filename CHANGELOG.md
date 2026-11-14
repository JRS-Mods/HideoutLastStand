# Changelog

What changed in each version of Tushonka: Hideout Last Stand, newest first. How everything works now is in the [README](README.md).

## 1.0.0 (not released yet)

### New

- **Decline.** The invasion alert has a third choice: let them in. Nobody defends the hideout, so nobody's hurt and nothing's wrecked, but they take a share of what your stash, weapon racks and mannequins are worth, the most valuable things first: 20% with Security unbuilt, and a quarter less for each Security level (5% at level 3). Something worth more than their whole share is left where it is. Press it twice: the first time it asks if you're sure. **Hideout Raided** shows what they took, and there's a message in your mail.
- **Out on a raid when they come.** If the countdown to the next invasion runs out while you're in a raid (PMC or scav), there's nobody home: when you get back they've taken the same share as a Decline. `RaidedWhileAway` in the server's `config.json` turns this off, and `UndefendedSharePercent` sets the share.
- **Difficulty.** F12, **Difficulty**: Easy, Normal, Hard or Hardcore. Easy's waves are 30% smaller and steadier shots, and they take one thing fewer if they win; Hard's are 30% bigger and better shots, and they take one more; Hardcore's are 60% bigger, their best, and they take two more. Bosses and their guards are as they always are. The host's setting counts.
- **How often they come, as presets.** `Frequency` in the server's `config.json`: `Casual` (6 to 12 hours), `Normal` (3 to 8) or `Hardcore` (1 to 3). Left empty, it goes by `MinHoursBetween` and `MaxHoursBetween` as before.
- **The time to prepare varies.** Some invasions catch you less ready: anywhere from half of **Seconds to prepare** to all of it, never under 15 seconds. **Preparation time varies** in F12 turns it off.
- **Reinforcements.** From the second wave, now and then more of them turn up once a wave's half down: a quarter of it again, of the toughest kind in it, by the front door. "REINFORCEMENTS" says so. **Reinforcements** in F12 turns them off.
- **Kill counter.** Under the wave counter: how many they've lost, and in co-op how many of those were yours.
- **Breach markers.** Where they're getting in (the front door, the wall, the Emergency Wall, a door or one of your defences they're blowing, reinforcements) is marked on screen for 10 seconds with how far it is, or at the edge of the screen pointing to it.
- **Practice.** Under the countdown on the main menu: a siege whenever you like, with nothing at risk. Win or lose, you come out with exactly what you went in with and your health as it was, insurance isn't touched, and it's no win or loss. What you put in the stash box isn't kept either.
- **Endless.** Next to Practice: wave after wave, each bigger than the last, with the boss or Black Division again every fourth, until you go down or press F10 in a break to leave. What you carry is at risk as in any raid, but nothing's taken from your stash if you fall, it doesn't count towards your invasions, and the stash boxes are kept if you leave standing. Your best is on the button.
- **After-action report.** After every siege, held or lost: how it went, waves held, how long, attackers killed (by you, and by the mounted gun), shots you fired, damage you took, how often they got in, and the doors and defences they blew. After a win it's a screen of its own in the end-of-raid screens; after a defeat it's added to Hideout Overrun.
- **What they break stays broken.** The front door they blew, a wall they came through and every defence they blew up stay that way after the siege, scorched and strewn with rubble in your hideout, until you repair them. Until then the front door's upgrades don't hold and a blown-up defence isn't in the next siege. Repair the front door at the front door, and walls and defences at the Security station: built like the door's upgrades, from your stash, with a short wait.
- **Security unlocks.** At the Security station, things to build for the siege, each needing a Security level (the siege's own, not changes to the game's levels): **Intrusion alarm** (level 1: an alarm and a marker when they come through the front door, the Emergency Wall or an inner door), **Reinforced locks** (level 1: inner doors take two charges), **Extra barricades** (level 1: 6 more defence points), **Mounted gun overhaul** (level 2: 60 rounds a wave, out to 32 metres, settling twice as fast) and **Advanced breach detection** (level 3: each wave's way in announced in the break, and a marker the moment one of them heads off to blow something). Also **CCTV** (level 2), **Motion sensors** (level 2, after the alarm), **Security shutters** (level 3) and **Emergency power** (level 3): see below.
- **Defence points.** Your Defences now come out of a budget: 12 points with Security unbuilt, 16 at level 1, 22 at 2 and 28 at 3 (plus Extra barricades). Sandbags and barbed wire cost 1, a steel barricade 3, the mounted gun 8 (it's counted first). What's over sits the siege out. The Security station's prompt shows your points; each kind still has its own most as well.
- **PIT Fireteams.** Your AI teammates defend the hideout with you: the attackers fight them and they fight the attackers. None of the attackers can be recruited or turn out to be a friendly encounter. The siege is still lost once every player is down, whoever's left of your team. Their kills are counted for the team.
- **Vagabond.** You can only defend your hideout when you're at it (from your hideout's extract): out on the map, **Start the Defense** says you're away from home, and Practice and Endless aren't offered. Let them in with Decline, or go raiding and they help themselves while you're out, as if the countdown had run out during the raid. The siege isn't one of Vagabond's maps: it doesn't move you, Vagabond's raid start and end leave it alone, and the siege stays open when Vagabond shuts every map but yours.
- **Siege events.** One or two each invasion, each in a wave of its own: **smoke** from the damaged ventilation fills the area round the Vents (nobody sees more than 5 metres in it, them included) until someone uses the Vents to restore it, or it thins after two minutes; a **power surge** trips the breaker, putting the lights and the mounted gun out until someone resets it at the generator; **silent infiltration**: two of them get in during a break with no charge, no banner and no warning, and only the Intrusion alarm will tell you; or the **tunnel wall caves in** with no charge and no warning. **Siege events** in F12 turns them off.
- **Smarter attackers.** Raiders and better throw a **flashbang** in through what they've just blown (look away: facing it blinds you for a few seconds). With a second way in, the front door's lot **wait for the others' charge** and come at you from both sides together. In a break, a **scout** slips in, looks round and goes back: if he gets back, more of the next wave come the way you've fewer defences guarding (two thirds of it); kill him and they come in blind. From the third wave a **saboteur** may go for the generator: there a few seconds, and the breaker's tripped. When a wave's down to its last few, sometimes they **fall back** up the stairs and come again 12 seconds later with more. **Smarter attackers** in F12 turns all of this off.
- **What they take comes back.** The guns among what they take from you (a defeat, a Decline, being out, or the thief) go with them, and in a later siege one of the attackers comes with one of them slung on his back, "YOUR ..." over his head while he's in sight. Kill him and it's on his body to take back.
- **Objectives.** Shown top left, each paid in roubles by message if you hold, more the tougher the siege: **keep the generator running** (Black Division's cut or a saboteur fails it), **keep them out of the Intelligence Center** (one may come to wreck it), **stop the thief** (one goes for your stash, grabs something and runs for the front door; out of it, and the most valuable thing in your stash is gone, win or lose), **take a prisoner** (badly hurt, one sometimes gives up and kneels: stand by him two seconds; leave him a minute and he fights again) and **get your stolen gun back**. **Objectives** in F12 turns them off.
- **Intel on the next attack.** Each invasion's roll is now made when it's scheduled. Hold the Intelligence Center or take a prisoner, and the menu tells you who leads the next attack.
- **Threat board.** Under the countdown on the main menu: when the next attack comes, how hard it'll be, who leads it if you know, and your last ten sieges (how they went, waves, kills, how often they got in, who led them, what you managed).
- **Suppressing fire.** Once a wave of Raiders or better is in, a couple of those who can't see you hold by the front door and fire at where you are for a few seconds while the rest come on. (Needs SAIN, or anything with BigBrain.)
- **Rebuild between waves.** Where one of your sandbags or steel barricades was blown, use the spot in a break to put it back: one building material for sandbags, two for steel (a pack of nails, bolts, screws, metal spare parts or insulating tape, from your pockets or bag). About a third of the attackers carry one. A rebuilt defence isn't left broken after the siege.
- **New defences** in Hideout Interiors' Defences tab: a **blast shield** (2 points: stops bullets, has a vision slot, and close behind it a blast does a quarter of its harm; they go round it or blow it), and, once their Security unlocks are built, **security cameras** (2 points), **motion sensors** (1 point: a marker and a beep when one of them moves within 6 metres) and **security shutters** (3 points: put one in a doorway; rolled down, nothing gets through and they have to blow it, rolled up it's out of the way; use the switch on its side). Placed without the unlock, they sit the siege out.
- **The Security station's console.** In the siege, the Security station lets you watch the cameras (left and right to switch, move to stop), roll every shutter down or up, and choose what the emergency battery runs. Cameras and shutters need power. A blast near a camera puts it out, and saboteurs go for them too.
- **Emergency power.** With its unlock, once the generator's off (switched off, tripped, sabotaged or cut by Black Division), a battery runs two systems of your choice for 5 minutes: the lights, the cameras, the shutters or the mounted gun (lights and the gun to start with).
- **Watching from the cameras when you're down.** In co-op, if you go down while the others hold on, you watch through your cameras for as long as the game keeps you in the raid.
- **Hide the wave countdown.** F12, HUD, **Wave countdown** off: you see a wave's coming, not when.

## 0.3.1 (14 November 2026)

### Fixed

- **Smugglers standing still.** With SAIN installed, a Smuggler would walk in, look at you and do nothing. SAIN takes the game's own fighting away from them and never gave them its own, so they had neither. The siege now has SAIN give them its fighting, as it does for Raiders. Once you've been in a siege, the same goes for the game's Bloodhounds in your other raids until you restart the game.
- **Gun pictures taking about 3 seconds when looting a body.** In the siege, a gun's picture in a loot panel was blank for about 3 seconds every time, and attackers and their guns were drawn with their roughest textures. The game keeps textures within a budget sized for a raid's map, and the hideout's own textures, which are always loaded in full, had used all of it. The siege now adds what the hideout holds to that budget, so pictures come up at once and textures are as sharp as in any raid. It uses more video memory in the siege (about 450 MB more in testing), and goes back to the game's own figure when you leave.
- **Attackers walking back and forth at the front door.** An attacker who had a clear line to you but hadn't noticed you was left to himself, wandered back out of sight, was sent in again, and so on: Killa could spend a whole wave doing it, and bosses, their guards and scavs all did it at times. They keep coming now until they've actually noticed you.

## 0.3.0 (13 November 2026)

### Changed

- **The waves before the last are mixed, and get harder.** Every siege used to be scavs for two waves, then Black Division for the rest. Now the first wave is scavs (with a Raider among them from 25% defences), then Raiders and PMCs, then Smugglers and Rogues at 50% and up. How many attackers there are in those waves hasn't changed.
- **The last wave is a boss or Black Division.** Each invasion rolls for it by the new **Last wave** settings. Black Division now only come as that last wave, and only once your defences reach 50%: below that it's always a boss.

### New

- **Bosses.** Reshala comes with guards and scavs, Glukhar with guards and Raiders, Killa and Tagilla alone; Sanitar, Kaban, Kollontay and the Goons can come too, the tougher ones only against better defences. The banner names him.
- **A slider for Black Division and each boss.** Under Last wave in the F12 settings: each one's chance of being the last wave. They always add up to 100, so pushing one up brings the others down, keeping their sizes next to each other. 0 and he never comes.
- **Bosses have more health in co-op.** There's only ever one boss, so where a wave would be bigger for more players, he has that much more health instead.

### Fixed

- **Attackers appearing inside the hideout.** With no tunnel to come through, some of each wave waited behind the Emergency Wall's door. In a hideout built out past that wall, the far side of the door is one of your own rooms, so they stood in the middle of your hideout. They only come that way now while the door is shut, nothing else leads round to the far side, and none of you can see where they'd wait. Otherwise the whole wave comes by the front door.
- **No tunnel in a hideout with a built shooting range.** The range's turnstile cut the range, and Hideout Extensions' range extension beyond it, off from the rest of the hideout, so attackers were never given a tunnel there. In a siege the turnstile no longer stops anyone, you included.
- **Attackers running on the spot by the cultist gate.** Some of a wave could stand on one spot with a way to you and never take it, and were only moved once nobody was looking at the front door, which could be minutes. One that has a way to you and hasn't moved for 5 seconds is now walked along it a pace at a time until he's going.
- **Attackers' voices between waves.** The ones waiting furthest up the stairs past the cultist gate could still be heard talking, and so could any voice started another way (by another mod's bots, or sent from another player's game). All of them are silent until the wave starts now.
- **No countdown to the next invasion on starting the game.** It only appeared once you'd been to another screen and come back to the main menu.

## 0.2.0 (13 November 2026)

### Changed

- **A stash box replaces your stash in the siege.** The Stash station no longer opens your real stash. It opens an empty box, 10 by 6, and what you put in it goes to your real stash afterwards (by message if the stash is full). You fight with what you brought and what's on your racks and mannequins. The box's size is `StashBoxColumns` and `StashBoxRows` in the server mod's `config.json`.
- **Stash boxes are only kept if the hideout holds.** If you go down but the others hold out, what's in your box is still yours. If everyone dies, the attackers have every box. Before, what you'd put away was kept even on a defeat.
- **On a defeat they search your weapon racks and mannequins as well as your stash.** They take the most valuable things wherever they are. How many they take hasn't changed (2 to 6, by threat level and Security), and money and cases with things in them are still left alone.
- **HollywoodFX and HollywoodGraphics now run in the siege** as in any raid: impacts, muzzle effects, blood, explosions and the bloom. In 0.1.3 they were kept out of the siege to stop the black screen.
- **Attackers aren't hurt by their own breaching charges.**

### New

- **Every player has their own stash box in co-op.** Same station, same **Open stash**, and each player's box goes to their own stash. Before, only the host could use the stash.
- **In co-op, the hideout belongs to whoever started the defence.** If they die they lose what they carried, and get the theft, the wrecked station and the injuries. A friend who dies helping loses what they carried and comes round badly hurt, but their own stash and hideout aren't touched, and the result doesn't count towards their own invasions. Before, a friend who died was robbed and had their own hideout wrecked too.
- **Ask before you take.** In co-op, the hideout's gear on the racks and mannequins belongs to its owner, and the gear each player came in with belongs to that player. Looking at another player's gear offers **Ask ... for this** in place of Take. They see who's asking and for what, and press F7 to allow or F8 to decline (both can be changed in the F12 settings). With no answer in 20 seconds you can ask again, and once the owner is dead anyone can take it.
- **Bigger waves in co-op.** Each wave is 50% bigger for every player after the first, and one more attacker comes at a time for each extra player, up to 10. The host's **Bigger waves per extra player (%)** setting decides; 0 turns it off.
- **Breaching blasts look the part.** A jet of dust, bits of the door or wall bouncing across the floor, sparks, and smoke that hangs in the doorway.
- **The tunnel looks dug.** Lumpy earth walls, timber frames, fallen stones and a bare bulb, with rubble thrown into the room when the wall goes.
- **The charge on the door ticks.** You can hear its timer from close by, through the door.

### Fixed

- **You could hear attackers before the wave.** The ones waiting past the cultist gate or in the tunnel are now silent until they come in.
- **Sounds during the security camera.** The game is silent while the camera's picture is up, so you no longer hear your own gear being put on the racks or feet on the stairs.
- **Cutting the power put out your own flashlight.** Lights on guns and helmets aren't on the hideout's power.
- **Being turned back at the foot of the stairs.** "You can't go that way" only applies round the cultist gate and the tunnel now.
- **Falling out of the hideout.** If you end up outside it (through a blown wall, or round the back of a room), you're put back where you last stood.

### Not tested yet

- A Fika headless hosting with the new stash boxes and the ask-before-taking prompt.
- The on-screen prompt and its keys: the answers were tested through the code, not by pressing them.

## 0.1.3 (12 November 2026)

### Fixed

- **Black screen with HollywoodFX.** The siege showed only the security camera's green overlay and then a black screen, the wave timer broke and the pause menu glitched. HollywoodGraphics' camera effects were kept out of the siege.

### New

- **A Fika headless can host the siege.** It defends the hideout of the player who asked for it, not its own empty one: your stations and defence rating, your walls, floor and ceiling, Hideout Extensions' rooms, Hideout Interiors' things, and your racks. Start it from the **Start the Defense** alert, then choose the headless.

## 0.1.2 (12 November 2026)

### Fixed

- **The siege wouldn't start with Tushonka Territories** ("Specified argument was out of the range of valid values"). Territories' faction spawns and kill counter now stay out of the siege. This also stops the next raid logging "Tried to start raid for kill counter with a raid already started!"

## 0.1.1 (12 November 2026)

### New

- **Your stash is in the siege.** The Stash station opened your real stash, to take things out of and put loot into. (Replaced by the stash box in 0.2.0.)
- **Defend from day one.** Without a weapon rack you keep your guns on you; without a gear stand you keep your armour, rig, backpack and helmet on.
- **Option to hide announcements.** F12, Siege, **Announcements** turns off the big messages like THEY'RE BREACHING. The wave counter and timers stay.

### Fixed

- **Attackers standing still, running around, or stuck in the tunnel wall.** With SAIN installed, attackers walking in on the siege's orders could freeze in place.
- **ORBIT taking over attackers** and sending them off in odd directions.
- **Attackers walking off toward doors.** The siege deals with doors itself.
- **Spawn camping.** New attackers appear out of sight past the cultist room's gate instead of on the stairs, and no longer spawn inside each other.
- **Black Division fighting scavs** left over from an earlier wave.
- **The siege wouldn't start with Lots of Loot Redux** ("The given key 'suburbs' was not present").
- **No attackers with APBS** ("Map 'Suburbs' not found"). APBS treats the siege like Factory.
- **Items lost after a server restart.** Gear taken from your racks could vanish in a later siege.
- **Rack gear came out found in raid.** Things taken from your racks keep their original found-in-raid status.

## 0.1.0 (11 November 2026)

First release. Your hideout gets attacked: an alert appears on the menus, you click **Start the Defense**, and you load into a raid set in your own hideout, with your stations at their real levels. Get your guns off the racks and your gear off the mannequins, then hold out as they blow the door and come through in waves: scavs first, then Black Division from wave 3. They cut the power, they come through walls, and if you go down they raid your stash and wreck part of your hideout.
