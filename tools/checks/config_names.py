"""Every literal section and key name given to a config Bind(...) in the given folders: none may hold = newline tab \\ " ' [ ]
(BepInEx throws, and the plugin's Awake stops there). Exits 1 if one does."""
import glob
import io
import re
import sys

BAD = set('=\n\t\\"\'[]')
CALL = re.compile(r'\.Bind(?:<[^>]*>)?\(\s*(@?"(?:[^"\\]|\\.)*"|[^,()]+)\s*,\s*(@?"(?:[^"\\]|\\.)*"|[^,()]+)')


def literal(token):
    token = token.strip()
    if token.startswith('@"'):
        return token[2:-1].replace('""', '"')
    if token.startswith('"'):
        return bytes(token[1:-1], 'utf-8').decode('unicode_escape')
    return None


found = 0
checked = 0
for folder in sys.argv[1:]:
    for path in glob.glob(folder + '/**/*.cs', recursive=True):
        if '/obj/' in path.replace('\\', '/') or '/bin/' in path.replace('\\', '/'):
            continue
        text = io.open(path, encoding='utf-8').read()
        for m in CALL.finditer(text):
            for token in m.groups():
                name = literal(token)
                if name is None:
                    continue
                checked += 1
                if BAD & set(name):
                    found += 1
                    line = text.count('\n', 0, m.start()) + 1
                    print(f'{path}:{line}: config name {name!r} has a character BepInEx refuses')
print(f'{checked} config names checked, {found} bad')
sys.exit(1 if found else 0)
