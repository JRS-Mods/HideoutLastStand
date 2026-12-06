"""Adds lines to a locale file, keeping the order they were added in: python add.py <file.json> <new.json>
A key that's there already with other words is an error, so two places can't mean different things by one key."""
import json, os, sys

path = sys.argv[1]
words = json.load(open(path, encoding='utf-8')) if os.path.exists(path) else {}
new = json.load(open(sys.argv[2], encoding='utf-8'))
clash = [k for k, v in new.items() if k in words and words[k] != v]
if clash:
    sys.exit('already there with other words: ' + ', '.join(clash))
words.update(new)
os.makedirs(os.path.dirname(path), exist_ok=True)
with open(path, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(words, f, ensure_ascii=False, indent=2)
    f.write('\n')
print(f'{len(new)} lines, {len(words)} in all')
