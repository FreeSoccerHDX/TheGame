"""Generates the construction sounds (0.13) procedurally.

Usage:  python -I tools/generate_audio_construction.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/build_hit_1..5.wav  one hit of work on a construction site: hammer on a nail / board
                          (variants 1-3), a short saw stroke (4) and a mallet on a beam (5)
  sfx/build_done.wav      a site is finished: two firm mallet knocks and a bright wooden chime
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py (same
synthesis, reverb and finishing). Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def hammer(seed, body, ring, bright):
    """Hammer on a nail in a board: metallic click, short nail ring, wooden board body."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.42)
    x = np.zeros(n)
    t0 = 0.005
    x += ga.band_noise(rng, n, SR, 2500, 10000) * ga.decay_env(n, SR, t0, 0.0025, 0.0002) * 0.55 * bright
    x += ga.modal(n, SR, t0, [ring, ring * 2.76, ring * 5.4], [0.045, 0.02, 0.008], [0.35, 0.2, 0.08], rng)
    x += ga.modal(n, SR, t0, [body, body * 2.1, body * 3.6], [0.05, 0.025, 0.012], [1.0, 0.5, 0.22], rng) * 0.9
    x += ga.band_noise(rng, n, SR, 150, 1200) * ga.decay_env(n, SR, t0, 0.012, 0.0008) * 0.35
    x = ga.spectral(x, SR, ga.lowpass(11000, 2))
    x = ga.reverb(x, rng, SR, 0.35, 0.35, 0.22, 0.14)
    return ga.finish(x, fade_out=0.05)


def saw_stroke(seed=5140):
    """One push of a hand saw: band noise with a rasping tooth rate, swelling and fading."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.45)
    t = ga.axis(n, SR)
    env = ga.bump(n, SR, 0.01, 0.12, 0.28)
    teeth = 0.55 + 0.45 * np.abs(np.sin(ga.TAU * (95 + 40 * t) * t))
    x = ga.band_noise(rng, n, SR, 1100, 3800) * env * teeth * 0.8  # 0.49: duller, it stuck out of the hammering
    x += ga.band_noise(rng, n, SR, 400, 1500) * env * 0.3
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.1)
    return ga.finish(x, fade_out=0.05)


def mallet(seed=5150):
    """Wooden mallet on a beam: dull, low knock."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.4)
    x = np.zeros(n)
    x += ga.modal(n, SR, 0.004, [180, 410, 690], [0.06, 0.03, 0.014], [1.0, 0.45, 0.2], rng)
    x += ga.band_noise(rng, n, SR, 300, 3000) * ga.decay_env(n, SR, 0.004, 0.006, 0.0005) * 0.4
    x = ga.spectral(x, SR, ga.lowpass(7000, 2))
    x = ga.reverb(x, rng, SR, 0.35, 0.4, 0.22, 0.16)
    return ga.finish(x, fade_out=0.05)


def build_done(seed=5200):
    """Finished: two firm knocks, then a rising three-note wooden chime (marimba-like)."""
    rng = np.random.default_rng(seed)
    n = ga.secs(1.3)
    x = np.zeros(n)
    for start, amp in ((0.0, 0.8), (0.16, 1.0)):
        x += ga.modal(n, SR, start + 0.004, [150, 345, 600], [0.07, 0.035, 0.015], [1.0, 0.45, 0.2], rng) * amp
        x += ga.band_noise(rng, n, SR, 400, 4000) * ga.decay_env(n, SR, start + 0.004, 0.006, 0.0005) * 0.35 * amp
    for i, m in enumerate((72, 76, 79)):
        f = ga.midi_hz(m)
        start = 0.38 + i * 0.11
        x += ga.modal(n, SR, start, [f, f * 3.9, f * 9.2], [0.35, 0.08, 0.02], [0.55, 0.12, 0.04], rng)
    x = ga.spectral(x, SR, ga.lowpass(9000, 2))
    x = ga.reverb(x, rng, SR, 0.8, 0.7, 0.45, 0.25)
    return ga.finish(x, fade_out=0.15)


def main():
    sounds = [
        ("build_hit_1", lambda: hammer(5110, 520, 2150, 1.0)),
        ("build_hit_2", lambda: hammer(5120, 610, 2480, 0.8)),
        ("build_hit_3", lambda: hammer(5130, 450, 1900, 1.2)),
        ("build_hit_4", saw_stroke),
        ("build_hit_5", mallet),
        ("build_done", build_done),
    ]
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
