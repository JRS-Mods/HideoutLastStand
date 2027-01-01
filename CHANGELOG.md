# Changelog

What changed in each version of Tushonka: Hideout Last Stand, newest first. How everything works now is in the [README](README.md).

## 3.0.0 (24 December 2026)

Needs SPT 5.0, with Hideout Interiors 2.0.0 and Hideout Extensions 2.0.0 or later (their SPT 5 versions), and Fika 3.0 for co-op. Update the server mod as well as the plugin. In co-op, update the plugin on the host (a Fika headless included) as well as on each player's game.

### Changed

- **For SPT 5.0.** It no longer runs on SPT 4.1. Blasts no longer throw chunks of debris: SPT 5's game doesn't have what they were made with.
- **How the siege plays is set on the server.** Difficulty, the time to prepare (and whether it varies), the break between waves, the time to loot after winning, attackers at once, bigger waves in co-op, siege events, objectives, smarter attackers, reinforcements, teammates holding posts, the shutter and charge settings, and the Shared Hideout button are no longer in F12: they're in the server mod's `config.json` (see the README's Settings). They count for every siege on the server, whoever hosts it (a Fika headless used to go by its own settings file), and every game asks as the raid starts. What you'd set in F12 before isn't carried over.
- **Invasion frequency is the server's.** Players can no longer choose their own in F12: every hideout goes by `Frequency` and the hours in `config.json`. `PlayersSetFrequency` is gone, and so are the hours players had chosen.
- **No quick return after a defeat.** `HoursAfterDefeat` is gone: after a defeat, as after a win, the next invasion comes a random time between `MinHoursBetween` and `MaxHoursBetween`.
- **The Shared Hideout is the server's to switch on.** `SharedHideout` in `config.json` (off to begin with) puts its button on everyone's menu, and with it off the server lets nobody in, whatever their game says.
- **Losing can be made to cost less.** Two more in `config.json`: `DowngradeStationsOnDefeat` (a station or the front door's upgrade knocked down a level) and `StealFromStashOnDefeat` (things taken from the stash, racks and mannequins), both on to begin with. Off, the Hideout Overrun screen and the message say that's been spared. They count for your own hideout's defeat and the shared hideout's.
- **Built with `HideoutLastStand.csproj`**, which replaces `build.ps1`: `dotnet build HideoutLastStand.csproj` builds every part at once and packs the zip in the SPT folder's layout (`-p:SPTPath=...` for another SPT install, `-p:Install=true` to install it there).
- **Practice and Endless can be switched off.** `PracticeSieges` and `EndlessSieges` in `config.json` (both on to begin with). Off, its button is gone from everyone's menu, and the server refuses it from a game that hasn't heard yet.
- **Items they never take.** `blacklist.json`, beside the server mod's `config.json` (made when the server starts, with the Lega Medal and every case, wallet and organiser in it), lists items by template id, or by parent id for every item of a kind. Nothing listed is taken when you lose a siege, from a hideout nobody defended, or by the thief, and a gun or armour with something listed on it is left whole. It's read again whenever it changes.
- **They take money now.** On a defeat, from a hideout nobody defended or by the thief, a stack of roubles, dollars or euros is taken like anything else, by what it's worth. List money's parent (`543be5dd4bdc2deb348b4569`) in `blacklist.json` to keep it safe as before.
- **What stays in F12:** the opening cinematic, announcements, volume, your keys, the HUD, the tablet, performance, the last wave sliders, and Invade my hideout now.
- **New defaults:** 60 seconds to prepare (it no longer varies), three minutes between waves, ten minutes to loot after winning, 5 attackers at once, one charge to blow a shutter, no kill counter, no hostiles left count, and no Shared Hideout button. The keys are F8 to leave after winning, F2 to allow and F3 to decline. Only new settings files get these: ones you already have keep what's in them.
- **Hostiles left can be shown or hidden.** **Hostiles left** in F12 (HUD) shows the count of attackers still standing during a wave, on the HUD and on the tablet. Off (the default), the HUD shows only which wave it is. It's your own setting, whoever hosts.
- **Fika's notice says it's a siege.** Other players were told you'd "started a raid on Suburbs" (the siege's map). Now it's "*name* started a defense of their Hideout", with the name of whoever asked for it when a headless hosts.

### Fixed

- **Loading a raid could freeze the game for good.** That's SPT 5's own doing, as it unloads assets, and the more mods you have the likelier it is: in testing it happened on every raid load. The mod works around it until SPT fixes it, for every raid, not only sieges.
- **A siege ignored your field of view.** The camera went to 50 as the raid loaded, whatever you'd set (FOV Fix's wider range included), and stayed there: the hideout's own cameras were giving it theirs. They're kept off yours for the siege now.
- **The opening cinematic took about five seconds to come on** after the loading screen: the screen stayed black while your gear, the first wave and the charge got ready. The camera comes on at once now, held on the stairwell while they get ready behind it, and pushes in as the breacher sets off.
- **Some bosses' AI kept throwing errors once it saw you, and stalled:** Kaban's guards, Glukhar, and Kollontay and his guards. A boss and his guards come in one by one with the wave, and the game only sets up what their AI asks about the boss for a boss spawned with his group. Kaban's guards are given him now (and he comes in before them), Glukhar fights as any attacker does, and Kollontay and his guards keep fighting.
- **In co-op, the gun you started the siege holding couldn't be used all raid** (#14). Drawing it again, the host refused it ("is currently being modified"), and aiming or firing it threw errors. Your gear was being moved while the host's copy of you was still drawing that gun. Your game now waits for the draw to finish, here and on the host, before it puts the gun away and moves anything. And the host lets go of any item of a player's that it still thinks is being changed 20 seconds on, so nothing stays stuck like that.
- **Endless on a Fika headless stopped after a set number of waves.** The headless never knew which siege you'd started: it ran your endless (or practice) as the invasion's waves. It now gets it from the server with your hideout. And in an endless it hosts, your leave key in a break ends the siege for everyone, with the waves held counted towards your best, as the host's would.
- **With Fika's revive on, a downed player couldn't be revived in a siege.** Looking at them gave no "Revive": the siege's own prompts cleared the game's answer before deciding they had nothing to say about a downed player, and Fika's answer went with it. Only what the siege answers for is touched now.
- **Leaving with Fika's extract key and the siege's leave key on the same key** (Fika's is F8) asked the raid to end twice when you were downed or dead, and the second went wrong partway. The second is skipped now.
- **The server mod's `config.json` wasn't there to change until a game had asked the server about a siege.** It's written as the server starts now, with every setting, and the server's log says where.
- **A siege couldn't be joined from Fika's online players list.** Fika offers to join only a raid on a map you could pick yourself, and the siege's is kept off the map list, so there was no join button. A headless's siege included. There is now, for as long as Fika lets anyone join a raid: until whoever started it presses Start.

## 2.0.0 (24 December 2026)

Same requirements as 1.0.3. Only the plugin has changed.

### Fixed

- **Locked in place with "Can't go there" during a defence.** Stepping just past the edge of the floor the siege had mapped (by the generator or the gym's way in, for some) sent you back to a spot that was itself past the edge, every frame, so you couldn't move and had to close the game. You're sent back to the last place that was checked and found good now, and further back each time if that doesn't hold. If the same spot keeps turning you back, it's trusted for a few metres around, so you're never stuck. The log says what was wrong with the floor there, to help put it right.
- **PIT Fireteams teammates threw errors looking for cover** in parts of the hideout with no cover points of their own. Those parts now start their search from the nearest cover point.
- **Gas was thrown where a defender had died.** Attackers throw gas at someone holed up out of their sight. If that player died, the spot still counted as somewhere to gas. It no longer does, as with flashbangs.

## 1.0.3 (13 December 2026)

Same requirements as 1.0.2. Update the server mod as well as the plugin.

### Changed

- **Repair everything from the Surveillance area.** With something broken, Surveillance's screen in the overview has **Repair all**: everything a siege broke in one go, costing what the separate repairs would together. What it takes shows as any area's requirements do (what you have of each, and the item's menu to look for it on the flea market), and it's handed over and timed like any upgrade. The area's description says what's broken. The Security station offers it too, when more than one kind of thing is broken. Each repair is still offered on its own at the Security station and where it was broken. A repair under way shows at Surveillance with its time left, and only one runs at a time, so nothing's paid for twice.
- **Silence until the cinematic's over.** Nothing is heard from the raid's loading screen until the opening camera and the wake-up are done, the camera's static included. The alarm's going as the sound comes back.

### Fixed

- **Attackers waiting on the stairs clicked and fiddled with their guns until they came in.** Their gun lights were turned off while they waited, and SAIN turned them straight back on, twice a second. They stay off now.
- **A break between waves could be skipped altogether.** Going out of the front door during a break brings the next wave early. If you were already out when the break began (gone up the stairs after the last of the wave), the next wave came at once. It only counts once you've been back in now.
- **The sound could come back before the opening camera** when placing the first wave took longer than usual.

## 1.0.2 (13 December 2026)

Same requirements as 1.0.1. Update the server mod as well as the plugin.

### Changed

- **Smoke and gas only come with the ventilation event.** Attackers throw smoke, and CS gas in a gas siege, only while the Vents are cut. A siege that doesn't cut them brings neither, and restoring the Vents stops both. Attackers no longer carry smoke grenades of their own the rest of the time.
- **The smoke comes in from the stairs.** With the ventilation cut, those waiting at the top of the stairs throw smoke from where they are. Once they're in, they lay it deeper and deeper along the way to you as each cloud builds.
- **The sentry can't be taken over by hand.** It's automated: there's no Operate on it in a siege any more. You still load it in the hideout as before.
- **The sentry's fire can be seen.** Each round leaves a bright tracer and a flash at the barrel, and the gun kicks as it fires.
- **The Medstation heals over time between waves**, about half the time left in the break (8 to 60 seconds), with a "Patching up" countdown on screen. It now also clears pain, tremors, concussion and the rest, which it left before. A wave starting cuts it short.
- **Tagilla breaks doors and shutters with his hammer.** Two swings and they're down: he doesn't need a charge.
- **The attackers' tunnel is longer** (up to 14 m, as there's room) with a second earth bank, and those waiting in it wait at the far end. They could be shot from the hole as soon as its wall was down.
- **The cultist room off the stairs is out of bounds**, like the area past its gate, where the attackers wait.
- **Attackers carry their kit in a practice too** (meds and flashbangs, and smoke or gas with the ventilation event). A practice still risks nothing of yours.
- **No message on screen as you wake up from the couch.** The block of white text (your gear on the racks, your sentries' rounds, what's not rebuilt) is gone.

### Fixed

- **Attackers you killed where they wait couldn't be looted.** In the tunnel, past the cultist gate or in the cultist room, where players can't go. Once a body settles there, it's laid on the floor just your side of the way in, and so is anything left lying loose there.
- **Attackers stood in doorways for minutes.** Mostly in Hideout Extensions' rooms, on the way in from the tunnel: the doorway wasn't blocked as far as the attackers' walking went, so nothing ever moved them on. One jammed out of your sight is walked on a step at a time now. If it's a shut door he's against, someone's sent to blow it.
- **The charge on the front door sometimes never went on.** The man setting it, or the ones waiting on the stairs, kept walking back down against the door from outside, gun poking through it. SAIN went on steering them while the siege was holding them still. Those waiting now stay where they're put.
- **Attackers sent to blow a shutter stood there fighting instead.** They saw you through the shutter and took it for a clear line. Shooting a shutter down with no charges left could also stall at nothing done, which took three minutes in one report. Both are fixed: they set the charge or shoot it through.
- **An attacker could jam in Hideout Extensions' wide openings** on his way to a breach and be sent again and again. He's walked on along his way.
- **An attacker that couldn't be killed.** A hit on him threw an error in the game's own code, so he took a whole sentry's rounds and stayed up, and the wave couldn't end. One whose hit fails like that is now killed.
- **Bad frame drops while the sentry fired.** A dead man's dropped gun, still smoking from its last shot, threw an error every frame it was drawn (thousands in one siege). Those are now skipped.
- **The sentry floated above the floor**, fired with no tracer or flash, and could vanish from sight: the setting that stops drawing bodies and dropped things out of sight took it for a dropped gun. It stands on the floor and is always drawn now.
- **Bodies were drawn in pieces, or a dead teammate's gun hung in the air with no body under it**, with **Bodies out of sight not drawn** on. Bodies themselves are always drawn now; only what's dropped is hidden out of sight.
- **Without PIT Fireteams (or with its client but not its server mod), the server's log filled with "Unhandled" errors**, one every few seconds in the hideout. The siege only asks PIT about your teammates when PIT is there to answer.
- **Attackers sent to breach gave up on the way** after a set 15 seconds, however far they had to walk. The time now depends on the length of the walk.

## 1.0.1 (12 December 2026)

### Added

- **Invasion frequency in F12.** Choose how often your own hideout's invaded: the server's setting, Casual (6 to 12 hours), Normal (3 to 8), Hardcore (1 to 3), or Custom hours of your own. A change counts at once: an invasion due later than the new longest gap comes sooner. A server can turn it off (`PlayersSetFrequency` in config.json), and the shared hideout always goes by the server's.

### Fixed

- **A door upgrade or repair could take a whole stack of a building material.** With a mod that stacks them, a cost of 3 bolts took the whole stack of 25. Only what it costs is taken now. (Building the siege's areas had the same problem: Hideout Extensions 1.5.1 fixes that for every area.)

- **PIT Fireteams teammates went out to kill the man with the charge before the breach.** PIT starts your teammates where the raid starts you, which could be out on the stairs among the attackers waiting there. Until the front door goes, a teammate on the stairs side of it is put back inside at his post.
- **Leaving a siege before the breach left its wave on screen, and the next siege's racks half out of reach.** The siege carried on for a moment after you'd gone: it blew the door, set the wave going and sealed the hideout up again, so the wave and its countdown stayed over the hideout's screens, and the next siege thought it was already sealed (the stations' boxes stayed in front of the racks). It stops the moment you leave now.
- **Rebuilding a blown defence between waves did nothing.** Your building material flashed in your bag and stayed there, and nothing was rebuilt. It's used up now and the defence comes back.
- **A blown shutter's rebuild said "sandbags".** It names what was blown (a shutter, a blast shield, a steel barricade or sandbags), and a shutter takes two building materials, as a steel barricade does.
- **A sentry could vanish from your sieges.** Your defences are paid for in defence points, and the sentry was counted last: sandbags and barricades took the points first and the sentry was what sat out, without a word. The points for the sentries you've placed come first now. Anything placed near something blown in an earlier siege also sat out until your defences were rebuilt; now only the thing that was blown does. Whatever sits a siege out for either reason is said on screen as it starts.
- **A repair that finished while you were in the hideout didn't seem to have happened.** Its rubble stayed where it was, and the repair was offered again for its full cost, until you'd left the hideout and come back. What it mended is mended as soon as it's done now.
- **Blown defences still stood in the hideout**, though they sat your sieges out until they were rebuilt. They're gone from the hideout too now, leaving their rubble and their repair, and come back when they're rebuilt. A blown shutter also came back in the next siege as if nothing had happened: it's left out now, like the rest. A blown defence moved in decor mode is still the one that was blown.
- **Where to repair what a siege broke wasn't easy to find.** As well as at the Security station, looking down at the rubble where something was blown gives you its repair there (in a doorway, the door there offers it too). The rubble itself was often missing: it was put down as you came into the hideout, before its floor was there to put it on, and in Hideout Extensions' rooms it never found the floor at all.
- **A sentry could stand with nothing to fire.** With more than one sentry case in your stash, it took the first, even an empty one, while a loaded one sat unused. Loaded cases are used first now.
- **Leaving a practice before the breach gave an "Overrun" report.** Nothing happened, so there's no report now.
- **A report left up on the main menu stayed over the next raid**, with the cursor the raid's, so NEXT couldn't be clicked. It closes when a raid starts (a defeat's screen comes back at the next menu).
- **A defeat screen left for the main menu showed faintly behind it, and NEXT couldn't be clicked.** The fix above took the hideout (which the game runs the whole time it's loaded) for a raid starting, and closed the screen as soon as it was drawn, every frame.
- **Every break between waves ended at once.** In a break their scout looks down the stairs, and through a blown front door you can see him: shooting him (or a teammate shooting him, or one of those waiting up the stairs) started the next wave straight away. Shooting the scout only means they come in blind now, and your teammates keep to their posts rather than going up the stairs after the ones waiting.
- **Attackers appeared on the stairs in front of you.** Those sent mid-wave (the two who slip in ahead of one) appeared at the foot of the stairs, in sight through the blown front door. They come from out of sight now, as the rest do.
- **PIT Fireteams teammates rubber-banded and stood at doors.** What stops anyone being moved through a wall took an open door's leaf for one, and refused a teammate's every step round it.
- **A practice cost your PIT Fireteams teammates their kit.** One killed in a practice lost what he carried, as in a raid, and came to the next siege with no gun. A practice risks nothing of theirs now either.
- **Teammates hired while you were in the hideout didn't come to the Barracks** until you'd left and come back (and in the shared hideout not even then). They come as you hire them.
- **The shared hideout's generator could show no fuel**, coming into it from your own hideout: it kept your own hideout's (empty) generator, though the shared one's fuel was still there.
- **The sentry's Load said its case wasn't in your stash** in the shared hideout. Your stash is looked through for it as well.
- **The threat board could show a siege late.** It's asked again each time it's opened.
- **Guns being loaded were loud over the deploying countdown.** The game's sound is off from the siege's loading screen until the camera comes on.

## 1.0.0 (6 December 2026)

The big one: a shared hideout for everyone on a Fika server, rooms of the siege's own, cameras and shutters, sentries, objectives, events, smarter attackers, PIT Fireteams teammates who defend with you, practice and endless sieges, and a lot of fixes. Everything since 0.3.1:

**What you need now.** SPT 4.1, **Hideout Interiors 1.2.0** and **Hideout Extensions 1.5.0** (both required, both released alongside this one: update them first). Optional: **Fika** 2.4+ (co-op, and the Shared Hideout), **PIT Fireteams** 1.1+ (teammates who defend with you), **SAIN** 4.5 with BigBrain, **COMET** 1.3, **CS Gas** 2.0 (gas sieges), Black Division. Works alongside K9 Companion, Extra Lives, WTT Armory, ORBIT, Bot Placement System, Waypoints, Vagabond and Tushonka Territories. The full list is in the README.

### New

- **Translations.** The mod speaks the game's language where it has a file for it. [TRANSLATING.md](TRANSLATING.md) shows how to make one: `tools/locales/translate.py` starts a language (and brings it up to date as the mod gains lines), `tools/locales/check.py` says what's left, and the game reads a saved file again within a second, so a translator sees each line in place without restarting. No translations ship yet.
- **The Shared Hideout.** A **SHARED HIDEOUT** button on the main menu beside HIDEOUT: a hideout every player on the server shares, with everything the hideout does (build, upgrade, craft, fuel, decorate). What one of you does is there for the rest, who are told ("<name> changed the hideout: <area>"). You see each other walking about in it, name over their head. Hideout Interiors' decorations, Hideout Extensions' moved areas and your rooms are the shared hideout's while you're in it, and live like the rest: one player at a time decorates, moves areas or edits the floor plan (the others are told "<name> is building or moving areas"), and what they've done shows in everyone else's game as soon as it's saved, without loading the hideout again. The generator's switch and a build's "ready to finish" are the same in every game. Your own hideout, racks, stash and skills aren't touched: they're put aside when you go in and put back when you leave (HIDEOUT or PLAY at the menu, a raid, or closing the game), and your profile is never saved with the shared hideout in it. The shared hideout is invaded too, on its own schedule: whoever's in it sees the alert, defends it, and others join as they would any co-op siege. If it falls, a station is knocked down a level, and everyone who defended it loses as many things as a defeat of their own would take (by the shared hideout's Security), picked at random from among the most valuable in their stash, weapon racks and mannequins; each sees what they lost on Hideout Overrun and by message. The fall itself isn't tried in the game yet.
- **Starting the shared hideout from a hideout you've built.** The first time anyone on the server presses SHARED HIDEOUT, it asks how the shared hideout starts: as a copy of your hideout, of another player's (pick them from the list, which shows each hideout's stations and levels), or from scratch. A copy has the stations at their levels, the walls and floor, the front door's upgrades, the siege's rooms, Hideout Extensions' rooms and Hideout Interiors' decorations, with the sentries' placers. It doesn't copy fuel, filters, graphics cards, crafts, a build that isn't finished or what's in the racks, and the hideout you copy isn't changed. Each game sends the server its own layouts from the main menu, so another player's decorations can be copied while they're not on; if theirs haven't been sent, only the stations are. Once it's started, nobody's asked again (to start over, stop the server and move `shared\hideout.json` out of the server mod's folder). Not tried in the game yet.
- **The security radio.** Made at Surveillance or the Intelligence Center (a printed circuit board, a bundle of wires and a rechargeable battery, 30 minutes), and Mechanic sends one with his first message about Surveillance. Out on a raid with it on you, it calls out as the next invasion draws near (60, 30, 10 and 5 minutes before), and **Left Ctrl+T** asks base for a radio check: when they're due, who leads them, any intel. Base answers in a line of text near the bottom of the screen. If they come while you're out, you hear the break-in before the signal's lost. It can't be bought or sold on the flea market.
- **Rooms for the siege (with Hideout Extensions).** Two areas of the siege's own, each in one of your extension rooms: **Surveillance** (four levels: CCTV and shutters on the doorways nearest the front door, then the camera alarm and shutters on every other doorway, then night vision, then thermal), where the cameras are watched from its desks; and the **Barracks**, where all your PIT Fireteams teammates muster to defend the hideout. Without Hideout Extensions, Surveillance stands in the Library's spot and the Barracks stays locked.
- **The siege's areas take a room as soon as one's built.** Surveillance and the Barracks each need an empty extension room. One waiting for a room goes into a new one as soon as it's built (yours, or another player's in the shared hideout), not the next time you come into the hideout. Once it's in, other areas can't be moved into its room. A room that another area has been moved into no longer counts as empty.
- **Teammates get about the hideout.** Your PIT Fireteams teammates no longer stand about in front of the Barracks: they walk to your areas and rooms, stand a while, and go back to their bunks, opening the doors in their way and shutting them behind them.
- **Shutters in the hideout.** The shutters Surveillance fits are on the doorways in the hideout as well as in a siege, and their switches work there.
- **Cameras anywhere.** A security camera on a small bracket, with no post, in the Defences tab: put it wherever you like with Hideout Interiors' arrows and rings (a wall, the ceiling, a shelf, tilted however you like) and it sees the way you've pointed it, on the monitors like the others.
- **The mounted gun is gone.** It's no longer in the Defences tab, and there's no gun in a siege.
- **Night vision and thermal cameras.** Surveillance levels 3 and 4. F5 steps your cameras' picture through normal, night vision and thermal while you watch them.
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
- **After-action report.** After every siege, held or lost: how it went, waves held, how long, attackers killed (by you, and by your teammates), shots you fired, damage you took, how often they got in, and the doors and defences they blew. After a win it's a screen of its own in the end-of-raid screens; after a defeat it's added to Hideout Overrun.
- **What they break stays broken.** The front door they blew, a wall they came through and every defence they blew up stay that way after the siege, scorched and strewn with rubble in your hideout, until you repair them. Until then the front door's upgrades don't hold and a blown-up defence isn't in the next siege. Repair the front door at the front door, and walls and defences at the Security station: built like the door's upgrades, from your stash, with a short wait.
- **Security unlocks.** At the Security station, things to build for the siege, each needing a Security level (the siege's own, not changes to the game's levels): **Intrusion alarm** (level 1: an alarm and a marker when they come through the front door, the Emergency Wall or an inner door), **Reinforced locks** (level 1: inner doors take two charges), **Extra barricades** (level 1: 6 more defence points), **Sentry overhaul** (level 2: your sentries reach out to 32 metres and settle on a target twice as fast) and **Advanced breach detection** (level 3: each wave's way in announced in the break, and a marker the moment one of them heads off to blow something). Also **Emergency power** (level 3): see below. CCTV and the shutters come with Surveillance.
- **Defence points.** Your Defences now come out of a budget: 12 points with Security unbuilt, 16 at level 1, 22 at 2 and 28 at 3 (plus Extra barricades). Sandbags and barbed wire cost 1, a steel barricade 3. What's over sits the siege out. The Security station's prompt shows your points; each kind still has its own most as well.
- **PIT Fireteams.** Your AI teammates defend the hideout with you: the attackers fight them and they fight the attackers. None of the attackers can be recruited or turn out to be a friendly encounter. The siege is still lost once every player is down, whoever's left of your team. Their kills are counted for the team.
- **Vagabond.** You can only defend your hideout when you're at it (from your hideout's extract): out on the map, **Start the Defense** says you're away from home, and Practice and Endless aren't offered. Let them in with Decline, or go raiding and they help themselves while you're out, as if the countdown had run out during the raid. The siege isn't one of Vagabond's maps: it doesn't move you, Vagabond's raid start and end leave it alone, and the siege stays open when Vagabond shuts every map but yours.
- **Siege events.** One or two each invasion, each in a wave of its own: **smoke** from the damaged ventilation floods the whole hideout from the Vents, room by room (nobody sees more than 4 metres in it, them included) until someone uses the Vents to restore it, or it thins after two minutes; a **power surge** trips the breaker, putting the lights out until someone resets it at the generator; **silent infiltration**: as a break ends, two of them get in ahead of the wave with no charge, no banner and no warning, and only the Intrusion alarm will tell you (the rest follow 15 seconds later, or sooner if you get one of the two); or the **tunnel wall caves in** with no charge and no warning. **Siege events** in F12 turns them off.
- **Smarter attackers.** Raiders and better throw a **flashbang** in through what they've just blown (look away: facing it blinds you for a few seconds). With a second way in, the front door's lot **wait for the others' charge** and come at you from both sides together. In a break, a **scout** looks down from the top of the stairs and goes back (held there like the rest waiting: shoot him and the wave starts): if he gets back, more of the next wave come the way you've fewer defences guarding (two thirds of it); kill him and they come in blind. From the third wave a **saboteur** may go for the generator: there a few seconds, and the breaker's tripped. When a wave's down to its last few, sometimes they **fall back** up the stairs and come again 12 seconds later with more. **Smarter attackers** in F12 turns all of this off.
- **Real flashbangs and smoke.** The attackers carry flashbangs (most scavs, everyone above them) and half of those above scavs a smoke. Through a breach, one of them near it throws his own flashbang in, the game's, and those near it rush in while you're blind; if any of you can see the way in, another throws smoke just inside it to come in behind. Holed up somewhere none of them can see you for a few seconds, with one of them coming who has a flashbang, it's thrown in after you, then they come in: a few a wave, more as the waves go on. With nobody able to throw one, Raiders and better still set off the old bang at a breach. Not tried in the game yet.
- **No more firing at walls.** Covering fire is aimed at the doorway or corner they can actually see on the way to you, and only if that's near you; nobody fires into the wall in front of them. Anyone firing at a door to shoot it down, or giving covering fire, stops and fights you as soon as one of you is in sight (your head counts, not just your chest) or you shoot at him. Not tried in the game yet.
- **Gas from PMCs and Black Division only.** In a gas siege only PMCs (USEC and BEAR) and Black Division bring gas, one or two each, and gas masks to come through it; scavs, Raiders, Rogues and Smugglers have no masks and keep out of it. Not tried in the game yet.
- **Meds on scavs.** Every scav brings one or two meds on top of his own (bandages and painkillers mostly, now and then an AI-2, an Esmarch, a splint, an IFAK or a CAT), in his pockets or rig. Not tried in the game yet.
- **Faster sieges: drawing less where it can't be seen.** Measured at 2560x1440, a siege was 47 to 83 fps standing about the hideout and 50 to 55 in a wave, and almost all of each frame was the game drawing the hideout: 7,000 to 9,300 batches, 6,000 to 7,700 shadow casters (the mod itself took 0.1 ms a frame, the AI 0.3). Most of that is lights' shadows: when a saboteur cut the power the same siege ran at 100 to 109 fps. Bodies add about 160 batches each, so it got slower wave by wave. Now, in a siege, in each game for itself: only the 4 lights nearest you cast shadows, those whose light is in view first (the rest still light the hideout; an attacker's torch is kept to the same rule); things under a metre across cast no shadow; small things far from you aren't drawn (a cup past 15 m, a box past 25); bodies and what's dropped cast no shadow, and what you can't see and aren't near isn't drawn; the hideout's moving props don't move their parts while nobody can see them; a reflection the game would draw every frame is drawn once a break. The monitors, the camera view and the stills still show everything. Measured the same way afterwards: 77 to 94 fps at the same spots (each switched off and on in turn: 41 to 71 off), and 73 fps across the waves against 45 (1% lows 50 against 31). That was the lights, the small things and the bodies; the props, the reflections, what's dropped and the torches came after and haven't been measured yet. Each is a setting in a new **Performance** section of F12, with presets: **Balanced** (as measured), **Fast** (2 lights' shadows, small things stop sooner, less detail far off, for a slower machine) and **Off**. The hideout is looked over again only while preparing or in a break, a little each frame, never as a fight starts. It all goes back as it was when the siege ends or a setting's turned off.
- **Nothing to search on what you put on.** In a siege, a rig, backpack or armoured rig you put on (one off a body, say) is searched already: everything in it shows at once. Not tried in the game yet.
- **What they take comes back.** The guns among what they take from you (a defeat, a Decline, being out, or the thief) go with them, and in a later siege one of the attackers comes with one of them slung on his back, "YOUR ..." over his head while he's in sight. Kill him and it's on his body to take back.
- **Objectives.** Shown top left, each paid in roubles by message if you hold, more the tougher the siege: **keep the generator running** (Black Division's cut or a saboteur fails it), **keep them out of the Intelligence Center** (one may come to wreck it), **stop the thief** (one goes for your stash, grabs something and runs for the front door; out of it, and the most valuable thing in your stash is gone, win or lose), **take a prisoner** (badly hurt, one sometimes gives up and kneels: stand by him two seconds; leave him a minute and he fights again) and **get your stolen gun back**. **Objectives** in F12 turns them off.
- **Intel on the next attack.** Each invasion's roll is now made when it's scheduled. Hold the Intelligence Center or take a prisoner, and the menu tells you who leads the next attack.
- **Threat board.** Under the countdown on the main menu: when the next attack comes, how hard it'll be, who leads it if you know, and your last ten sieges (how they went, waves, kills, how often they got in, who led them, what you managed).
- **Suppressing fire.** Once a wave of Raiders or better is in, a couple of those who can't see you hold by the front door and fire at where you are for a few seconds while the rest come on. (Needs SAIN, or anything with BigBrain.)
- **Rebuild between waves.** Where one of your sandbags or steel barricades was blown, use the spot in a break to put it back: one building material for sandbags, two for steel (a pack of nails, bolts, screws, metal spare parts or insulating tape, from your pockets or bag). About a third of the attackers carry one. A rebuilt defence isn't left broken after the siege.
- **New defences** in Hideout Interiors' Defences tab: a **blast shield** (2 points: stops bullets, has a vision slot, and close behind it a blast does a quarter of its harm; they go round it or blow it), and, once Surveillance has CCTV, **security cameras** (2 points). Placed without the build, they sit the siege out.
- **The Security station's console.** In the siege, the Security station lets you watch the cameras (left and right to switch, move to stop), roll every shutter down or up, and choose what the emergency battery runs. Cameras and shutters need power. A blast near a camera puts it out, and saboteurs go for them too.
- **Emergency power.** With its unlock, once the generator's off (switched off, tripped, sabotaged or cut by Black Division), a battery runs two systems of your choice for 5 minutes: the lights, the cameras or the shutters (lights and cameras to start with).
- **Watching from the cameras when you're down.** In co-op, if you go down while the others hold on, you watch through your cameras for as long as the game keeps you in the raid.
- **Hide the wave countdown.** F12, HUD, **Wave countdown** off: you see a wave's coming, not when.
- **The Barracks comes with PIT Fireteams.** With PIT installed, every profile has the Barracks built, and your teammates now start a siege in the room the Barracks is in (they never got there before).
- **Area icons** in the game's own style and size: a camera for Surveillance, bunks for the Barracks.
- **The Barracks takes a room split by a wall on pillars** if there is one.
- **Move the siege's areas with Hideout Extensions.** Right-click a siege area's icon to move it like the game's own, furniture and all; it stands where you put it in the siege too, and keeps its room from visit to visit.
- **Your PIT teammates in the Barracks.** In the hideout, the teammates you've recruited wander about in front of the Barracks in their own clothes and gear (five at most), built with the game's own character model.
- **The areas have furniture.** Each is a small area like the game's own against the back wall of its room: the Barracks bunks, lockers, a table and footlockers; Surveillance desks of monitors, a server rack and the shutter panels. The Surveillance desk is its console in a siege.
- **When an area has no room.** Without Hideout Extensions, or without enough empty extension rooms, a message in the hideout says which areas have none, and their descriptions say so too.
- **Quicker builds.** No level of the siege's areas takes more than 20 minutes: Surveillance 5, 10, 15 and 20 minutes, the Barracks 10. Builds already running finish within 20 minutes.
- **New rolling shutters.** A new model that winds up into its box and rolls down slat by slat, in about 2 seconds (**Seconds for a shutter to roll** in F12), with its own sound, sized to each doorway. The switch is on your side of it. Surveillance's desk has a console like the Security station's. They drop on an alarm only with the camera alarm built. It takes two charges to blow one (**Charges to blow a shutter**): the first bends it and the one who set it goes back for another; it counts as lost only when it goes.

- **They bring so many breaching charges a wave.** Four, unless you change **Breaching charges a wave** in F12: the front door takes one, its shutter two, and that leaves one for a door you shut inside. Out of charges, with a shutter, a defence or a shut door in their way, two of them stand off and shoot it down (about 30 seconds of fire, carried on by whoever's sent next if they're stopped). "THEY'RE SHOOTING THROUGH YOUR SHUTTER" says so, and a notice tells you when they've used their last.
- **A shutter behind the front door.** With Surveillance built, a shutter sits just inside the front door and drops the moment the door's blown, power permitting, camera alarm or not. It takes two more charges.
- **The automated sentry fires 7.62x54R, from a box you load at the gun.** Its case takes one PK 100-round box or PKTM 250-round belt (Prapor and the flea sell both), loaded with any 7.62x54R, and it fires the box's rounds from the top. Look at a placed sentry in the hideout and press **Load the sentry**, or click it on the overview: the inventory opens with your stash on the right and the sentry's case on the left. Rounds it fires come out of the box. It still looks like the NSV. 12.7x108 rounds left in a case from before stay there until you take them out, and aren't fired.
- **Mechanic explains Surveillance.** When Surveillance is built, Mechanic writes to say what it gives you and where it's worked from, since none of it's carried: cameras and monitors are in Hideout Interiors' Defences tab, and the shutters are fitted for you, worked at their switches, a monitor or the Security station. The first message comes with a security radio for your special slot, unless you already have one. Level 2 brings a second message, about the camera alarm and the rest of the shutters. A hideout that already has Surveillance gets them the next time it's opened.
- **Make security radios at Surveillance or the Intelligence Center**: a circuit board, a bundle of wires and a rechargeable battery, 30 minutes. Traders no longer take an order for one.
- **Watch your cameras in the hideout.** The three monitors on Surveillance's desks show your cameras once Surveillance is built (before, they only showed the game's own picture), in the hideout and in a siege. Use one, or a monitor you've placed, to watch them full screen in the hideout too, and to try each way of seeing Surveillance has given them (night vision at level 3, thermal at 4; the key's shown at the bottom with the others).
- **Set each screen to one camera.** At any monitor, "This screen: next camera" steps it through your cameras one at a time, and "every camera in turn" puts it back. Each screen keeps its camera, in the hideout and in your sieges.
- **The hideout's own cameras are hooked up.** The Security station's seven cameras (level 3), and the shooting range's at its level 2, show on your monitors and in the camera view with the ones you've placed, and count as your cameras in a siege (power, blasts and saboteurs alike).
- **See what a camera sees while you place it.** In Hideout Interiors' decor mode, a camera you've picked up or selected shows its live picture at the top left, to aim it by. F6 hides it (Camera preview key in F12).
- **Shutters have a switch on both sides** of every doorway but the front door's, so you can shut yourself into a room, or let yourself out, from either side.
- **A shutter and its door work together.** Bring a shutter down with its door open and the door swings shut first, then the shutter rolls down. With the shutter down, its door doesn't offer to open: it says the shutter's down and offers to roll it up.
- **Teammates at home look like they're at home.** In the hideout your PIT Fireteams teammates have their guns put away and stand with their hands down, looking about now and then, instead of holding a gun up wherever they go. They walk with the game's walking animation, feet on the floor (no more sliding), turn to face where they're going, wait for you or another teammate in their way instead of walking through, and give a slow door time to open. Not tried in the game yet.
- **Teammates defend in a siege.** With nobody to fight, your PIT Fireteams teammates take posts a few metres back from the front door, spread across the room and in sight of it, instead of following you about (once the tunnel's dug, the last of three or more watches its wall). As soon as one sees an enemy or is shot at he fights as before, and when it's quiet he goes back to his post. They open shut doors in their way (not one with its shutter down). While they hold posts PIT's orders to them don't do anything: turn off "Teammates hold posts" (F12, Siege) to have them follow you as in a raid. Not tried in the game yet.

- **Camera blips.** Watching a monitor in the middle of a fight is no use, so your cameras show you: while a wave's on, anyone of theirs a working camera sees is a red blip on your screen, through the walls, with the room they're in under it (WEST HALL, BY THE WORKBENCH, "x2" for two). Off the screen, the blip waits at the edge on their side. A short beep when a camera picks one up. **Camera blips** and **Camera blip beep** in F12. Tried in the game.
- **The camera alarm.** With Surveillance level 2, a camera that sees one of them drops every shutter that's up (not on one of you in its doorway). **Shutters drop on an alarm** in F12 (advanced) turns it off.
- **Practice and Endless in either hideout.** Pressing Practice or Endless now asks which hideout, Personal or Shared, then START. In the shared hideout you stay in it for the run and leave after; nothing of the shared hideout's is damaged, no sentry rounds are used, Practice brings everyone's rack kit (and puts it all back), and Endless only yours.
- **A trace log for bug reports.** `BepInEx\HideoutSiege.trace.log` (the one before is kept as `.trace.prev.log`): everything the mod and the mods it works with log, every warning and error with where it came from, hitches over 100 ms with what was slow, and a status line every 30 seconds. Send it with a report.

### Changed

- **Hideout Extensions is required now**, like Hideout Interiors: the siege's rooms, the tunnel and the shared hideout's live layouts all need it. The game won't load this mod without Hideout Extensions 1.5.0 and Hideout Interiors 1.2.0, which have what the shared hideout uses.
- **The README says which mods make sieges harder** (SAIN, COMET, CS Gas, Black Division), and lists COMET on its own: it isn't part of CS Gas.
- **Only the banners that matter.** The big messages across the screen are now only for sabotage (the power cut or surging, the battery flat, the generator, the ventilation, the Intelligence Center) and HIDEOUT HELD, which now says how long you've got to loot ("HIDEOUT HELD: 1:00 TO LOOT"). The rest (wave titles, breaches, shutters, the thief, a prisoner) are said by the counter, the markers, the objectives and the blips.
- **A tidier F12 panel.** The settings most people want are shown straight away; the rest are behind **Advanced settings** at the top of the panel. New: Camera blips, Camera blip beep, Stolen gun marker and Shutters drop on an alarm. Your settings are kept.
- **A new look for the main menu card**: one rounded card with your record, a row for each hideout with its countdown, DEFEND and DECLINE, and Practice, Endless and the Threat Board along the foot.
- **The main menu shows both hideouts.** A line for the shared hideout (if there is one) and one for yours, each with the time to its next invasion, or DEFEND (and DECLINE, for yours) when it's being invaded: either defence starts from the menu without going into that hideout first. Practice, Endless and the Threat Board are always under them. No more LATER on the invasion alert.
- **Less text in a siege.** The counter at the top says how many are left, and the kills show in the breaks. A practice is marked just PRACTICE. The objectives have no title, and one that's met or failed fades out after a few seconds. A breach marker names what's coming in for 3 seconds, then shows only how far away it is.
- **The shared hideout has nothing at the top of the screen.** The panel saying who's in and its Leave button are gone: the menu's own HIDEOUT or PLAY takes you back to your own hideout, as it did before. There's no "Load changes" button either: the others' changes show as they happen, and the few that can't (mannequin poses, or one that went wrong showing) load the next time you're at the menu or before you edit what they touched. Its messages show at the top left.
- **The shared hideout is lighter on the server and the game.** The server no longer looks through every member's inventory twice a second for the racks and stands; it looks only after something's been moved (or someone goes in or out, or a raid ends), and then in one pass. With everyone standing still, each game asks for the others' positions 3 times a second instead of 10 (10 again as soon as anyone moves or carries something). The game no longer searches the whole hideout every second for its racks, and the other players' models aren't animated while they're off screen. Not tried in the game yet.

### Fixed

- **The opening cinematic's charge was thrown at the door** from 2 metres away: a hitch counted as the door being in his way. He walks right up to it now (half a metre, in the game).
- **After the camera, one of them waited right by the door with his laser showing.** Those waiting on the stairs stand 7 metres or more back after the cinematic, with their lights and lasers off until they come in.
- **A friend request you couldn't accept or decline** (PIT Fireteams' recruit offer, with Fika): Fika's check of the request threw an error, which stopped PIT's answer. Accept and decline work again.
- **Attackers turned up on the far side of a door you'd shut.** One that couldn't reach you was moved, out of your sight, to somewhere that could, and that could be past your shut door. It never moves anyone round a shut door now, so they have to blow it (or shoot it down).
- **Leaving a siege before they broke in cost you everything.** The game counts Leave as dying, so the gear laid out on your racks was lost without your touching it, and the server took it as the hideout falling: your most valuable things taken from your stash, a station wrecked, and you hurt. Until the front door first goes, Leave is a way out now: you keep what's on you, your own gear and your stash box go back to your stash, the racks keep what's on them, nothing's taken, and the invasion's still to come. After the breach, leaving is losing, as before.
- **You woke up without your gear and it looked as if it had gone.** As getting ready starts, a notice says your guns are on the weapon racks and your armour, rig, bag and helmet on the gear stand, and that leaving before they break in costs nothing.
- **You could get stuck at a mannequin and not move again.** What you look at to take its loadout was a solid box, made a few seconds in when the mannequins were dressed, so anyone standing there was shut inside it. It's only something to look at now, like the front door's builds.
- **Attackers stuck on the stairs all came in at once, and some went through the wall.** Each one going nowhere on the stairs was moved to the same spot outside the front door in the same moment, and two in one place shove each other apart. One is moved at a time now, a second apart, each to floor by the door that nobody's standing on.
- **Reshala's guards could fall out of the map**, and a wave with an attacker nobody could reach never ended, so the defence couldn't be won. Any attacker that drops through the floor, or stands on nothing for a few seconds, is put back on the hideout's floor; one that can't be is taken out, so the wave can always finish.
- **Extra Lives gave you no lives in a siege.** It sets your lives as a raid starts, except in the hideout, which it knows by the hideout's scene, and a siege is played in that scene. A siege counts as a raid to it now: you start with your lives, and going down is its downed and revive as in any raid.
- **A theft could be spent on the rounds inside a gun** it was taking anyway, and the report listed both. What's inside something already taken is skipped.
- **A door upgrade could be paid with a stack worth far less than it claimed.** Money now counts for what the stack holds.
- An error in any of the mod's every-frame parts is logged now (once). Before, it went unseen. And each part now runs on its own, the screen's drawing too: one that fails no longer stops every part after it (they all ran in one go, so an error in one part, every frame, left all the parts after it doing nothing).
- A door upgrade paid with the same thing twice in one go failed on the server; the second is ignored now.
- A wrecked hideout after a lost siege used a random number generator that isn't safe to share; it uses the shared one now.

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
