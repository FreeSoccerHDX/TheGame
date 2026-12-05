"""Generates the quiet field care sounds of 0.13 (a farmer tends the growing grain) procedurally,
with the helpers of tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_fieldcare.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/tend_water.wav   a soft trickle of water from a can onto soil, a few drops at the end (~1.4 s)
  sfx/tend_weed.wav    weeds plucked out of the ground: a small rip of roots, crumbs of soil, a leaf rustle (~0.5 s)
  sfx/tend_loosen.wav  a hoe scraping through soft earth (~0.6 s)
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS (the mix level in AudioManager keeps them quiet), fixed seeds
(byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, band_noise, bandpass, bump, decay_env, finish, glide, grains, lowpass, reverb, secs, spectral, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def tend_water(seed=6100):
    """A gentle trickle: band noise with a slow wobble, many tiny bubbly pings, a few drops at the end."""
    rng = np.random.default_rng(seed)
    n = secs(1.4)
    x = np.zeros(n)
    t = np.arange(n) / SR
    flow = band_noise(rng, n, SR, 600, 5000, order=2)
    wobble = 1.0 + 0.25 * np.sin(2 * math.pi * 5.3 * t) + 0.15 * np.sin(2 * math.pi * 8.9 * t + 1.0)
    x += flow * bump(n, SR, 0.02, 0.15, 1.05) * wobble * 0.35
    # bubbles / splashes on the soil: tiny rising pings
    k = 90
    times = rng.uniform(0.05, 1.1, k)
    for t0, a in zip(times, rng.uniform(0.03, 0.12, k)):
        f0 = rng.uniform(900, 2600)
        x += glide(n, SR, t0, f0, f0 * 1.6, 0.01, 0.012, a, attack=0.0005)
    # the last drops
    for t0 in (1.12, 1.21, 1.33):
        f0 = rng.uniform(1200, 1900)
        x += glide(n, SR, t0, f0, f0 * 1.8, 0.008, 0.015, 0.12, attack=0.0005)
    x = spectral(x, SR, bandpass(250, 7000, 2))
    x = reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.08)
    return finish(x, fade_out=0.08)


def tend_weed(seed=6200):
    """Plucking: a short tearing rip of roots, gritty soil crumbs falling, a leafy rustle."""
    rng = np.random.default_rng(seed)
    n = secs(0.5)
    x = np.zeros(n)
    soil = band_noise(rng, n, SR, 300, 4000, order=2)
    rip = band_noise(rng, n, SR, 1500, 7000, order=2)
    x += rip * bump(n, SR, 0.02, 0.02, 0.08) * 0.45
    k = 35
    t = 0.06 + rng.exponential(0.05, k)
    grains(x, rng, SR, t, rng.uniform(0.04, 0.14, k), 1200, 4500, 0.0003, 0.0012, soil, 0.6)
    leaves = band_noise(rng, n, SR, 2500, 9000, order=2)
    x += leaves * bump(n, SR, 0.08, 0.05, 0.25) * 0.12
    x = spectral(x, SR, lowpass(8000, 2))
    x = reverb(x, rng, SR, 0.25, 0.2, 0.12, 0.08)
    return finish(x)


def tend_loosen(seed=6300):
    """A hoe drawn through soft earth: a dull thud, then a gritty scrape that fades out."""
    rng = np.random.default_rng(seed)
    n = secs(0.62)
    x = np.zeros(n)
    x += glide(n, SR, 0.01, 130, 85, 0.03, 0.05, 0.4, attack=0.003)
    soil = band_noise(rng, n, SR, 300, 3500, order=2)
    x += soil * bump(n, SR, 0.02, 0.04, 0.4) * 0.4
    k = 50
    t = rng.uniform(0.03, 0.42, k)
    grains(x, rng, SR, t, rng.uniform(0.03, 0.1, k), 1000, 4000, 0.0003, 0.001, soil, 0.5)
    x += soil * decay_env(n, SR, 0.01, 0.05, 0.003) * 0.25
    x = spectral(x, SR, lowpass(6500, 2))
    x = reverb(x, rng, SR, 0.25, 0.2, 0.12, 0.08)
    return finish(x)


def main():
    sfx = OUT / "sfx"
    for name, make in (("tend_water", tend_water), ("tend_weed", tend_weed), ("tend_loosen", tend_loosen)):
        x = make()
        write_wav(sfx / (name + ".wav"), x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
