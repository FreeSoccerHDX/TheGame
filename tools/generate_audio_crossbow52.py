"""Generates the sounds of the hero's crossbow (0.52) procedurally.

Usage:  python -I tools/generate_audio_crossbow52.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/crossbow_shot_1..3.wav  the nut lets go: a hard wooden knock, the short steel bow snaps, the bolt hisses away
  sfx/crossbow_span_1..2.wav  the crank spans it again: a ratchet clicks under growing tension and locks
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
    n = ga.secs(1.55)
    x = np.zeros(n)
    clicks = 13
    for i in range(clicks):
        u = i / (clicks - 1)
        at = 0.02 + 1.25 * u + rng.uniform(-0.008, 0.008)
        k = 1 + 0.25 * u + rng.uniform(-0.03, 0.03)
        x += ga.modal(n, SR, at, np.array([820, 1540, 2700]) * k, [0.018, 0.012, 0.008], [0.5, 0.35, 0.2], rng) * (0.5 + 0.3 * u)
        x += ga.band_noise(rng, n, SR, 1200, 6000) * ga.decay_env(n, SR, at, 0.005, 0.0004) * 0.25
    x += ga.band_noise(rng, n, SR, 180, 700) * ga.bump(n, SR, 0.02, 0.9, 1.25) * 0.12
    x += ga.modal(n, SR, 1.36, np.array([310, 640, 1180]), [0.05, 0.03, 0.02], [1.0, 0.6, 0.3], rng) * 0.9
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return ga.finish(x, fade_out=0.06)


def main():
    for name, fn, seed, count in (("crossbow_shot", crossbow_shot, 12000, 3), ("crossbow_span", crossbow_span, 12100, 2)):
        for i in range(count):
            x = fn(seed + i)
            ga.write_wav(OUT / "sfx" / f"{name}_{i + 1}.wav", x, SR)
            print(f"sfx/{name}_{i + 1}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
