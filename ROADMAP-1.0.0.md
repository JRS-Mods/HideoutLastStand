# 1.0.0 checklist

What's planned for 1.0.0, against what 0.3.1 already does. `[x]` done, `[~]` partly there, `[ ]` not started.

## Compatibility and skipping a defence

- [x] **PIT Fireteams:** AI teammates fight in the siege. (Not tested in game: whether PIT spawns them in the siege at all.)
- [x] **Vagabond:** defend only at home; Decline or be robbed while away; the siege stays out of its map travel.
- [x] **Turning down a defence costs you.**
  - [x] A **Decline** choice: they raid your stash without a fight.
  - [x] Miss the countdown while you're in a raid, and they take a % of your loot.

## 1. New defensive equipment (placed with Hideout Interiors)

Already in: sandbags, steel barricade, barbed wire, mounted gun, front door upgrades.

- [ ] **Blast shields:** stop bullets, take less explosive damage; attackers blow them with charges. New model.
- [ ] **CCTV:** cameras on entrances, a monitor showing their feeds. Need power; attackers can destroy them.
- [ ] **Intrusion alarms:** motion and door sensors. Higher Security shows which entrance was hit.
- [ ] **Security shutters:** doors inside the hideout that split it into sections; attackers breach each one.
- [ ] **Emergency power:** a battery that runs chosen systems (lights, cameras, shutters, gun) when the generator's down.

## 2. Smarter attackers

Already in: closed doors and defences get charged; attackers are steered to you under SAIN; the second way in (tunnel or Emergency Wall) from wave 2; Black Division cut the power.

- [x] **Reconnaissance:** a scout in each break.
- [x] **Adaptive breach points:** by what the scout saw.
- [ ] **Suppressive fire:** one group pins you down while another advances.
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

- [~] **Unlocks by Security level:** built at the Security station. Done: alarm, reinforced locks, extra barricades, gun overhaul, advanced breach detection. Listed but locked: CCTV, motion sensors, shutters, emergency power.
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
- [ ] **Repair barricades between waves** with materials you carry.
- [x] **Reinforcements** mid-wave.
- [x] **Endless mode:** survive as long as you can, with records.
- [ ] **Fika spectating:** dead players watch through the CCTV. Needs CCTV.
- [ ] **Security console:** lock doors, switch cameras, run powered equipment. Needs shutters, CCTV and emergency power.
