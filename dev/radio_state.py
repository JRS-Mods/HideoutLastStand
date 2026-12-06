"""Sets a profile's next invasion this many seconds from now in the server mod's state.json (for dev/radio.sh)."""
import json
import sys
import time

state, token, seconds = sys.argv[1], sys.argv[2], int(sys.argv[3])
try:
    with open(state, encoding='utf-8') as f:
        d = json.load(f)
except Exception:
    d = {}
d.setdefault(token, {})['NextInvasion'] = int(time.time()) + seconds
with open(state, 'w', encoding='utf-8') as f:
    json.dump(d, f)
print('The next invasion is set for the run, in', seconds, 's.')
