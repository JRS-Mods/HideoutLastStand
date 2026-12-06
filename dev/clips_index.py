"""Makes dev/clips/index.html from TESTLIST-1.0.0.md: every test in the list's order, with its result and the clips the list
names for it (`run/name`, cut by dev/cut_clips.py), playing in the page.

Usage: python clips_index.py
Open dev/clips/index.html in a browser: the clips are the files beside it, nothing's uploaded anywhere.
"""
import html
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CLIPS = os.path.join(ROOT, 'dev', 'clips')


def rows():
    """(section, id, feature, result, [clip paths]) for each test, in the list's order."""
    section = ''
    for line in open(os.path.join(ROOT, 'TESTLIST-1.0.0.md'), encoding='utf-8'):
        if line.startswith('## '):
            section = line[3:].strip()
        m = re.match(r'\|\s*([A-L]\d+)\s*\|([^|]*)\|([^|]*)\|([^|]*)\|', line)
        if not m:
            continue
        clips, run = [], ''
        for ref in re.findall(r'`([^`]+)`', m.group(4)):
            if '/' in ref:
                run, name = ref.split('/', 1)
            else:
                name = ref
            if os.path.exists(os.path.join(CLIPS, run, name + '.mp4')):
                clips.append(run + '/' + name)
        yield section, m.group(1), m.group(2).strip(), m.group(3).strip(), clips


def inline(text):
    """The list's **bold** and `code`, as HTML."""
    text = html.escape(text)
    text = re.sub(r'\*\*(.+?)\*\*', r'<b>\1</b>', text)
    return re.sub(r'`(.+?)`', r'<code>\1</code>', text)


def main():
    parts = ['<!doctype html><meta charset="utf-8"><title>Hideout Last Stand 1.0.0: test clips</title>',
             '<style>body{font:14px system-ui,sans-serif;background:#141414;color:#ddd;max-width:1500px;margin:24px auto;padding:0 16px}'
             'h1{font-weight:600}h2{margin-top:36px;border-bottom:1px solid #333;padding-bottom:6px}'
             '.test{margin:14px 0;padding:14px;background:#1d1d1d;border-radius:6px}.id{font-weight:700;color:#e0b050;margin-right:8px}'
             '.videos{display:flex;flex-wrap:wrap;gap:10px;margin-top:10px}video{width:560px;background:#000}'
             '.pass b{color:#7c7}.fixed b{color:#6cd}.fail b{color:#e66}.part b{color:#db6}.notrun b{color:#999}code{color:#bbb}</style>',
             '<h1>Hideout Last Stand 1.0.0: test clips</h1>',
             '<p>Each clip is cut from the game\'s own film of a test run on 2 December 2026 (the test driver\'s <code>SIEGE_RECORD</code>), '
             'at the moment the log says it happened. Results and the runs are in <code>TESTLIST-1.0.0.md</code>.</p>']
    section, count = None, 0
    for sec, cid, feature, result, clips in rows():
        if sec != section:
            section = sec
            parts.append('<h2>%s</h2>' % html.escape(sec))
        kind = re.match(r'\*\*([a-z ]+)\*\*', result)
        kind = (kind.group(1) if kind else 'part').replace(' ', '')
        videos = ''.join('<video controls preload="metadata" src="%s.mp4" title="%s"></video>' % (c, html.escape(c)) for c in clips)
        parts.append('<div class="test %s"><span class="id">%s</span><b>%s</b><p>%s</p>%s</div>'
                     % (kind, cid, html.escape(feature), inline(result), '<div class="videos">%s</div>' % videos if videos else ''))
        count += len(clips)
    open(os.path.join(CLIPS, 'index.html'), 'w', encoding='utf-8').write('\n'.join(parts))
    print('%d clips in %s' % (count, os.path.join(CLIPS, 'index.html')))


if __name__ == '__main__':
    main()
