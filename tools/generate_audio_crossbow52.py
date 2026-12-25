"""Generates the sounds of the hero's crossbow (0.52) procedurally.

Usage:  python -I tools/generate_audio_crossbow52.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/crossbow_shot_1..3.wav  the nut lets go: a hard wooden knock, the short steel bow snaps, the bolt hisses away
  sfx/crossbow_span_1..2.wav  the string is pulled up by hand in two heaves: the cord rubs, wood and bow creak higher and higher
  sfx/crossbow_click_1..2.wav the string snaps into the nut: a double metal click on wood
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def crossbow_shot(seed):
    rng = np.random.default_rng(seed)
    k = rng.uniform(0.92, 1.1)
    n = ga.secs(0.6)
    x = ga.modal(n, SR, 0.008, np.array([118, 236, 410, 760]) * k, [0.07, 0.05, 0.03, 0.015], [1.0, 0.7, 0.4, 0.2], rng)
    x += ga.modal(n, SR, 0.012, np.array([940, 1710, 2630]) * k, [0.05, 0.03, 0.02], [0.25, 0.16, 0.08], rng)
    x += ga.band_noise(rng, n, SR, 600, 5200) * ga.decay_env(n, SR, 0.008, 0.012, 0.0004) * 0.8
    x += ga.band_noise(rng, n, SR, 2200 * k, 8000) * ga.bump(n, SR, 0.03, 0.03, rng.uniform(0.11, 0.16)) * 0.35
    x = ga.reverb(x, rng, SR, 0.4, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.08)


def crossbow_span(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.85)
    t = np.arange(n) / SR
    x = np.zeros(n)
    # The hooks take hold of the string.
    x += ga.modal(n, SR, 0.015, np.array([520, 1130, 2100]), [0.025, 0.015, 0.01], [0.3, 0.2, 0.1], rng)
    # Two heaves of 0.3 s: the cord rubs over the wood.
    for start, strength in ((0.05, 0.7), (0.34, 1.0)):
        x += ga.band_noise(rng, n, SR, 500, 2600) * ga.bump(n, SR, start, 0.1, 0.2) * 0.22 * strength
    # The creak: short stick-slip knocks that follow closer and higher the further the bow bends.
    at = 0.07
    while at < 0.62:
        u = (at - 0.07) / 0.55
        k = (1 + 0.55 * u) * rng.uniform(0.96, 1.04)
        rest = 0.35 if 0.29 < at < 0.36 else 1.0
        x += ga.modal(n, SR, at, np.array([240, 415, 890, 1420]) * k, [0.03, 0.022, 0.012, 0.008], [0.6, 0.5, 0.3, 0.15], rng) * (0.3 + 0.5 * u) * rest
        at += rng.uniform(0.8, 1.2) * (0.036 - 0.02 * u)
    # The string sings faintly under the tension.
    x += np.sin(2 * np.pi * (150 * t + 110 * t * t)) * ga.bump(n, SR, 0.05, 0.5, 0.2) * 0.07
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return ga.finish(x, fade_out=0.08)


def crossbow_click(seed):
    rng = np.random.default_rng(seed)
    k = rng.uniform(0.95, 1.06)
    n = ga.secs(0.35)
    x = np.zeros(n)
    for at, strength in ((0.006, 0.55), (0.045, 1.0)):
        x += ga.modal(n, SR, at, np.array([1450, 2380, 3900]) * k, [0.022, 0.014, 0.008], [0.5, 0.35, 0.2], rng) * strength
        x += ga.band_noise(rng, n, SR, 1500, 7000) * ga.decay_env(n, SR, at, 0.004, 0.0003) * 0.3 * strength
    x += ga.modal(n, SR, 0.047, np.array([260, 540, 980]) * k, [0.05, 0.03, 0.018], [0.9, 0.5, 0.3], rng) * 0.8
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return ga.finish(x, fade_out=0.06)


def main():
    for name, fn, seed, count in (("crossbow_shot", crossbow_shot, 12000, 3), ("crossbow_span", crossbow_span, 12100, 2), ("crossbow_click", crossbow_click, 12200, 2)):
        for i in range(count):
            x = fn(seed + i)
            ga.write_wav(OUT / "sfx" / f"{name}_{i + 1}.wav", x, SR)
            print(f"sfx/{name}_{i + 1}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
