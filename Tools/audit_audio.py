"""Run from the project root with Python 3 and NumPy. Audits PCM16 before Unity import."""
import csv
import hashlib
import wave
from pathlib import Path

import numpy as np


def measure(path):
    with wave.open(str(path)) as stream:
        assert stream.getsampwidth() == 2, path
        rate = stream.getframerate()
        raw = stream.readframes(stream.getnframes())
        x = np.frombuffer(raw, '<i2').reshape(-1, stream.getnchannels()) / 32768.
    peak = np.max(abs(x))
    rms = np.sqrt(np.mean(x * x))
    mono = x.mean(axis=1)
    # One-millisecond windows, including 44.1 kHz recordings.
    starts = np.arange(0, len(mono), rate / 1000).astype(int)
    env = np.maximum.reduceat(abs(mono), starts)
    first, last = np.flatnonzero(env > env.max() * .032)[[0, -1]]
    attack = env.argmax() - first
    energy = np.cumsum(mono * mono)
    t5, t95 = np.searchsorted(energy, energy[-1] * np.array([.05, .95])) * 1000 / rate
    power = abs(np.fft.rfft(mono)) ** 2
    hz = np.fft.rfftfreq(len(mono), 1 / rate)
    centroid = np.average(hz, weights=power)
    dominant = hz[power.argmax()]
    brightness = power[hz > 4000].sum() / power.sum()
    peaks = sum(v > .32 * env.max() and v == max(env[max(0, i-8):i+9])
                for i, v in enumerate(env))
    return hashlib.sha256(raw).digest(), [
        rate, x.shape[1], round(len(x) * 1000 / rate), first, attack, last-first-attack,
        round(t95-t5), peaks, round(20*np.log10(peak), 1), round(20*np.log10(rms), 1),
        round(dominant), round(centroid), round(brightness*100),
    ]


def main():
    palette = Path('Assets/BrickShift/Resources/Audio/Palette.txt')
    roles = {}
    for line in palette.read_text().splitlines():
        cue, *names = line.split()
        assert names, cue
        for name in names:
            assigned = roles.setdefault(name, [])
            assert cue not in assigned, name
            assigned.append(cue)
    files = sorted([*Path('Assets').rglob('*.wav'), *Path('sounds_new').rglob('*.wav')])
    missing = roles.keys() - {p.stem for p in files}
    assert not missing, missing
    seen = {}
    with open('AudioAudit.csv', 'w', newline='', encoding='utf-8-sig') as output:
        writer = csv.writer(output, lineterminator='\n')
        writer.writerow(('path role duplicate rate channels ms onset_ms peak_after_onset_ms decay_ms '
                         'energy90_ms bursts peak_dBFS rms_dBFS dominant_Hz centroid_Hz above4k_pct').split())
        for path in files:
            digest, metrics = measure(path)
            role = 'Drive' if path.parent.name == 'Drive' else '|'.join(roles.get(path.stem, ['Reserve']))
            writer.writerow([path.as_posix(), role, seen.get(digest, ''), *metrics])
            seen[digest] = path.stem
    print(f'{len(files)} files, {len(seen)} unique PCM streams, {len(roles)} one-shots')


if __name__ == '__main__':
    main()
