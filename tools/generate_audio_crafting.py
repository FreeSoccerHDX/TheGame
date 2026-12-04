"""Generates the sound effect of handcrafting (roadmap stage 18) procedurally.

Usage:  python -I tools/generate_audio_crafting.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/craft_done.wav   mono 44.1 kHz 16-bit PCM, peak -1 dBFS
Uses the helpers of tools/generate_audio.py (same synthesis, reverb and finishing), so it fits
the other UI sounds. Fixed seed: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def craft_done(seed=3900):
    """A finished piece: two light wooden taps (the last strokes of work), then a warm
    rising three-note pluck (C6, E6, G6) – brighter than the pickup pop, softer than a bell."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.62)
    x = np.zeros(n)
    # wooden taps: a few short modes of a small hollow wooden body plus a click of noise
    for start, amp in ((0.003, 0.55), (0.085, 0.7)):
        x += ga.modal(n, SR, start, [620, 1380, 2290], [0.018, 0.010, 0.006], [1.0, 0.45, 0.2], rng) * amp
        x += ga.band_noise(rng, n, SR, 1500, 6000) * ga.decay_env(n, SR, start, 0.0015, 0.0002) * 0.25 * amp
    # rising pluck: soft attack, few harmonics, slightly longer last note
    for start, f, amp, tau in ((0.17, 1046.50, 0.42, 0.10), (0.235, 1318.51, 0.40, 0.11), (0.30, 1567.98, 0.46, 0.20)):
        for h, a, tk in ((1, 1.0, 1.0), (2, 0.16, 0.5), (3, 0.05, 0.3)):
            x += ga.tone(n, SR, start, f * h, tau * tk, amp * a, rng.uniform(0, ga.TAU), attack=0.002)
    x = ga.spectral(x, SR, ga.lowpass(7000, 2))
    x = ga.reverb(x, rng, SR, 0.35, 0.35, 0.22, 0.2)
    return ga.finish(x, fade_out=0.05)


def main():
    path = OUT / "sfx" / "craft_done.wav"
    x = craft_done()
    ga.write_wav(path, x, SR)
    print(f"sfx/craft_done.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
