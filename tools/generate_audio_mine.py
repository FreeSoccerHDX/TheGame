"""Generates the sound effects of the mine (0.13) procedurally.

Usage:  python -I tools/generate_audio_mine.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/mine_inside_1..3.wav  muffled pick knocks on rock deep inside the tunnel (low-passed, cave reverb)
  sfx/mine_door.wav         a worker goes in or comes out: steps on gravel, a creaking timber frame
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS (the game plays them quietly, see AudioManager Mix). Uses the
helpers of tools/generate_audio.py. Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def mine_inside(seed):
    """Two or three pick strikes on rock, far inside: dull, low-passed, with a long dark cave tail."""
    rng = np.random.default_rng(seed)
    n = ga.secs(1.4)
    x = np.zeros(n)
    t = 0.02
    for k in range(int(rng.integers(2, 4))):
        amp = rng.uniform(0.7, 1.0)
        f0 = rng.uniform(1300, 1900)
        # metal tip on stone: short inharmonic ring and a crack of grit
        x += ga.modal(n, SR, t, [f0, f0 * 1.63, f0 * 2.71], [0.035, 0.02, 0.01], [1.0, 0.5, 0.3], rng) * 0.55 * amp
        x += ga.band_noise(rng, n, SR, 400, 5000) * ga.decay_env(n, SR, t, 0.012, 0.0005) * 0.9 * amp
        # the rock body
        x += ga.modal(n, SR, t, [160, 310], [0.05, 0.03], [1.0, 0.5], rng) * 0.5 * amp
        # a few falling chips
        for _ in range(3):
            c = t + rng.uniform(0.05, 0.2)
            x += ga.band_noise(rng, n, SR, 800, 4000) * ga.decay_env(n, SR, c, 0.006, 0.0005) * 0.2 * amp
        t += rng.uniform(0.32, 0.45)
    x = ga.spectral(x, SR, ga.lowpass(1100, 2))  # through the rock: muffled
    x = ga.reverb(x, rng, SR, 1.1, 0.9, 0.5, 0.45, predelay=0.03)
    return ga.finish(x, fade_out=0.25)


def mine_door(seed=5300):
    """Steps on gravel at the portal and a short creak of the timber frame."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.9)
    x = np.zeros(n)
    t = 0.03
    for k in range(3):
        amp = 0.8 * (0.85 ** k)
        x += ga.band_noise(rng, n, SR, 300, 5000) * ga.bump(n, SR, t, 0.01, 0.07) * 0.6 * amp
        x += ga.modal(n, SR, t, [110, 220], [0.03, 0.015], [1.0, 0.4], rng) * 0.4 * amp
        for _ in range(5):
            c = t + rng.uniform(0.0, 0.06)
            x += ga.band_noise(rng, n, SR, 1500, 7000) * ga.decay_env(n, SR, c, 0.004, 0.0003) * 0.15 * amp
        t += rng.uniform(0.22, 0.28)
    creak = ga.glide(n, SR, 0.15, 330, 250, 0.3, 0.12, 0.25)
    rough = 1.0 + 0.5 * np.sign(np.sin(ga.TAU * 31 * ga.axis(n, SR)))
    x += creak * rough * 0.35
    x = ga.spectral(x, SR, ga.lowpass(6000, 2))
    x = ga.reverb(x, rng, SR, 0.5, 0.5, 0.3, 0.2)
    return ga.finish(x, fade_out=0.08)


def main():
    sounds = [(f"mine_inside_{i + 1}", (lambda s: (lambda: mine_inside(s)))(5100 + i)) for i in range(3)]
    sounds.append(("mine_door", mine_door))
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
