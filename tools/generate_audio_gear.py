"""Generates the sounds of the hero's gear procedurally: a tool breaks, gear is put on or taken off.

Usage:  python -I tools/generate_audio_gear.py [output_dir]
Default output: assets/audio next to this tools folder (mono 44.1 kHz 16-bit PCM, peak -1 dBFS):
  sfx/gear_break.wav    the handle snaps, the pieces clatter on the ground
  sfx/equip_wood.wav    a tool with a wooden handle lands firmly in the hand
  sfx/equip_metal.wav   a blade slides out and rings
  sfx/equip_cloth.wav   leather and cloth are pulled on, a strap snaps tight
  sfx/unequip.wav       gear slides off and drops softly into the bag
Uses the helpers of tools/generate_audio.py. Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def knock(x, rng, start, body, amp, tau=0.03):
    """A small wooden body is struck: three short modes and a dry click."""
    n = len(x)
    x += ga.modal(n, SR, start, [body, body * 2.3, body * 3.9], [tau, tau * 0.5, tau * 0.25], [1.0, 0.45, 0.2], rng) * amp
    x += ga.band_noise(rng, n, SR, 1200, 6000) * ga.decay_env(n, SR, start, 0.003, 0.0002) * 0.3 * amp


def gear_break(seed=6100):
    """A dry crack of splitting wood with splinters, then the head and the handle clatter down."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.95)
    x = np.zeros(n)
    for start, amp in ((0.004, 1.0), (0.021, 0.6), (0.048, 0.35)):
        x += ga.band_noise(rng, n, SR, 900, 8000) * ga.decay_env(n, SR, start, 0.008, 0.0002) * 0.85 * amp
        x += ga.modal(n, SR, start, [310, 740, 1650], [0.030, 0.015, 0.008], [0.9, 0.6, 0.35], rng) * amp
    times = np.sort(rng.uniform(0.02, 0.22, 26))
    ga.grains(x, rng, SR, times, 0.22 * np.exp(-times / 0.1), 1500, 6000, 0.002, 0.007)
    for start, body, amp in ((0.27, 520, 0.50), (0.36, 900, 0.34), (0.43, 610, 0.26), (0.49, 1050, 0.17), (0.54, 700, 0.11)):
        knock(x, rng, start, body, amp, 0.028)
    for start, amp in ((0.28, 0.16), (0.40, 0.09)):  # the stone head
        x += ga.modal(n, SR, start, [2350, 3900], [0.030, 0.014], [1.0, 0.5], rng) * amp
    x = ga.spectral(x, SR, ga.lowpass(9500, 2))
    x = ga.reverb(x, rng, SR, 0.4, 0.4, 0.25, 0.16)
    return ga.finish(x, fade_out=0.08)


def equip_wood(seed=6110):
    """A short swish, then the handle smacks into the palm."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.42)
    x = ga.band_noise(rng, n, SR, 700, 3800) * ga.bump(n, SR, 0.0, 0.07, 0.06) * 0.14
    x += ga.modal(n, SR, 0.105, [210, 480, 830], [0.045, 0.024, 0.012], [1.0, 0.5, 0.22], rng)
    x += ga.band_noise(rng, n, SR, 400, 2600) * ga.decay_env(n, SR, 0.105, 0.012, 0.0008) * 0.4
    knock(x, rng, 0.165, 560, 0.22, 0.02)
    x = ga.spectral(x, SR, ga.lowpass(7000, 2))
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.05)


def equip_metal(seed=6120):
    """A blade is drawn: a rising scrape and a bright, quickly fading ring."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.75)
    t = ga.axis(n, SR)
    x = ga.band_noise(rng, n, SR, 2500, 9000) * ga.bump(n, SR, 0.0, 0.14, 0.05) * (0.12 + 0.6 * np.clip(t / 0.16, 0, 1)) * 0.4
    x += ga.modal(n, SR, 0.15, [1870, 3010, 4660, 6240], [0.17, 0.12, 0.07, 0.04], [0.55, 0.45, 0.25, 0.12], rng)
    x += ga.modal(n, SR, 0.15, [240, 560], [0.035, 0.02], [0.45, 0.25], rng)
    x = ga.spectral(x, SR, ga.lowpass(10000, 2))
    x = ga.reverb(x, rng, SR, 0.4, 0.35, 0.3, 0.16)
    return ga.finish(x, fade_out=0.1)


def equip_cloth(seed=6130):
    """Two pulls of leather and cloth with fibres crackling, then a strap snaps tight."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.62)
    x = np.zeros(n)
    for start, rise, fall, amp in ((0.0, 0.08, 0.11, 0.6), (0.19, 0.06, 0.12, 0.8)):
        flutter = 0.7 + 0.3 * np.interp(ga.axis(n, SR), np.linspace(0, n / SR, 40), rng.uniform(-1, 1, 40))
        x += ga.band_noise(rng, n, SR, 350, 2600) * ga.bump(n, SR, start, rise, fall) * flutter * 0.4 * amp
        x += ga.band_noise(rng, n, SR, 2600, 7000) * ga.bump(n, SR, start + 0.01, rise, fall * 0.7) * flutter * 0.1 * amp
    times = np.sort(rng.uniform(0.03, 0.34, 30))
    ga.grains(x, rng, SR, times, rng.uniform(0.03, 0.09, 30), 900, 3200, 0.002, 0.006)
    x += ga.modal(n, SR, 0.40, [170, 390, 760], [0.04, 0.02, 0.010], [0.9, 0.5, 0.25], rng) * 0.8
    x += ga.band_noise(rng, n, SR, 700, 4500) * ga.decay_env(n, SR, 0.40, 0.007, 0.0004) * 0.35
    x = ga.spectral(x, SR, ga.lowpass(7500, 2))
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.1)
    return ga.finish(x, fade_out=0.06)


def unequip(seed=6140):
    """One soft slide that falls away, then a dull landing in the bag."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.46)
    x = ga.band_noise(rng, n, SR, 300, 2200) * ga.bump(n, SR, 0.0, 0.04, 0.16) * 0.35
    x += ga.glide(n, SR, 0.20, 210, 120, 0.03, 0.055, 0.9)
    x += ga.band_noise(rng, n, SR, 200, 1400) * ga.decay_env(n, SR, 0.20, 0.022, 0.002) * 0.35
    x = ga.spectral(x, SR, ga.lowpass(4500, 2))
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.1)
    return ga.finish(x, fade_out=0.05)


def main():
    for fn in (gear_break, equip_wood, equip_metal, equip_cloth, unequip):
        path = OUT / "sfx" / f"{fn.__name__}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{fn.__name__}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS  rms {20 * math.log10(np.sqrt(np.mean(x * x))):5.1f}")


if __name__ == "__main__":
    main()
