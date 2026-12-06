"""Checks the locale files against the code: python tools/locales/check.py [language] (from the repo's root).
Every line the code asks for by name must be in en.json, and every other language's lines must be ones English has,
taking the same things ({0}, {1}...). Lines asked for by a name worked out as the game runs can't be checked this way.
Each language says how many of its lines are translated (a line the same as English isn't); name one, and the lines it
still has in English, or hasn't got, are listed too."""
import glob, json, os, re, sys

listed = sys.argv[1] if len(sys.argv) > 1 else None

root = os.path.join(os.path.dirname(__file__), '..', '..')
bad = 0
for half, code, call in (('client', 'client', r'Loc\.(?:T|K|Has)\("([^"]+)"'), ('server', 'server', r'SiegeLang\.(?:T|In|Find)\([^"\n]*?"([a-zA-Z_.]+)"')):
    english = json.load(open(os.path.join(root, 'locales', half, 'en.json'), encoding='utf-8'))
    asked = set()
    for path in glob.glob(os.path.join(root, code, '*.cs')):
        text = open(path, encoding='utf-8-sig').read()
        asked.update(re.findall(call, text))
        # Lines named in a conditional or a table and asked for later.
        asked.update(k for k in re.findall(r'"([a-z]+\.[A-Za-z_.]+)"', text) if k in english)
    asked = {k for k in asked if not k.endswith('.') and not k.startswith('.')}
    for key in sorted(asked - set(english)):
        if '.' in key and not key.endswith(('.cs', '.json', '.dll', '.mesh', '.jpg', '.png', '.mp4')):
            print(f'{half}: the code asks for "{key}", which en.json hasn\'t got')
            bad += 1
    for path in glob.glob(os.path.join(root, 'locales', half, '*.json')):
        name = os.path.basename(path)
        if name == 'en.json':
            continue
        words = json.load(open(path, encoding='utf-8'))
        for key, text in words.items():
            if key not in english:
                print(f'{half}/{name}: "{key}" isn\'t a line English has')
                bad += 1
            elif set(re.findall(r'\{(\d+)\}', text)) - set(re.findall(r'\{(\d+)\}', english[key])):
                print(f'{half}/{name}: "{key}" takes something English doesn\'t give it')
                bad += 1
        translated = [key for key, text in words.items() if key in english and text and text != english[key]]
        print(f'{half}/{name}: {len(translated)} of {len(english)} lines translated')
        if listed and name == listed + '.json':
            for key in english:
                if key not in translated:
                    print(f'  {key}: {english[key]}')
    print(f'{half}: {len(english)} lines in English')
sys.exit(1 if bad else 0)
