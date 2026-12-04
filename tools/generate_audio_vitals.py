"""Generates the eating and drinking sounds of roadmap stage 19 (hunger and thirst) procedurally,
with the helpers of tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_vitals.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/eat.wav     a crisp bite and two soft chews (~0.75 s)
  sfx/drink.wav   two gulps with a little splash of water (~0.8 s)
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS, fixed seeds (byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, band_noise, bump, decay_env, finish, glide, grains, lowpass, reverb, secs, spectral, tone, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def eat(seed=4100):
    """Bite into something crisp (a burst of tiny cracks over a short crunch), then two muffled chews."""
    rng = np.random.default_rng(seed)
    n = secs(0.78)
    x = np.zeros(n)
    t0 = 0.004
    crunch = band_noise(rng, n, SR, 900, 6000, order=2)
    x += crunch * decay_env(n, SR, t0, 0.045, 0.002) * 0.55
    m = 70
    times = t0 + rng.exponential(0.03, m)
    grains(x, rng, SR, times, rng.uniform(0.08, 0.3, m) * np.exp(-(times - t0) / 0.05),
           1800, 7000, 0.0003, 0.0015, crunch, 0.6)
    # the jaw closing: a dull low knock
    x += glide(n, SR, t0, 210, 120, 0.02, 0.03, 0.35, attack=0.002)
    # two chews: soft, low-passed and with a few faint cracks each
    for start, amp in ((0.30, 0.42), (0.52, 0.3)):
        mush = band_noise(rng, n, SR, 200, 1800, order=2)
        x += mush * bump(n, SR, start, 0.025, 0.09) * amp
        k = 14
        ct = start + rng.uniform(0.0, 0.08, k)
        grains(x, rng, SR, ct, rng.uniform(0.02, 0.07, k) * amp, 1200, 4000, 0.0003, 0.001, mush, 0.5)
    x = spectral(x, SR, lowpass(9000, 2))
    x = reverb(x, rng, SR, 0.25, 0.2, 0.12, 0.1)
    return finish(x)


def drink(seed=4200):
    """Two gulps (a resonant 'glug' rising in pitch over a damp throat thump) and a little lapping water."""
    rng = np.random.default_rng(seed)
    n = secs(0.82)
    x = np.zeros(n)
    for start, f0, f1, amp in ((0.02, 240, 520, 1.0), (0.36, 220, 470, 0.85)):
        # throat: a short low thump
        x += glide(n, SR, start, 150, 90, 0.03, 0.05, 0.5 * amp, attack=0.004)
        # the glug: a bubble-like sine sweeping up, slightly damped
        x += glide(n, SR, start + 0.03, f0, f1, 0.04, 0.07, 0.55 * amp, attack=0.003)
        x += glide(n, SR, start + 0.05, f0 * 1.9, f1 * 1.8, 0.035, 0.045, 0.16 * amp, attack=0.003)
        # wet noise around the gulp
        wet = band_noise(rng, n, SR, 300, 2500, order=2)
        x += wet * bump(n, SR, start, 0.02, 0.12) * 0.12 * amp
    # lapping water: a few small bubbles and a soft splash at the start
    splash = band_noise(rng, n, SR, 600, 5000, order=2)
    x += splash * decay_env(n, SR, 0.0, 0.06, 0.008) * 0.08
    for _ in range(9):
        bt = rng.uniform(0.0, 0.7)
        f = math.exp(rng.uniform(math.log(500), math.log(1400)))
        x += tone(n, SR, bt, f, rng.uniform(0.008, 0.02), rng.uniform(0.03, 0.08), rng.uniform(0, 2 * math.pi), attack=0.002)
    x = spectral(x, SR, lowpass(7000, 2))
    x = reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.12)
    return finish(x)


def main():
    sfx = OUT / "sfx"
    for name, make in (("eat", eat), ("drink", drink)):
        x = make()
        write_wav(sfx / (name + ".wav"), x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
