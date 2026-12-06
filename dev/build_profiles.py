"""Two test players for building the hideout from nothing, on this PC's own server (F:\\SPT).

Usage (server stopped): python -I dev/build_profiles.py <source profile id> <id>:<name> [<id>:<name> ...]

Each is a copy of the source (its level, skills, traders, quests and what it's wearing), with:
  - a Standard edition's start for the hideout: the stash at level 1, every other area at 0, no siege unlocks or front
    door upgrades, nothing on any rack, no crafts, a Standard stash;
  - the stash holding, found in raid, everything building every area of the game's and the siege's needs, every Security
    unlock, the front door's upgrades and three rounds of repairs, in THICC item cases, and the money for them (and 10
    million roubles over, for buying a sentry, guns and ammo) in money cases;
  - every item id new, so the two can be in a raid together without sharing ids;
  - no mail, insurance or BTR deliveries.
Writes F:\\SPT\\SPT_Runtime\\user\\profiles\\<id>.json; won't overwrite one that exists.
"""
import json
import os
import random
import re
import sys
import time

SPT = r'F:\SPT\SPT_Runtime'
DB = os.path.join(SPT, 'SPT_Data', 'database')
PROFILES = os.path.join(SPT, 'user', 'profiles')
HERE = os.path.dirname(os.path.abspath(__file__))

ROUBLES, DOLLARS, EUROS = '5449016a4bdc2d6f028b456f', '5696686a4bdc2da3298b456a', '569668774bdc2da2298b4568'
THICC, MONEY_CASE = '5c0a840b86f7742ffa4f2482', '59fb016586f7746d0d4b423a'
EXTRA_ROUBLES = 10_000_000
NAILS, BOLTS, SCREWS, TOOLSET, WIRES = '590c31c586f774245e3141b2', '57347c5b245977448d35f6e1', '59e35ef086f7741777737012', '590c2e1186f77425357b6124', '5c06779c86f77426e00dd782'
CAPACITORS, CIRCUIT, POWERCORD, MILCABLE = '5c06782b86f77426df5407d2', '590a3b0486f7743954552bdb', '59e36c6f86f774176c10a2a7', '5d0375ff86f774186372f685'
METALPARTS, MOTOR, CARBATTERY, POWERSUPPLY = '61bf7b6302b3924be92fa8c3', '5d1b2fa286f77425227d1674', '5733279d245977289b77ec24', '57347c2e24597744902c94a1'
BULB, TAPE, GAUGE, MILBOARD, RECHARGE, DRILL = '5d1b392c86f77425243e98fe', '5734795124597738002c6176', '5d1b327086f7742525194449', '5d0376a486f7747d8050965c', '590a358486f77429692b2790', '59e35de086f7741778269d84'

# The siege's own costs (server/SiegeAreas.cs, SiegeProjects.cs, DoorUpgrades.cs).
SIEGE = [
    # Surveillance 1-4, and the Barracks (built for free with PIT Fireteams, counted in case it isn't)
    [(ROUBLES, 120000), (CIRCUIT, 2), (POWERCORD, 2), (MILCABLE, 1), (METALPARTS, 2), (MOTOR, 1)],
    [(WIRES, 2), (CAPACITORS, 2), (BULB, 2), (METALPARTS, 2), (MOTOR, 1), (BOLTS, 4)],
    [(ROUBLES, 90000), (CIRCUIT, 2), (BULB, 2), (CAPACITORS, 2)],
    [(ROUBLES, 200000), (MILBOARD, 1), (MILCABLE, 2), (GAUGE, 1)],
    [(ROUBLES, 120000), (NAILS, 3), (BOLTS, 2)],
    # The Security unlocks
    [(ROUBLES, 40000), (WIRES, 2), (CAPACITORS, 1), (CIRCUIT, 1)],
    [(BOLTS, 3), (SCREWS, 2), (METALPARTS, 2)],
    [(ROUBLES, 30000), (NAILS, 3), (BOLTS, 2)],
    [(ROUBLES, 80000), (CIRCUIT, 2), (POWERCORD, 2), (MILCABLE, 1)],
    [(ROUBLES, 60000), (METALPARTS, 3), (MOTOR, 1), (GAUGE, 1)],
    [(WIRES, 2), (CAPACITORS, 2), (BULB, 2)],
    [(ROUBLES, 150000), (METALPARTS, 4), (MOTOR, 2), (BOLTS, 4)],
    [(ROUBLES, 120000), (CARBATTERY, 2), (POWERSUPPLY, 1), (MILCABLE, 1)],
    [(MILBOARD, 1), (CIRCUIT, 2), (RECHARGE, 2)],
    [(ROUBLES, 90000), (CIRCUIT, 2), (BULB, 2), (CAPACITORS, 2)],
    [(ROUBLES, 200000), (MILBOARD, 1), (MILCABLE, 2), (GAUGE, 1)],
    # The front door's upgrades
    [(ROUBLES, 75000), (BOLTS, 4), (NAILS, 2), (TOOLSET, 1)],
    [(ROUBLES, 150000), (BOLTS, 6), (NAILS, 3), (SCREWS, 2), (DRILL, 1)],
    # Repairs: three rounds of the most a siege can call for (each is its cost up to 6 times over)
    [(BOLTS, 36), (NAILS, 36)],
    [(NAILS, 36), (SCREWS, 18), (TAPE, 18)],
    [(NAILS, 18), (BOLTS, 18)],
]

_ids = set()


def new_id():
    while True:
        i = '%08x' % int(time.time()) + os.urandom(8).hex()
        if i not in _ids:
            _ids.add(i)
            return i


def needs(areas):
    """Every item building every area's every level takes, and every siege build's."""
    total = {}
    for area in areas:
        if not area.get('enabled', True):
            continue
        for stage in (area.get('stages') or {}).values():
            for r in stage.get('requirements') or []:
                if r.get('type') in ('Item', 'Tool'):
                    total[r['templateId']] = total.get(r['templateId'], 0) + int(r.get('count') or 1)
    for cost in SIEGE:
        for tpl, n in cost:
            total[tpl] = total.get(tpl, 0) + n
    total[ROUBLES] = total.get(ROUBLES, 0) + EXTRA_ROUBLES
    return total


class Grid:
    def __init__(self, w, h):
        self.w, self.h = w, h
        self.used = [[False] * w for _ in range(h)]

    def fits(self, x, y, w, h):
        if x + w > self.w or y + h > self.h:
            return False
        return not any(self.used[yy][xx] for yy in range(y, y + h) for xx in range(x, x + w))

    def place(self, w, h):
        """Top left first; turned on its side if it only fits that way. (x, y, turned) or None."""
        for y in range(self.h):
            for x in range(self.w):
                for turned, (ww, hh) in ((False, (w, h)), (True, (h, w))):
                    if (turned and w == h) or not self.fits(x, y, ww, hh):
                        continue
                    for yy in range(y, y + hh):
                        for xx in range(x, x + ww):
                            self.used[yy][xx] = True
                    return x, y, turned
        return None


def accepts(items, grid_props, tpl):
    f = (grid_props.get('filters') or [{}])[0]
    allowed, excluded = set(f.get('Filter') or []), set(f.get('ExcludedFilter') or [])
    chain, t = [], tpl
    while t:
        chain.append(t)
        t = items.get(t, {}).get('_parent')
    return (not allowed or any(c in allowed for c in chain)) and not any(c in excluded for c in chain)


def upd_for(items, tpl, count):
    p = items[tpl]['_props']
    upd = {'SpawnedInSession': True}
    if p.get('StackMaxSize', 1) > 1:
        upd['StackObjectsCount'] = count
    if p.get('MaxHpResource'):
        upd['MedKit'] = {'HpResource': p['MaxHpResource']}
    if p.get('MaxResource') and p.get('foodUseTime') is not None:
        upd['FoodDrink'] = {'HpPercent': p['MaxResource']}
    if p.get('MaxRepairResource'):
        upd['RepairKit'] = {'Resource': p['MaxRepairResource']}
    return upd


def fill_stash(items, stash_id, stash_tpl, wanted):
    """Items for the stash: everything in THICC item cases, money in money cases, the cases in the stash."""
    out = []
    stash_grid = items[stash_tpl]['_props']['Grids'][0]['_props']
    stash = Grid(stash_grid['cellsH'], stash_grid['cellsV'])

    def put_case(case_tpl):
        p = items[case_tpl]['_props']
        spot = stash.place(p['Width'], p['Height'])
        if spot is None:
            sys.exit('the stash is full: too much to fit')
        x, y, turned = spot
        cid = new_id()
        out.append({'_id': cid, '_tpl': case_tpl, 'parentId': stash_id, 'slotId': 'hideout',
                    'location': {'x': x, 'y': y, 'r': 'Vertical' if turned else 'Horizontal', 'isSearched': True},
                    'upd': {'SpawnedInSession': True}})
        g = p['Grids'][0]
        return cid, g['_name'], Grid(g['_props']['cellsH'], g['_props']['cellsV']), g['_props']

    # Biggest first packs best. Each stack is its own piece.
    pieces = []
    for tpl, count in wanted.items():
        p = items[tpl]['_props']
        stack = max(1, p.get('StackMaxSize', 1))
        while count > 0:
            n = min(stack, count)
            pieces.append((tpl, n))
            count -= n
    money = {ROUBLES, DOLLARS, EUROS}
    pieces.sort(key=lambda pc: (pc[0] in money, -items[pc[0]]['_props']['Width'] * items[pc[0]]['_props']['Height']))
    cases = {}
    for tpl, n in pieces:
        p = items[tpl]['_props']
        case_tpl = MONEY_CASE if tpl in money else THICC
        placed = None
        for cid, gname, grid, gprops in cases.get(case_tpl, []):
            if not accepts(items, gprops, tpl):
                break
            spot = grid.place(p['Width'], p['Height'])
            if spot:
                placed = (cid, gname, spot)
                break
        if placed is None:
            if not accepts(items, items[case_tpl]['_props']['Grids'][0]['_props'], tpl):
                # Not for a case: straight in the stash.
                stash_spot = stash.place(p['Width'], p['Height'])
                if stash_spot is None:
                    sys.exit('the stash is full')
                x, y, turned = stash_spot
                out.append({'_id': new_id(), '_tpl': tpl, 'parentId': stash_id, 'slotId': 'hideout',
                            'location': {'x': x, 'y': y, 'r': 'Vertical' if turned else 'Horizontal', 'isSearched': True},
                            'upd': upd_for(items, tpl, n)})
                continue
            case = put_case(case_tpl)
            cases.setdefault(case_tpl, []).append(case)
            spot = case[2].place(p['Width'], p['Height'])
            placed = (case[0], case[1], spot)
        cid, gname, (x, y, turned) = placed
        out.append({'_id': new_id(), '_tpl': tpl, 'parentId': cid, 'slotId': gname,
                    'location': {'x': x, 'y': y, 'r': 'Vertical' if turned else 'Horizontal', 'isSearched': True},
                    'upd': upd_for(items, tpl, n)})
    used = sum(1 for row in stash.used for c in row if c)
    return out, {t: len(v) for t, v in cases.items()}, used, stash.w * stash.h


def descendants(items_list, roots):
    kids = {}
    for i in items_list:
        kids.setdefault(i.get('parentId'), []).append(i['_id'])
    out, todo = set(), list(roots)
    while todo:
        x = todo.pop()
        if x in out:
            continue
        out.add(x)
        todo.extend(kids.get(x, []))
    return out


def make(source, templates, items, areas, pid, name, n):
    d = json.loads(json.dumps(source))
    pmc, scav = d['characters']['pmc'], d['characters'].get('scav') or {}
    inv = pmc['Inventory']
    std = templates['Standard']['usec' if (pmc['Info'].get('Side') or 'Usec').lower() == 'usec' else 'bear']['character']

    # Hideout: a Standard edition's start. Nothing on the racks (their containers come back when they're built).
    racks = list((inv.get('hideoutAreaStashes') or {}).values())
    gone = descendants(inv['items'], racks)
    hideout = json.loads(json.dumps(std['Hideout']))
    hideout['Improvements'] = {}
    hideout['Production'] = {}
    hideout['Seed'] = os.urandom(16).hex()
    hideout['sptUpdateLastRunTimestamp'] = int(time.time())
    pmc['Hideout'] = hideout
    pmc['Bonuses'] = json.loads(json.dumps(std.get('Bonuses') or []))
    inv['hideoutAreaStashes'] = {}

    # The stash: Standard, emptied (and the sorting table).
    std_inv = std['Inventory']
    std_stash_tpl = next(i['_tpl'] for i in std_inv['items'] if i['_id'] == std_inv['stash'])
    for i in inv['items']:
        if i['_id'] == inv['stash']:
            i['_tpl'] = std_stash_tpl
    gone |= descendants(inv['items'], [inv['stash'], inv.get('sortingTable')]) - {inv['stash'], inv.get('sortingTable')}
    inv['items'] = [i for i in inv['items'] if i['_id'] not in gone]
    inv['favoriteItems'] = [f for f in inv.get('favoriteItems') or [] if f not in gone]
    inv['fastPanel'] = {k: v for k, v in (inv.get('fastPanel') or {}).items() if v not in gone}
    pmc['InsuredItems'] = [x for x in pmc.get('InsuredItems') or [] if x.get('itemId') not in gone]

    # Every id new: the profile's, the scav's and every item's (not the ones that are templates' too).
    old_pid, old_scav = d['info']['id'], scav.get('_id')
    remap = {old_pid: pid}
    if old_scav:
        remap[old_scav] = pid[:-4] + 'a' + pid[-3:]
    for side in (pmc, scav):
        for i in (side.get('Inventory') or {}).get('items') or []:
            if i['_id'] not in items and i['_id'] not in remap:
                remap[i['_id']] = new_id()
    text = re.sub(r'\b[0-9a-f]{24}\b', lambda m: remap.get(m.group(0), m.group(0)), json.dumps(d))
    d = json.loads(text)
    pmc, scav = d['characters']['pmc'], d['characters'].get('scav') or {}
    inv = pmc['Inventory']

    # Who they are.
    aid = int(d['info'].get('aid', 0)) + 8000 + n
    d['info']['aid'] = aid
    d['info']['username'] = name.lower()
    d['info']['password'] = ''
    for side in (pmc, scav):
        if 'aid' in side:
            side['aid'] = aid
    pmc['Info']['Nickname'] = name
    pmc['Info']['LowerNickname'] = name.lower()
    d['dialogues'] = {}
    d['insurance'] = []
    if 'btrDelivery' in d:
        d['btrDelivery'] = []

    # What it all takes, in the stash.
    wanted = needs(areas)
    stash_items, cases, used, size = fill_stash(items, inv['stash'], std_stash_tpl, wanted)
    inv['items'].extend(stash_items)
    return d, wanted, cases, used, size


def main():
    src_id = sys.argv[1]
    players = [p.split(':', 1) for p in sys.argv[2:]]
    source = json.load(open(os.path.join(PROFILES, src_id + '.json'), encoding='utf-8'))
    templates = json.load(open(os.path.join(DB, 'templates', 'profiles.json'), encoding='utf-8'))
    items = json.load(open(os.path.join(DB, 'templates', 'items.json'), encoding='utf-8'))
    areas = json.load(open(os.path.join(DB, 'hideout', 'areas.json'), encoding='utf-8'))
    if isinstance(areas, dict):
        areas = list(areas.values())
    for n, (pid, name) in enumerate(players, 1):
        if not re.fullmatch(r'[0-9a-f]{24}', pid):
            sys.exit('ids are 24 hex characters: ' + pid)
        path = os.path.join(os.environ.get('BUILD_PROFILES_OUT') or PROFILES, pid + '.json')
        if os.path.exists(path):
            sys.exit('already there, not overwritten: ' + path)
        d, wanted, cases, used, size = make(source, templates, items, areas, pid, name, n)
        json.dump(d, open(path, 'w', encoding='utf-8'))
        kinds = len([t for t in wanted if t not in (ROUBLES, DOLLARS, EUROS)])
        print(f'{name} ({pid}): {kinds} kinds of item, {sum(v for t, v in wanted.items() if t not in (ROUBLES, DOLLARS, EUROS))} in all, '
              f'{wanted.get(ROUBLES, 0):,} roubles, {wanted.get(DOLLARS, 0):,} dollars, {wanted.get(EUROS, 0):,} euros; '
              f'{cases.get(THICC, 0)} THICC cases, {cases.get(MONEY_CASE, 0)} money cases; stash {used}/{size} cells used')


if __name__ == '__main__':
    main()
