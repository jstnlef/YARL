"""Prepare disposable chart fixtures for Unity and the isolated YARL catalog."""
from pathlib import Path
import shutil
import struct
import sys


def delta(ticks):
    data = [ticks & 127]
    while ticks > 127:
        ticks >>= 7
        data.insert(0, 128 | (ticks & 127))
    return bytes(data)


def track(name, markers=(), events=()):
    # YARG's MIDI chart protocol encodes gameplay lanes and phrase boundaries
    # as numeric markers. One second is 960 ticks at 480 PPQ and 120 BPM.
    rows = list(events)
    for start, lane, length in markers:
        rows.extend(((start, bytes([0x90, lane, 100])), (start + length, bytes([0x80, lane, 0]))))
    data = bytearray(b'\x00\xff\x03' + delta(len(name)) + name.encode('ascii'))
    previous = 0
    for tick, event in sorted(rows):
        data.extend(delta(tick - previous) + event)
        previous = tick
    data.extend(b'\x00\xff\x2f\x00')
    return b'MTrk' + struct.pack('>I', len(data)) + data


def fixture():
    # Identical two-lane chords on Expert and Hard. The middle chord is
    # inside the fill, the last one must still be scored after the fill.
    keys = [(1440, 120, 960)]
    for first in (96, 84):
        keys.extend((tick, lane, 30) for tick in (960, 1920, 2880) for lane in (first, first + 1))
    tracks = [
        track('TEMPO', events=[(0, b'\xff\x51\x03\x07\xa1\x20'), (0, b'\xff\x58\x04\x04\x02\x18\x08')]),
        track('EVENTS', events=[(1440, b'\xff\x01\x06[coda]'), (3840, b'\xff\x01\x05[end]')]),
        track('PART KEYS', keys),
        # Key 1 followed by a final glissando chord (keys 8 and 15).
        track('PART REAL_KEYS_X', [(960, 48, 30), (2880, 126, 120), (2880, 55, 30), (2880, 62, 30)]),
    ]
    for name in ('PART VOCALS', 'HARM1', 'HARM2'):
        # '#' is an unpitched syllable. Stagger the two harmony parts.
        start = 1920 if name == 'HARM2' else 960
        markers = [(720, 105, 2160), (start, 60, 720)]
        events = [(start, b'\xff\x05\x02x#')]
        if name == 'PART VOCALS':
            # A second, entirely censorable phrase changes both stats and the Expert reference.
            markers.extend([(3000, 105, 780), (3020, 104, 680), (3120, 60, 480)])
            events.extend([(0, b'\xff\x01\x14[CENSORSHIP_MARKERS]'), (3120, b'\xff\x05\x02y#')])
        tracks.append(track(name, markers, events))
    return b'MThd' + struct.pack('>IHHH', 6, 1, len(tracks), 480) + b''.join(tracks)


def prepare(root):
    charts = root / 'charts'
    shutil.copytree(Path(__file__).with_name('song'), charts / 'song')
    extra = charts / 'extended'
    extra.mkdir()
    (extra / 'song.ini').write_text('[song]\nname = Extended\nartist = Test Artist\nsong_length = 5000\n')
    (extra / 'notes.mid').write_bytes(fixture())
    for folder in charts.iterdir():
        (folder / 'song.ogg').touch()


if __name__ == '__main__':
    prepare(Path(sys.argv[1]))
