"""Build test fixtures from the augment spikes.

Sub-commands:
  frames <scratch>   masked card-screen PNGs and tests/fixtures/frames/frames.json
  replay <scratch>   per-frame card metrics of the 43 logged picks, tests/fixtures/screens/replay.json

  strips <scratch>   name strips of the 43 logged picks, tests/fixtures/strips/*.png and strips.json

<scratch> is the folder holding aug_spike/ and aug_spike2/. Fixtures carry card regions only
(everything outside the card rectangles is black): no HUD, chat or player names.
"""
import json
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image

REPO = Path(__file__).resolve().parents[2]
W, H = 1920, 1080
FPS = 10
LAYOUTS = {3: [590, 960, 1330], 4: [405, 775, 1145, 1515]}
CARD_TOP, CARD_BOTTOM, HALF = 194, 718, 162

# Same math as aug_spike2/analyze.py.


def gold_fraction(card):
    r, g, b = (card[..., i].astype(np.int16) for i in range(3))
    return float(((r > 170) & (g > 120) & (b < 110) & (r - b > 80)).mean())


def border(card_gray):
    ring = np.concatenate([card_gray[:12].ravel(), card_gray[-12:].ravel(), card_gray[:, :12].ravel(), card_gray[:, -12:].ravel()])
    return float(ring.mean())


def content(card_gray):
    gx = np.abs(np.diff(card_gray, axis=1)).mean()
    gy = np.abs(np.diff(card_gray, axis=0)).mean()
    return float(gx + gy)


def frames(recording, start, duration):
    cmd = ['ffmpeg', '-hide_banner', '-v', 'error', '-nostdin', '-ss', f'{start:.3f}', '-t', f'{duration:.3f}',
           '-i', recording, '-an', '-vf', f'fps={FPS}', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-']
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    n = len(raw) // (W * H * 3)
    return np.frombuffer(raw[:n * W * H * 3], np.uint8).reshape(n, H, W, 3)


def mask(frame, layout):
    out = np.zeros_like(frame)
    for cx in LAYOUTS[layout]:
        out[CARD_TOP:CARD_BOTTOM, cx - HALF:cx + HALF] = frame[CARD_TOP:CARD_BOTTOM, cx - HALF:cx + HALF]
    return out


def measure(frame, layout):
    gray = frame.astype(np.float32) @ np.array([0.299, 0.587, 0.114], np.float32)
    slots = []
    for cx in LAYOUTS[layout]:
        card = frame[CARD_TOP:CARD_BOTTOM, cx - HALF:cx + HALF]
        inner = gray[CARD_TOP + 60:CARD_BOTTOM - 60, cx - HALF + 30:cx + HALF - 30]
        slots.append({'gold': round(gold_fraction(card), 5), 'content': round(content(inner), 4),
                      'border': round(border(gray[CARD_TOP:CARD_BOTTOM, cx - HALF:cx + HALF]), 3)})
    return slots


# spike-1 name -> (spike-2 key, layout, also close/next frames)
SCREENS = {
    '5695819464_1': ('5695819464_284', 3, True),
    '5695819464_2': ('5695819464_486', 3, False),
    '5694857207_0': ('5694857207_37', 4, True),
    '5694857207_1': ('5694857207_360', 4, False),
}


def cmd_frames(scratch):
    scratch = Path(scratch)
    features = {r['key']: r for r in json.loads((scratch / 'aug_spike2' / 'features.json').read_text(encoding='utf-8'))}
    out_dir = REPO / 'tests' / 'fixtures' / 'frames'
    out_dir.mkdir(parents=True, exist_ok=True)
    entries = []

    def save(name, frame, layout):
        masked = mask(frame, layout)
        Image.fromarray(masked).save(out_dir / name, optimize=True)
        entries.append({'file': name, 'layout': layout, 'slots': measure(masked, layout)})

    for name, (key, layout, extra) in SCREENS.items():
        up = np.asarray(Image.open(scratch / 'aug_spike' / 'frames' / f'{name}.png').convert('RGB'))
        assert up.shape == (H, W, 3), up.shape
        save(f'{name}_up.png', up, layout)
        if extra:
            feat = features[key]
            fr = frames(feat['recording'], feat['pick_source_time'] - 3.0, 4.5)
            save(f'{name}_close.png', fr[30], layout)
            save(f'{name}_next.png', fr[31], layout)
    (out_dir / 'frames.json').write_text(json.dumps(entries, indent=1), encoding='utf-8')
    print(f'wrote {len(entries)} fixtures to {out_dir}')


def cmd_replay(scratch):
    scratch = Path(scratch)
    features = json.loads((scratch / 'aug_spike2' / 'features.json').read_text(encoding='utf-8'))
    results = {r['key']: r for r in json.loads((scratch / 'aug_spike2' / 'result.json').read_text(encoding='utf-8'))}
    screens = []
    for f in features:
        r = results[f['key']]
        screens.append({
            'key': f['key'], 'layout': f['layout'], 'pick': f['pick'], 'slot': r['slot'], 'closeT': r['close_t'],
            'names': f['ocr_names_spike1'],
            # Metrics only (no images, no brightness): the tracker needs gold, content and border.
            'frames': [{'t': fr['t'], 'slots': [{'gold': s['gold'], 'content': s['content'], 'border': s['border']} for s in fr['slots']]}
                       for fr in f['frames']],
        })
    out_dir = REPO / 'tests' / 'fixtures' / 'screens'
    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / 'replay.json').write_text(json.dumps(screens, separators=(',', ':')), encoding='utf-8')
    print(f'wrote {len(screens)} screens to {out_dir / "replay.json"}')


def cmd_strips(scratch):
    scratch = Path(scratch)
    results = json.loads((scratch / 'aug_spike2' / 'result.json').read_text(encoding='utf-8'))
    out_dir = REPO / 'tests' / 'fixtures' / 'strips'
    out_dir.mkdir(parents=True, exist_ok=True)
    entries = []
    for r in results:
        key = r['key']
        with np.load(scratch / 'aug_spike2' / f'cache_{key}.npz') as z:
            strips = z['strips']  # (frames, slots, 41, 320, 3) RGB, frame i at t = -3.0 + i * 0.1
        strip = strips[round((r['read_t'] + 3.0) * FPS), r['slot']]
        assert strip.shape == (41, 320, 3), strip.shape
        Image.fromarray(strip).save(out_dir / f'{key}.png', optimize=True)
        entries.append({'file': f'{key}.png', 'layout': r['layout'], 'slot': r['slot'], 'pick': r['pick']})
    (out_dir / 'strips.json').write_text(json.dumps(entries, indent=1), encoding='utf-8')
    print(f'wrote {len(entries)} strips to {out_dir}')


def main():
    if len(sys.argv) >= 3 and sys.argv[1] == 'frames':
        cmd_frames(sys.argv[2])
    elif len(sys.argv) >= 3 and sys.argv[1] == 'replay':
        cmd_replay(sys.argv[2])
    elif len(sys.argv) >= 3 and sys.argv[1] == 'strips':
        cmd_strips(sys.argv[2])
    else:
        sys.exit(__doc__)


if __name__ == '__main__':
    main()
