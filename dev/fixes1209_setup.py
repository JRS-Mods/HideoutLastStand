"""For dev/fixes1209.sh, as the player's checklist has it: Surveillance at level 4 (a shutter on every doorway), four packs of
bolts in the pockets (building materials, for a rebuild in a break), eight more packs of bolts and two rolls of insulating
tape in the stash (for a repair at the rubble in the hideout), a loaded sentry case in the stash beside the profile's empty
one, a sentry placed just inside the front door facing it, sandbags where --damage has some blown, and a gun of the stash's on the main weapon rack.
Args: <profile> <decor file> [<items.json>].
--damage <state> <token> [short]: two pairs of sandbags blown in one of Hideout Extensions' rooms (one moved since, known by
its id) and shutter 4 at its door (and with "short", a security shutter blown at the front door too), beside what the state
already has broken."""
import json
import sys

if sys.argv[1] == '--damage':
    state, token = sys.argv[2:4]
    s = json.load(open(state, encoding='utf-8'))
    damage = s.setdefault(token, {}).setdefault('Damage', [])
    # In the Hideout Extensions room the lamps at (24, 19.3) and (24, 23.4) hang in.
    damage.append({'Kind': 'defence', 'Name': 'sandbags', 'X': 24.0, 'Y': 0.0, 'Z': 21.4, 'Key': None})
    # Sandbags blown where they stood then (22.5, 21.4) and moved since (to 24, 19.6): Hideout Interiors' id says which.
    damage.append({'Kind': 'defence', 'Name': 'sandbags', 'X': 22.5, 'Y': 0.0, 'Z': 21.4, 'Key': 'testsandbags02'})
    # Shutter 4, at its own door (6.84, -0.05): blown, so not there in the next siege or the hideout.
    damage.append({'Kind': 'defence', 'Name': 'security shutter', 'X': 6.84, 'Y': 0.02, 'Z': -0.05, 'Key': None})
    if len(sys.argv) > 4 and sys.argv[4] == 'short':
        damage.append({'Kind': 'defence', 'Name': 'security shutter', 'X': -8.6, 'Y': 0.0, 'Z': -8.3, 'Key': None})
    json.dump(s, open(state, 'w', encoding='utf-8'))
    print(f'{len(damage)} things broken in the hideout for the run:', ', '.join(d["Name"] for d in damage))
    sys.exit(0)

profile, decor = sys.argv[1:3]
items_db = sys.argv[3] if len(sys.argv) > 3 else 'F:/SPT/SPT_Runtime/SPT_Data/database/templates/items.json'
d = json.load(open(profile, encoding='utf-8'))
pmc = d['characters']['pmc']
areas = pmc['Hideout']['Areas']
areas[:] = [a for a in areas if a.get('type') != 50]
areas.append({'type': 50, 'level': 4, 'active': True, 'passiveBonusesEnabled': True, 'completeTime': 0, 'constructing': False, 'slots': [], 'lastRecipe': ''})

inv = pmc['Inventory']
items = inv['items']
pockets = next(i for i in items if i.get('parentId') == inv['equipment'] and i.get('slotId') == 'Pockets')
used = {i.get('slotId') for i in items if i.get('parentId') == pockets['_id']}
BOLTS, TAPE = '57347c5b245977448d35f6e1', '5734795124597738002c6176'
bolts = 0
for n, grid in enumerate(('pocket1', 'pocket2', 'pocket3', 'pocket4')):
    if grid in used:
        continue
    items.append({'_id': '6a5e6e1e00000000000f002%d' % n, '_tpl': BOLTS, 'parentId': pockets['_id'], 'slotId': grid,
                  'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}, 'upd': {'SpawnedInSession': True}})
    bolts += 1

# In the stash's free rows (nothing lies below row 61 in this profile's stash).
for n in range(8):
    items.append({'_id': '6a5e6e1e00000000000f003%d' % n, '_tpl': BOLTS, 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': n, 'y': 63, 'r': 'Horizontal'}})
for n in range(2):
    items.append({'_id': '6a5e6e1e00000000000f004%d' % n, '_tpl': TAPE, 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': n, 'y': 64, 'r': 'Horizontal'}})

# A sentry case with a PKTM belt of 150 rounds, as dev/areas.sh has it.
case, belt = '6a5e6e1e00000000000f0001', '6a5e6e1e00000000000f0002'
items[:] = [i for i in items if i['_id'] not in (case, belt) and i.get('parentId') not in (case, belt)]
items.append({'_id': case, '_tpl': '6a5e6e1e00000000000a0002', 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': 0, 'y': 60, 'r': 'Horizontal'}})
items.append({'_id': belt, '_tpl': '65785979bec02a3fe82c181e', 'parentId': case, 'slotId': 'main', 'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}})
for n, count in enumerate((40, 40, 40, 30)):
    items.append({'_id': '6a5e6e1e00000000000f001%d' % n, '_tpl': '59e77a2386f7742ee578960a', 'parentId': belt, 'slotId': 'cartridges', 'location': n, 'upd': {'StackObjectsCount': count}})
empties = [i['_id'] for i in items if i['_tpl'] == '6a5e6e1e00000000000a0002' and i['_id'] != case and not any(c.get('parentId') == i['_id'] for c in items)]

# A gun of the stash's (one the rack takes, with a magazine in) on the main weapon rack.
rack = (inv.get('hideoutAreaStashes') or {}).get('24')
racked = None
if rack:
    db = json.load(open(items_db, encoding='utf-8'))
    container = next(i for i in items if i['_id'] == rack)
    takes = set(db[container['_tpl']]['_props']['Grids'][0]['_props']['filters'][0]['Filter'])
    kids = {}
    for i in items:
        kids.setdefault(i.get('parentId'), []).append(i)
    if not kids.get(rack):
        for i in kids.get(inv['stash'], []):
            t = db.get(i['_tpl'], {})
            if 'mod_magazine' not in {c.get('slotId') for c in kids.get(i['_id'], [])}:
                continue
            if i['_tpl'] not in takes and t.get('_parent') not in takes:
                continue
            if t.get('_props', {}).get('Width', 99) > 13:
                continue
            i['parentId'] = rack
            i['slotId'] = 'hideout'
            i['location'] = {'x': 0, 'y': 0, 'r': 'Horizontal'}
            racked = t.get('_name', i['_tpl'])
            break
json.dump(d, open(profile, 'w', encoding='utf-8'))

try:
    dec = json.load(open(decor, encoding='utf-8'))
except Exception:
    dec = {}
# Just inside the front door, facing it (as dev/seed_show.py places its sentry).
dec['testsentry01'] = {'Source': 'mod:hideoutsiege.turret', 'Owner': '', 'Position': [-3.5, 0.92, -2.5], 'Rotation': [0.0, -0.924, 0.0, 0.383]}
# Sandbags where --damage has sandbags blown (in a Hideout Extensions room): they sit the siege out, and it says so.
dec['testsandbags01'] = {'Source': 'mod:hideoutsiege.sandbags', 'Owner': '', 'Position': [24.0, 0.0, 21.4], 'Rotation': [0.0, 0.0, 0.0, 1.0]}
dec['testsandbags02'] = {'Source': 'mod:hideoutsiege.sandbags', 'Owner': '', 'Position': [24.0, 0.0, 19.6], 'Rotation': [0.0, 0.0, 0.0, 1.0]}
json.dump(dec, open(decor, 'w', encoding='utf-8'))
print(f'Surveillance at level 4, {bolts} packs of bolts in the pockets, 8 bolts and 2 tape in the stash, a loaded sentry case '
      f'(and {len(empties)} empty) and a sentry placed by the front door, {racked or "NO GUN"} on the weapon rack.')
