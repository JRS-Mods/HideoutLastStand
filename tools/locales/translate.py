"""Starts or brings up to date a translation: python tools/locales/translate.py <language> (from the repo's root).

<language> is the game's own name for it: ru, ge, fr, es, es-mx, pl, cz, sk, hu, it, po, tu, ro, ch, jp, kr.
It writes locales/client/<language>.json and locales/server/<language>.json with every line English has, in English's
order: the lines already translated as they are, and the rest in English, ready to be translated. Lines English no longer
has are taken out (and listed). Run it again whenever the mod gains lines: nothing translated is lost.
Then python tools/locales/check.py <language> lists what's still in English."""
import json, os, sys

CODES = ['ru', 'ge', 'fr', 'es', 'es-mx', 'pl', 'cz', 'sk', 'hu', 'it', 'po', 'tu', 'ro', 'ch', 'jp', 'kr']

if len(sys.argv) != 2 or sys.argv[1] not in CODES:
    sys.exit(__doc__ + '\n\nThe languages: ' + ', '.join(CODES))
language = sys.argv[1]
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')

for half in ('client', 'server'):
    folder = os.path.join(root, 'locales', half)
    english = json.load(open(os.path.join(folder, 'en.json'), encoding='utf-8'))
    path = os.path.join(folder, language + '.json')
    had = json.load(open(path, encoding='utf-8-sig')) if os.path.exists(path) else {}
    words = {key: had.get(key) or text for key, text in english.items()}
    gone = [key for key in had if key not in english]
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(words, f, ensure_ascii=False, indent=2)
        f.write('\n')
    done = sum(1 for key, text in words.items() if key in had and had[key] and text != english[key])
    added = sum(1 for key in english if key not in had)
    print(f'{half}/{language}.json: {done} of {len(english)} lines translated; {added} added in English'
          + (f'; taken out, as English no longer has them: {", ".join(gone)}' if gone else '') + '.')
