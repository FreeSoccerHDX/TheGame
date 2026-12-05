"""Generates the forestry sounds of 0.13 (planting saplings, vanishing stumps) procedurally,
with the helpers of tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_forestry.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/plant.wav         two spade stabs into soft earth, a pat of the soil and a rustle of leaves (~0.9 s)
  sfx/stump_vanish.wav  a soft crumble of old wood settling into the ground (~0.7 s, quiet)
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS, fixed seeds (byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, band_noise, bump, decay_env, finish, glide, grains, lowpass, reverb, secs, spectral, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def plant(seed=5100):
    """Spade into the earth twice (dull thud plus gritty soil), a pat with the hand, leaves rustling."""
    rng = np.random.default_rng(seed)
    n = secs(0.92)
    x = np.zeros(n)
    soil = band_noise(rng, n, SR, 250, 3500, order=2)
    for start, amp in ((0.01, 1.0), (0.26, 0.8)):
        x += glide(n, SR, start, 140, 80, 0.03, 0.05, 0.55 * amp, attack=0.003)
        x += soil * decay_env(n, SR, start, 0.06, 0.004) * 0.5 * amp
        k = 40
        t = start + rng.exponential(0.035, k)
        grains(x, rng, SR, t, rng.uniform(0.05, 0.18, k) * amp, 1500, 5000, 0.0003, 0.0012, soil, 0.5)
    # pat the soil: two soft low bumps
    for start in (0.55, 0.66):
        x += glide(n, SR, start, 110, 90, 0.02, 0.04, 0.3, attack=0.006)
        x += soil * bump(n, SR, start, 0.005, 0.05) * 0.12
    # leaves: airy high rustle
    leaves = band_noise(rng, n, SR, 2500, 9000, order=2)
    x += leaves * bump(n, SR, 0.62, 0.05, 0.18) * 0.1
    x = spectral(x, SR, lowpass(8000, 2))
    x = reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return finish(x)


def stump_vanish(seed=5200):
    """Old wood crumbling softly and settling: low rumble, a few dry crackles, a soft sigh of earth."""
    rng = np.random.default_rng(seed)
    n = secs(0.72)
    x = np.zeros(n)
    dust = band_noise(rng, n, SR, 150, 1500, order=2)
    x += dust * bump(n, SR, 0.0, 0.08, 0.35) * 0.5
    x += glide(n, SR, 0.02, 90, 55, 0.2, 0.15, 0.35, attack=0.02)
    k = 30
    t = rng.uniform(0.02, 0.45, k)
    crack = band_noise(rng, n, SR, 800, 4000, order=2)
    grains(x, rng, SR, t, rng.uniform(0.03, 0.12, k), 900, 3500, 0.0005, 0.002, crack, 0.6)
    x = spectral(x, SR, lowpass(5000, 2))
    x = reverb(x, rng, SR, 0.35, 0.3, 0.2, 0.12)
    return finish(x)


def main():
    sfx = OUT / "sfx"
    for name, make in (("plant", plant), ("stump_vanish", stump_vanish)):
        x = make()
        write_wav(sfx / (name + ".wav"), x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
