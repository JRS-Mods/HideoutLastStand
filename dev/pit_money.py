"""Roubles in a profile file, and (with two files) the difference and whether the hideout on disk is still its own.
Args: <profile before> [profile after]."""
import json
import sys

ROUBLES = '5449016a4bdc2d6f028b456f'


def load(path):
    return json.load(open(path, encoding='utf-8'))['characters']['pmc']


def roubles(pmc):
    return sum((i.get('upd') or {}).get('StackObjectsCount', 1) for i in pmc['Inventory']['items'] if i['_tpl'] == ROUBLES)


a = load(sys.argv[1])
print('Roubles before:', roubles(a))
if len(sys.argv) > 2:
    b = load(sys.argv[2])
    print('Roubles after: ', roubles(b), ' spent:', roubles(a) - roubles(b))
    lv = lambda p: sorted((x['type'], x['level']) for x in p['Hideout']['Areas'])
    print('Own hideout levels kept on disk:', lv(a) == lv(b))
