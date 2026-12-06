"""Cuts the 1.0.0 test clips out of the films dev/film.sh made (TESTLIST-1.0.0.md).

Usage:
  python cut_clips.py <run>                 cut every clip in the run's table: dev/clips/<run>/<id>_<name>.mp4, and a contact
                                            sheet of six frames of each (<id>_<name>.jpg) to check what it shows
  python cut_clips.py <run> --find <regex>  the marks matching a regex, with their second in each film (to set the table)
  python cut_clips.py <run> --sheet <film key> <start> <seconds> <out.jpg>   a contact sheet of any stretch of a film

Each game's film is dev/clips/raw/<run>/<game folder>_<time>.mp4 with <same>.marks.tsv: "<second>\t<level>\t<source>\t<line>".
A clip starts `before` seconds ahead of the first mark (the n-th with `nth`) matching `start` and lasts `seconds`, or runs to
the first mark matching `end` after it (plus `after`), at most 90 seconds.
"""
import json
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
HOST, CLIENT = 'SPT', 'SPT_CoopTest'

# id, name, film, start, options
TABLES = {
    'show': [
        ('G11', 'kill_counter_and_markers', HOST, r'\[show\] Now Fighting, wave 1 of|\[show\] Now Fighting, wave 2 of', {'before': 2, 'seconds': 30}),
        ('G3', 'cameras_console', HOST, r'\[show\] G3: the cameras full screen', {'before': 1, 'end': r'\[show\] G3: console closed', 'after': 1}),
        ('G13', 'night_vision_thermal', HOST, r'\[show\] G13: picture', {'before': 2, 'seconds': 9}),
        ('G5', 'shutter_switch', HOST, r'\[show\] G5: the switch rolls', {'before': 1, 'end': r'\[show\] G5: and back up', 'after': 4}),
        ('G5b', 'shutter_takes_two_charges', HOST, r'The shutter at .* holds', {'before': 8, 'seconds': 25}),
        ('G4', 'motion_sensor_alarm', HOST, r'\[siege\] Alarm \(', {'before': 4, 'seconds': 14}),
        ('G7', 'sentry_fires', HOST, r'Sentry 1 fired its first round', {'before': 3, 'seconds': 22}),
        ('G7b', 'sentry_kill', HOST, r"A sentry's kill", {'before': 8, 'seconds': 14}),
        ('D1', 'scout', HOST, r"A scout's come in", {'before': 2, 'end': r"The scout's back|The scout didn't come back", 'after': 4}),
        ('D2', 'flashbang', HOST, r'A flashbang through the breach', {'before': 6, 'seconds': 16}),
        ('D3', 'suppressing_fire', HOST, r'are suppressing', {'before': 4, 'seconds': 18}),
        ('D4', 'second_way_in', HOST, r"Banner 'THEY'RE COMING FROM TWO SIDES'", {'before': 3, 'seconds': 25}),
        ('D5', 'fall_back_regroup', HOST, r"They're falling back to regroup", {'before': 2, 'seconds': 26}),
        ('D6', 'saboteur', HOST, r'is going for the generator|A camera at .* is out', {'before': 3, 'seconds': 25}),
        ('D7', 'stolen_gun_carrier', HOST, r'on his back', {'before': 2, 'end': r'\[show\] F5: the carrier shot', 'after': 5}),
        ('D8', 'reinforcements', HOST, r'Reinforcements: ', {'before': 3, 'seconds': 22}),
        ('E1', 'smoke', HOST, r'The smoke floods the hideout', {'before': 4, 'seconds': 28}),
        ('E2', 'power_surge_breaker', HOST, r'A power surge', {'before': 3, 'end': r'\[show\] E2: lights back', 'after': 3}),
        ('E3', 'silent_infiltration', HOST, r'slipping in during the break', {'before': 4, 'seconds': 25}),
        ('E4', 'tunnel_cave_in', HOST, r'The tunnel wall caved in', {'before': 4, 'seconds': 20}),
        ('F3', 'thief', HOST, r'is going for your stash', {'before': 2, 'end': r'\[show\] F3: the thief shot', 'after': 5}),
        ('F4', 'prisoner', HOST, r'is giving up at', {'before': 4, 'seconds': 16}),
        ('F2', 'intel_center', HOST, r'INTELLIGENCE|Intelligence Center|marker.saboteurIntel', {'before': 4, 'seconds': 20}),
        ('G6', 'power_cut_emergency_battery', HOST, r'They cut the power', {'before': 3, 'seconds': 25}),
        ('G10', 'rebuild', HOST, r'\[show\] G10|is rebuilt', {'before': 3, 'seconds': 12}),
        ('H1', 'after_action_report', HOST, r'Showing what they took', {'before': 1, 'seconds': 9}),
        ('H1b', 'end_of_raid_screens', HOST, r'On SessionResult|after-action|Siege report', {'before': 2, 'seconds': 40}),
    ],
}


TABLES['show1'] = TABLES['show']   # the first showcase run, kept
TABLES['show2'] = TABLES['show']   # the second, with the thief and tactics fixed
TABLES['hideout'] = [
    ('A1', 'threat_board', HOST, r'\[show\] A1: the threat board, open', {'before': 1, 'end': r'\[show\] A1: the threat board, closed', 'after': 1}),
    ('B1', 'settings', HOST, r"\[show\] B1: F12's settings", {'before': 1, 'end': r'\[show\] B1: settings closed', 'after': 1}),
    ('C1', 'siege_areas_in_the_bar', HOST, r"\[test\] The hideout's screen is up", {'before': 1, 'seconds': 45}),
    ('C2', 'surveillance_build', HOST, r'\[test\] Building area', {'before': 2, 'end': r'The profile says after', 'after': 4}),
    ('C8', 'sentry_arc', HOST, r'\[show\] C8:', {'before': 1, 'seconds': 9}),
    ('C4', 'shutter_switch_hideout', HOST, r"\[show\] C4: a shutter's switch", {'before': 1, 'end': r'\[show\] C5:', 'after': 0}),
    ('C5', 'monitor_live', HOST, r'\[show\] C5: a monitor', {'before': 1, 'seconds': 17}),
    ('C7', 'security_station', HOST, r'\[show\] C7:', {'before': 1, 'seconds': 10}),
    ('H3', 'front_door_repair', HOST, r'\[show\] H3:', {'before': 1, 'seconds': 10}),
    ('C6', 'defences_tab', HOST, r'\[show\] C6: decor mode', {'before': 1, 'end': r'\[show\] C6: decor mode shut', 'after': 1}),
]
TABLES['modes'] = [
    ('A2', 'decline', HOST, r'\[show\] A2: Decline pressed: are you sure', {'before': 3, 'end': r'\[show\] A2: Hideout Raided, NEXT', 'after': 2}),
    ('A3', 'practice', HOST, r'\[show\] A3: launching practice', {'before': 1, 'seconds': 20}),
    ('B2', 'countdown_hidden', HOST, r'\[show\] Now Intermission, wave 2 of', {'before': 1, 'seconds': 15}),
    ('A3b', 'practice_report', HOST, r'Showing what they took', {'before': 1, 'seconds': 15, 'nth': 2}),
    ('A4', 'endless', HOST, r'\[show\] A4: launching endless', {'before': 1, 'seconds': 15}),
    ('A4b', 'endless_leave_f10', HOST, r'\[show\] A4: F10 in the break', {'before': 8, 'seconds': 22}),
    ('A4c', 'endless_report', HOST, r'Showing what they took', {'before': 1, 'seconds': 15, 'nth': 3}),
    ('H4', 'threat_board_history', HOST, r'\[show\] A1: the threat board, open', {'before': 1, 'seconds': 13, 'last': True}),
]
TABLES['decline'] = [
    ('A2', 'decline', HOST, r'\[show\] A2: Decline pressed: are you sure', {'before': 3, 'end': r'\[show\] A2: Hideout Raided, NEXT', 'after': 2}),
    ('H4', 'threat_board_after', HOST, r'\[show\] A1: the threat board, open', {'before': 1, 'seconds': 13, 'last': True}),
]
TABLES['coop'] = [
    ('I1', 'friend_joins', CLIENT, r'\[show\] Now (Prep|Cinematic)', {'before': 2, 'seconds': 30}),
    ('I2', 'kill_counter_host', HOST, r'\[show\] Now Fighting, wave 1 of', {'before': 1, 'seconds': 25}),
    ('I2b', 'kill_counter_client', CLIENT, r'\[show\] Now Fighting, wave 1 of', {'before': 1, 'seconds': 25}),
    ('I3', 'down_watching_cameras', CLIENT, r'^Dying\.', {'before': 2, 'seconds': 45}),
    ('G3', 'cameras_console', HOST, r'\[show\] G3: the cameras full screen', {'before': 1, 'end': r'\[show\] G3: console closed', 'after': 1}),
    ('G13', 'night_vision_thermal', HOST, r'\[show\] G13: picture', {'before': 2, 'seconds': 9}),
    ('G6', 'power_cut_emergency_battery', HOST, r'They cut the power', {'before': 3, 'seconds': 30}),
    ('G9', 'breach_detection', HOST, r"Banner '(NEXT|THIS) WAVE|Banner 'THEY'LL COME", {'before': 2, 'seconds': 10}),
    ('G9b', 'intrusion_alarm', HOST, r'The intrusion alarm', {'before': 3, 'seconds': 12}),
    ('G10', 'rebuild', HOST, r'\[show\] G10|is rebuilt', {'before': 4, 'seconds': 12}),
    ('D6', 'saboteur', HOST, r'is going for the generator|A camera at .* is out', {'before': 3, 'seconds': 25}),
    ('F2', 'intel_center', HOST, r'is going for the Intelligence Center', {'before': 3, 'seconds': 25}),
    ('F3', 'thief', HOST, r'is going for your stash', {'before': 2, 'end': r'\[show\] F3: the thief shot', 'after': 5}),
    ('D7', 'stolen_gun_carrier', HOST, r'on his back', {'before': 2, 'end': r'\[show\] F5: the carrier shot', 'after': 5}),
    ('H2', 'defeat_overrun', HOST, r"The defeat screen's up|Showing what they took", {'before': 2, 'seconds': 15}),
    ('H3', 'front_door_repair', HOST, r'\[show\] H3:', {'before': 1, 'seconds': 10}),
    ('C7', 'security_station_repairs', HOST, r'\[show\] C7:', {'before': 1, 'seconds': 10}),
]
TABLES['radio'] = [
    ('J2', 'radio_first_call', HOST, r'Radio:', {'before': 2, 'seconds': 14}),
    ('J2b', 'radio_countdown', HOST, r'Radio:', {'before': 2, 'seconds': 12, 'nth': 2}),
    ('J2c', 'radio_break_in_signal_lost', HOST, r'Radio: .*Signal lost', {'before': 14, 'seconds': 20}),
    ('J1', 'raided_while_out', HOST, r"The defeat screen's up|Showing what they took", {'before': 2, 'seconds': 15}),
]
TABLES['coop1'] = TABLES['coop']   # the first co-op run (host down a wave early), kept
TABLES['sharedstart'] = [
    ('A6', 'shared_button', HOST, r'\[test\] Pressing SHARED HIDEOUT', {'before': 5, 'seconds': 7}),
    ('K1', 'how_it_starts', HOST, r'\[test\] Pressing SHARED HIDEOUT', {'before': 1, 'end': r'start was asked', 'after': 4}),
    ('K2', 'copy_going_in', HOST, r'start was asked', {'before': 1, 'end': r'In the shared hideout after', 'after': 8}),
    ('K3', 'second_one_in', CLIENT, r'has started the shared hideout', {'before': 1, 'end': r'In the shared hideout after', 'after': 8}),
    ('K4', 'seeing_each_other', HOST, r' seen after ', {'before': 12, 'seconds': 18}),
    ('K4b', 'seeing_each_other_two', CLIENT, r' seen after ', {'before': 12, 'seconds': 18}),
    ('K5', 'decor_lock', HOST, r'Lock: opening decor mode', {'before': 1, 'seconds': 12}),
    ('K6', 'leaving', HOST, r'Leaving the shared hideout', {'before': 1, 'seconds': 25}),
]
TABLES['sharedsiege'] = [
    ('K7', 'shared_invaded', HOST, r'The shared hideout is invaded', {'before': 2, 'seconds': 25}),
    ('K7b', 'joining_the_defence', CLIENT, r'Joining the defence', {'before': 2, 'seconds': 30}),
    ('K7c', 'shared_siege_host', HOST, r'\[show\] Now Fighting, wave 1 of', {'before': 1, 'seconds': 30}),
    ('K7d', 'shared_siege_client', CLIENT, r'\[show\] Now Fighting, wave 1 of', {'before': 1, 'seconds': 30}),
    ('K7e', 'shared_won', HOST, r'\[show\] Now Won', {'before': 3, 'seconds': 15}),
]


def ffmpeg():
    import imageio_ffmpeg
    return imageio_ffmpeg.get_ffmpeg_exe()


def films(run):
    raw = os.path.join(ROOT, 'dev', 'clips', 'raw', run)
    out = {}
    for f in sorted(os.listdir(raw)):
        if not f.endswith('.mp4'):
            continue
        key = f.rsplit('_', 1)[0]
        marks = []
        tsv = os.path.join(raw, f[:-4] + '.marks.tsv')
        if os.path.exists(tsv):
            for line in open(tsv, encoding='utf-8', errors='replace'):
                parts = line.rstrip('\n').split('\t', 3)
                if len(parts) == 4:
                    try:
                        marks.append((float(parts[0]), parts[3]))
                    except ValueError:
                        pass
        out.setdefault(key, []).append((os.path.join(raw, f), marks))
    return out


def find(marks, pattern, after=-1.0, nth=1):
    rx = re.compile(pattern)
    n = 0
    for t, line in marks:
        if t > after and rx.search(line):
            n += 1
            if n == nth:
                return t, line
    return None, None


def flip(src):
    return ['-vf', 'vflip'] if os.path.exists(src[:-4] + '.flipped') else []


def cut(src, start, seconds, dst):
    start = max(0.0, start)
    subprocess.run([ffmpeg(), '-hide_banner', '-loglevel', 'error', '-y', '-ss', '%.2f' % start, '-i', src, '-t', '%.2f' % seconds] + flip(src) + [
                    '-c:v', 'libx264', '-preset', 'veryfast', '-crf', '23', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-an', dst], check=True)


def sheet(src, start, seconds, dst, frames=6):
    start = max(0.0, start)
    rate = frames / max(seconds, 1.0)
    subprocess.run([ffmpeg(), '-hide_banner', '-loglevel', 'error', '-y', '-ss', '%.2f' % start, '-i', src, '-t', '%.2f' % seconds,
                    '-vf', ('vflip,' if flip(src) else '') + 'fps=%.4f,scale=640:-1,tile=3x2' % rate, '-frames:v', '1', '-q:v', '4', dst], check=True)


def main():
    run = sys.argv[1]
    all_films = films(run)
    if len(sys.argv) > 3 and sys.argv[2] == '--find':
        for key, entries in all_films.items():
            for path, marks in entries:
                rx = re.compile(sys.argv[3])
                for t, line in marks:
                    if rx.search(line):
                        print('%s %8.1f  %s' % (key, t, line[:200]))
        return
    if len(sys.argv) > 6 and sys.argv[2] == '--sheet':
        path = all_films[sys.argv[3]][0][0]
        sheet(path, float(sys.argv[4]), float(sys.argv[5]), sys.argv[6])
        return
    out_dir = os.path.join(ROOT, 'dev', 'clips', run)
    os.makedirs(out_dir, exist_ok=True)
    found = []
    for item in TABLES.get(run, []):
        cid, name, key, start = item[:4]
        o = item[4] if len(item) > 4 else {}
        if key not in all_films:
            print('%s: no film for %s' % (cid, key))
            continue
        path, marks = all_films[key][o.get('film', 0)]
        t, line = find(marks, start, o.get('from', -1.0), o.get('nth', 1))
        if o.get('last'):
            n = 1
            while True:
                tn, ln = find(marks, start, o.get('from', -1.0), n + 1)
                if tn is None:
                    break
                t, line, n = tn, ln, n + 1
        if t is None:
            print('%-4s %-28s not found (%s)' % (cid, name, start))
            found.append({'id': cid, 'name': name, 'found': False})
            continue
        begin = t - o.get('before', 3.0)
        length = o.get('seconds', 20.0)
        if 'end' in o:
            te, _ = find(marks, o['end'], t)
            if te is not None:
                length = te - begin + o.get('after', 3.0)
        length = min(max(length, 4.0), 90.0)
        base = os.path.join(out_dir, '%s_%s' % (cid, name))
        cut(path, begin, length, base + '.mp4')
        sheet(path, begin, length, base + '.jpg')
        print('%-4s %-28s %6.1f s at %7.1f  %s' % (cid, name, length, begin, line[:110]))
        found.append({'id': cid, 'name': name, 'found': True, 'start': begin, 'seconds': length, 'mark': line[:200], 'film': os.path.basename(path)})
    json.dump(found, open(os.path.join(out_dir, 'clips.json'), 'w'), indent=1)


if __name__ == '__main__':
    main()
