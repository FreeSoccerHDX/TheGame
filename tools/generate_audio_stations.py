"""Generates the chest sounds of roadmap stage 22 (storage) procedurally.

Usage:  python -I tools/generate_audio_stations.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/chest_open.wav    creaking hinge, then the lid knocking against its stop
  sfx/chest_close.wav   short swish, then the heavy lid closing with a wooden thud and the latch
mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py (same
synthesis, reverb and finishing), so they fit the other UI sounds. Fixed seeds: the output is
byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def creak(rng, n, start, length, f0, f1, amp):
    """A hinge creak: a sawtooth-like pulse train whose rate glides from f0 to f1, band-passed."""
    t = ga.axis(n, SR) - start
    inside = (t >= 0) & (t < length)
    rate = f0 + (f1 - f0) * np.clip(t / length, 0, 1) + 6 * np.sin(t * 40)
    phase = np.cumsum(np.where(inside, rate, 0.0)) / SR
    saw = (phase % 1.0) * 2 - 1
    pulses = np.where(inside, saw * np.exp(-((phase % 1.0) * 6)), 0.0)
    env = ga.bump(n, SR, start, length * 0.25, length * 0.75)
    x = pulses * env * amp
    return ga.spectral(x, SR, ga.bandpass(500, 3200, 2))


def wood_knock(rng, n, start, amp, low=1.0):
    """A hollow wooden body struck once: a few modes plus a short click of noise."""
    x = ga.modal(n, SR, start, [180 * low, 410 * low, 760, 1350], [0.06, 0.035, 0.02, 0.01], [1.0, 0.6, 0.35, 0.15], rng) * amp
    x += ga.band_noise(rng, n, SR, 800, 5000) * ga.decay_env(n, SR, start, 0.004, 0.0003) * 0.35 * amp
    return x


def chest_open(seed=4100):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.75)
    x = np.zeros(n)
    x += wood_knock(rng, n, 0.005, 0.35)             # latch lifts
    x += creak(rng, n, 0.06, 0.42, 260, 140, 0.55)   # hinge
    x += wood_knock(rng, n, 0.50, 0.75, low=0.9)     # lid hits its stop
    x = ga.spectral(x, SR, ga.lowpass(6500, 2))
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.16)
    return ga.finish(x, fade_out=0.05)


def chest_close(seed=4200):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.6)
    x = np.zeros(n)
    swish = ga.band_noise(rng, n, SR, 300, 2500) * ga.bump(n, SR, 0.0, 0.12, 0.08) * 0.12
    x += swish
    x += wood_knock(rng, n, 0.2, 1.0, low=0.8)        # heavy lid
    x += ga.tone(n, SR, 0.2, 70, 0.08, 0.5)           # body thump
    x += ga.modal(n, SR, 0.27, [2100, 3400], [0.02, 0.012], [0.25, 0.12], rng)  # iron latch
    x = ga.spectral(x, SR, ga.lowpass(6000, 2))
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.16)
    return ga.finish(x, fade_out=0.05)


def main():
    for name, fn in (("chest_open", chest_open), ("chest_close", chest_close)):
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
