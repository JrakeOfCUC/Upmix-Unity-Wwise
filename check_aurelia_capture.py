"""Check the 48 kHz stereo Wwise captures from HallPresetSmoke with Python 3.12+."""
from array import array
import math
from pathlib import Path
import sys
import wave


def read_capture(path):
    with wave.open(str(path), 'rb') as source:
        if source.getparams()[:3] != (2, 2, 48000):
            raise ValueError(f'{path} needs stereo 48 kHz 16-bit PCM')
        samples = array('h', source.readframes(source.getnframes()))
    if sys.byteorder != 'little':
        samples.byteswap()
    if not samples or max(map(abs, samples)) >= 32767:
        raise ValueError(f'Empty or clipped capture: {path}')
    onset = next((i // 2 for i, x in enumerate(samples) if abs(x) > 100), None)
    if onset is None or len(samples) < (onset + 96000) * 2:
        raise ValueError(f'Missing pulse or incomplete tail: {path}')
    return samples[2 * onset:2 * (onset + 96000)]


def peak(samples, start, end, channel=None):
    region = samples[start * 96:end * 96]
    return max(map(abs, region if channel is None else region[channel::2]))


def energy(samples):
    return sum(v * v for v in samples)


def check(directory):
    takes = {name: read_capture(directory / f'aurelia-{name}.wav')
             for name in ('full', 'dry', 'late', 'right', 'balcony', 'stage', 'bass', 'guitar', 'rear')}
    for name, samples in takes.items():
        direct = energy(samples[:96])
        peaks = [i for i in range(2, 85) if peak(samples, i, i + 1) > 3]
        levels = [round(10 * math.log10(e / direct), 2) if e else None
                  for e in (energy(samples[96:85 * 96]), energy(samples[86 * 96:]))]
        print(name, 'early bins (ms)', peaks, 'early and late energy (dB re direct)', levels)
    dry, late, full = (takes[name] for name in ('dry', 'late', 'full'))
    if peak(dry, 2, 2000) > 2 or peak(late, 2, 80) > 2:
        raise ValueError('Bypass leaked')
    for take in (late, full):
        if abs(peak(take, 0, 1) - peak(dry, 0, 1)) > 2:
            raise ValueError('Direct sound changed')
        if not peak(take, 100, 400) > peak(take, 800, 1100) > peak(take, 1600, 2000):
            raise ValueError('Missing or non-decaying reverb')
    for name, windows in (('full', [30, 36]), ('right', [25, 41]), ('balcony', [6, 14, 34])):
        for ms in windows:
            if peak(takes[name], ms, ms + 2) < 10:
                raise ValueError(f'Missing reflection near {ms} ms in {name}')
    right = takes['right']
    for ms, channel in ((25, 1), (41, 0)):
        if peak(right, ms, ms + 2, channel) <= 2 * peak(right, ms, ms + 2, 1 - channel):
            raise ValueError(f'Incorrect side-wall direction at {ms} ms')
    # The model microphone is at a different height and depth than fixed Hall B.
    stage = takes['stage']
    if min(peak(stage, 29, 31), peak(stage, 36, 38), peak(stage, 100, 400)) < 10:
        raise ValueError('Model stage lost ceiling, side-wall or diffuse returns')
    if peak(stage, 37, 38) <= peak(stage, 36, 37):
        raise ValueError('Model stage still using the fixed Hall B vocal position')
    # Same signal, same 7 m distance. Isolate range scaling, then rotate only the cabinet.
    bass, guitar, rear = (peak(takes[name], 0, 1) for name in ('bass', 'guitar', 'rear'))
    if not 1.35 < bass / guitar < 1.50 or not .37 < rear / guitar < .39:
        raise ValueError('Unexpected Wwise distance scaling or rear radiation')
    print(f'Bass vs guitar {20 * math.log10(bass/guitar):+.2f} dB, '
          f'guitar rear vs front {20 * math.log10(rear/guitar):+.2f} dB')


if __name__ == '__main__':
    check(Path(__file__).resolve().parent / 'WwiseUpmix/Logs')
