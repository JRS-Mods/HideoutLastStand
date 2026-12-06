"""For dev/shutters.sh: Surveillance at level 4 in the profile (shutters on every doorway, motion sensors). Args: <profile>."""
import json
import sys

path = sys.argv[1]
d = json.load(open(path, encoding='utf-8'))
areas = d['characters']['pmc']['Hideout']['Areas']
areas[:] = [a for a in areas if a.get('type') != 50]
areas.append({'type': 50, 'level': 4, 'active': True, 'passiveBonusesEnabled': True, 'completeTime': 0, 'constructing': False, 'slots': [], 'lastRecipe': ''})
json.dump(d, open(path, 'w', encoding='utf-8'))
print('Surveillance at level 4 for the run.')
