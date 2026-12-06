"""Sets SiegeOne up for the filmed 1.0.0 tests (dev/film.sh), on top of the pristine copy of the test players.

Usage: python -I seed_show.py <seed dir> <out dir> <SiegeOne id> <decor file>

<seed dir> is dev/remote_seed (profiles/<id>.json and state.json, as the remote server's pristine copy has them). Writes
<out dir>/profiles/<id>.json and <out dir>/state.json for dev/remote.sh seed to push, and adds to SiegeOne's Hideout
Interiors decor file (on this PC) what the siege should have placed:
  - a loaded automated sentry case in the stash (a PKTM belt with 150 rounds of 7.62x54R) and building materials in the pockets
  - every Security unlock built, Surveillance at level 4
  - one of the stash's guns in the server's stolen list, so an attacker brings it back
  - the sentry behind the front door, two cameras on posts, a desk monitor with a camera by it, two motion sensors, a blast shield
"""
import json
import os
import sys
import time

DOOR = (-8.85, -8.55)
IN = (0.707, 0.707)        # from the front door into the hideout
ACROSS = (-0.707, 0.707)   # across the doorway
FACE_DOOR = [0.0, -0.924, 0.0, 0.383]
SENTRY_CASE = '6a5e6e1e00000000000a0002'
BELT_PKTM = '65785979bec02a3fe82c181e'
ROUND_PS = '59e77a2386f7742ee578960a'
NAILS, BOLTS = '590c2c9c86f774245b1f03f2', '57347c5b245977448d35f6e1'


def at(inward, across=0.0, y=0.0):
    return [round(DOOR[0] + IN[0] * inward + ACROSS[0] * across, 3), y, round(DOOR[1] + IN[1] * inward + ACROSS[1] * across, 3)]


def main():
    seed, out, one, decor_path = sys.argv[1:5]
    profile = json.load(open(os.path.join(seed, 'profiles', one + '.json'), encoding='utf-8'))
    state = json.load(open(os.path.join(seed, 'state.json'), encoding='utf-8'))
    inv = profile['characters']['pmc']['Inventory']
    items = inv['items']

    # The sentry's case with its box, a PKTM belt of 150 rounds, in the stash (as if bought from Prapor and loaded).
    case, belt = '6a5e6e1e00000000000f0001', '6a5e6e1e00000000000f0002'
    items[:] = [i for i in items if i['_id'] not in (case, belt) and i.get('parentId') not in (case, belt)]
    items.append({'_id': case, '_tpl': SENTRY_CASE, 'parentId': inv['stash'], 'slotId': 'hideout', 'location': {'x': 0, 'y': 60, 'r': 'Horizontal'}})
    items.append({'_id': belt, '_tpl': BELT_PKTM, 'parentId': case, 'slotId': 'main', 'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}})
    for n, count in enumerate((40, 40, 40, 30)):
        items.append({'_id': '6a5e6e1e00000000000f001%d' % n, '_tpl': ROUND_PS, 'parentId': belt, 'slotId': 'cartridges',
                      'location': n, 'upd': {'StackObjectsCount': count}})

    # Every one of the siege's Security unlocks built (alarm, locks, barricades, CCTV, gun overhaul, motion sensors, shutters,
    # emergency power, detection, night vision, thermal), and Surveillance at its top level.
    hideout = profile['characters']['pmc']['Hideout']
    built = hideout.setdefault('Improvements', {})
    for n in ('1', '2', '3', '4', '5', '6', '7', '8', '9', 'b', 'c'):
        built['6a5e6e1e00000000000e000' + n] = {'completed': True, 'improveCompleteTimestamp': int(time.time()) - 600}
    # SEED_SURVEILLANCE: Surveillance's level (4, its top, unless a build is to be filmed). The generator's fuel full: the
    # copied profile's cans are empty, so its hideout had no power and filmed black.
    for a in hideout['Areas']:
        if a.get('type') == 50:
            a['level'] = int(os.environ.get('SEED_SURVEILLANCE') or 4)
        if a.get('type') == 4:
            for slot in a.get('slots') or []:
                for it in slot.get('item') or []:
                    it.setdefault('upd', {})['Resource'] = {'Value': 100, 'UnitsConsumed': 0}

    # Building materials in the pockets, for rebuilding between waves.
    pockets = next(i['_id'] for i in items if i.get('parentId') == inv['equipment'] and i.get('slotId') == 'Pockets')
    for n, tpl in enumerate((NAILS, NAILS, BOLTS, BOLTS)):
        pid = '6a5e6e1e00000000000f002%d' % n
        items[:] = [i for i in items if i['_id'] != pid]
        items.append({'_id': pid, '_tpl': tpl, 'parentId': pockets, 'slotId': 'pocket%d' % (n + 1), 'location': {'x': 0, 'y': 0, 'r': 'Horizontal'}})

    # One of the stash's guns, stolen in an earlier siege (a copy: the stash keeps its own).
    children = {}
    for i in items:
        children.setdefault(i.get('parentId'), []).append(i)
    gun = None
    for i in children.get(inv['stash'], []):
        kids = {c.get('slotId') for c in children.get(i['_id'], [])}
        if 'mod_magazine' in kids and ('mod_pistol_grip' in kids or 'mod_stock' in kids or 'mod_barrel' in kids):
            gun = i
            break
    if gun:
        tree, todo = [], [gun]
        while todo:
            x = todo.pop()
            tree.append(json.loads(json.dumps(x)))
            todo.extend(children.get(x['_id'], []))
        tree[0].pop('location', None)
        tree[0]['parentId'] = 'hideout'
        tree[0]['slotId'] = 'hideout'
        state.setdefault(one, {})['Stolen'] = [{'Name': 'Stolen gun', 'Items': tree}]
        print('stolen gun: %s with %d parts' % (gun['_tpl'], len(tree) - 1))
    else:
        print('no gun in the stash to steal')

    # SEED_RACKGUNS=<n>: that many of the stash's guns moved on to the main weapon rack (for taking off it in the siege).
    want = int(os.environ.get('SEED_RACKGUNS') or 0)
    rack = (inv.get('hideoutAreaStashes') or {}).get('24')
    if want and rack:
        moved = 0
        for i in children.get(inv['stash'], []):
            if moved >= want:
                break
            if gun is not None and i['_id'] == gun['_id']:
                continue
            kids = {c.get('slotId') for c in children.get(i['_id'], [])}
            if 'mod_magazine' not in kids:
                continue
            i['parentId'] = rack
            i['slotId'] = 'hideout'
            i['location'] = {'x': 0, 'y': moved, 'r': 'Horizontal'}
            moved += 1
        print('rack guns: %d of the stash\'s guns on the weapon rack' % moved)

    # SEED_NEXT=<seconds>: the next invasion that far off (for the radio and being out when they come).
    if os.environ.get('SEED_NEXT'):
        state.setdefault(one, {})['NextInvasion'] = int(time.time()) + int(os.environ['SEED_NEXT'])
        print('next invasion in %s s' % os.environ['SEED_NEXT'])

    os.makedirs(os.path.join(out, 'profiles'), exist_ok=True)
    json.dump(profile, open(os.path.join(out, 'profiles', one + '.json'), 'w', encoding='utf-8'))
    json.dump(state, open(os.path.join(out, 'state.json'), 'w', encoding='utf-8'), indent=2)

    # What's placed for the siege.
    try:
        decor = json.load(open(decor_path, encoding='utf-8'))
    except Exception:
        decor = {}
    for k in [k for k in decor if k.startswith('show')]:
        del decor[k]
    placed = {
        'showsentry': ('mod:hideoutsiege.turret', [-3.5, 0.92, -2.5], FACE_DOOR),
        'showcamdoor': ('mod:hideoutsiege.cctv', [-6.5, 0.0, -6.0], FACE_DOOR),
        'showcamhall': ('mod:hideoutsiege.cctv', at(12.5, 1.5), FACE_DOOR),
        'showmonitor': ('mod:hideoutsiege.monitordesk', [8.5, 0.0, 27.5], [0.0, 1.0, 0.0, 0.0]),
        'showcamroom': ('mod:hideoutsiege.cctv', [8.5, 0.0, 29.5], [0.0, 1.0, 0.0, 0.0]),
        'showsensor1': ('mod:hideoutsiege.sensor', at(3.0, 1.5), FACE_DOOR),
        'showsensor2': ('mod:hideoutsiege.sensor', at(8.0, -2.0), FACE_DOOR),
        'showshield': ('mod:hideoutsiege.shield', at(5.0, 1.8), FACE_DOOR),
    }
    for key, (source, pos, rot) in placed.items():
        decor[key] = {'Source': source, 'Owner': '', 'Position': pos, 'Rotation': rot}
    json.dump(decor, open(decor_path, 'w', encoding='utf-8'))
    print('placed: ' + ', '.join(placed))


if __name__ == '__main__':
    main()
