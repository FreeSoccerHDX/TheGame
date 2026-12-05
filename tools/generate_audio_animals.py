"""Generates the animal sounds of 0.14 (animal husbandry: sheep on the pasture, hens in the coop) procedurally,
with the helpers of tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_animals.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/sheep_bleat_1..3.wav   a short "mäh": a buzzy voiced tone with fast tremolo and a falling pitch (~0.6-0.9 s)
  sfx/chicken_cluck_1..3.wav two to four soft clucks of a hen (~0.4-0.7 s)
The game plays them quietly and rarely (HerdView in src/World/HerdModels.cs, rate-limited by WorkSounds).
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS, fixed seeds (byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, axis, band_noise, bandpass, bump, finish, lowpass, reverb, secs, spectral, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"
TAU = 2 * math.pi


def voiced(f, n, harmonics=24):
    """A band-limited buzz (sawtooth-like sum of harmonics) following the per-sample pitch f."""
    phase = TAU * np.cumsum(f) / SR
    x = np.zeros(n)
    for k in range(1, harmonics + 1):
        x += np.sin(k * phase) / k * (np.max(f) * k < SR * 0.45)
    return x


def formants(x, bands):
    """Sum of band-passed copies of x: (lo, hi, gain) per formant."""
    out = np.zeros_like(x)
    for lo, hi, g in bands:
        out += spectral(x, SR, bandpass(lo, hi, 2)) * g
    return out


def bleat(seed, length, f0, drop, trem):
    """'Mäh': a nasal buzz with a quick onset, fast tremolo (the sheep's bleat), pitch falling at the end."""
    rng = np.random.default_rng(seed)
    n = secs(length)
    t = axis(n)
    f = f0 * (1 + 0.04 * np.sin(TAU * 5.5 * t)) * (1 - drop * np.clip((t - length * 0.45) / (length * 0.55), 0, 1))
    x = voiced(f, n)
    x *= 1 - 0.55 * (0.5 + 0.5 * np.sin(TAU * trem * t + rng.uniform(0, TAU)))  # the bleat's pulsing
    x = formants(x, [(500, 900, 1.0), (1000, 1500, 0.7), (2200, 3000, 0.35)])
    breath = band_noise(rng, n, SR, 800, 5000, order=2) * 0.06
    env = bump(n, SR, 0.0, 0.06, length - 0.06)
    # a short "m" at the start: muted, lower
    m_env = bump(n, SR, 0.0, 0.02, 0.08)
    x = (x + breath) * env + spectral(voiced(f * 0.98, n), SR, lowpass(400, 2)) * m_env * 0.4
    x = spectral(x, SR, lowpass(6000, 2))
    x = reverb(x, rng, SR, 0.4, 0.35, 0.2, 0.12)
    return finish(x)


def cluck(seed, times, f0):
    """Soft clucks: short voiced bursts with a sharp onset, each a little different."""
    rng = np.random.default_rng(seed)
    n = secs(times[-1] + 0.25)
    x = np.zeros(n)
    t = axis(n)
    for i, start in enumerate(times):
        dur = rng.uniform(0.06, 0.09)
        f = f0 * rng.uniform(0.9, 1.15) * (1 - 0.25 * np.clip((t - start) / dur, 0, 1))
        burst = voiced(f, n, harmonics=16)
        burst = formants(burst, [(700, 1300, 1.0), (1700, 2600, 0.5)])
        env = bump(n, SR, start, 0.006, dur)
        x += burst * env * (1.0 if i == 0 else rng.uniform(0.6, 0.9))
        x += band_noise(rng, n, SR, 1500, 6000, order=2) * bump(n, SR, start, 0.002, 0.02) * 0.05
    x = spectral(x, SR, lowpass(7000, 2))
    x = reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return finish(x)


def main():
    sfx = OUT / "sfx"
    sounds = [
        ("sheep_bleat_1", bleat(9101, 0.75, 330, 0.18, 21)),
        ("sheep_bleat_2", bleat(9102, 0.62, 380, 0.12, 24)),
        ("sheep_bleat_3", bleat(9103, 0.9, 290, 0.22, 19)),
        ("chicken_cluck_1", cluck(9201, [0.0, 0.16, 0.30], 420)),
        ("chicken_cluck_2", cluck(9202, [0.0, 0.14], 460)),
        ("chicken_cluck_3", cluck(9203, [0.0, 0.12, 0.25, 0.42], 400)),
    ]
    for name, x in sounds:
        write_wav(sfx / (name + ".wav"), x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
