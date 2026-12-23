"""Generates the sound effects of enemies and combat (0.14) procedurally.

Usage:  python -I tools/generate_audio_combat.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/combat_hit_1..3.wav  a blow lands: a dull thud on a body with a short crack of wood
  sfx/combat_swing_1..3.wav  a weapon swishes through the air
  sfx/hero_hurt.wav        the hero is bitten or struck: a short pained grunt and a thump
  sfx/wolf_growl.wav       a wolf growls before it bites (rough, low)
  sfx/wolf_howl.wav        a wolf howls in the night far away (long glide, echo)
  sfx/wolf_death.wav       a wolf dies: a yelp falling into a whimper
  sfx/bandit_death.wav     a bandit falls: a groan and a body on the ground
  sfx/alarm_bell.wav       the town centre's alarm: a bronze bell struck three times
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py.
Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def voiced(n, f, start, length, rng, formants, rough=0.0, vibrato=0.0, breath=0.15):
    """A voice-like source: a sawtooth-ish pulse train following the pitch curve f (array, Hz) from
    start for length seconds, shaped by formant band-passes, with optional roughness and breath."""
    t = ga.axis(n, SR)
    phase = np.cumsum(f * (1.0 + vibrato * np.sin(ga.TAU * 5.5 * t))) / SR
    src = np.zeros(n)
    for h in range(1, 14):
        src += np.sin(ga.TAU * h * phase) / h
    if rough > 0:
        src *= 1.0 + rough * np.sign(np.sin(ga.TAU * 0.5 * np.cumsum(f) / SR))
    src += ga.band_noise(rng, n, SR, 300, 6000) * breath
    out = np.zeros(n)
    for lo, hi, g in formants:
        out += ga.spectral(src, SR, ga.bandpass(lo, hi, 2)) * g
    env = ga.bump(n, SR, start, 0.03, length)
    return out * env


def combat_hit(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.45)
    x = np.zeros(n)
    t = 0.01
    x += ga.modal(n, SR, t, [rng.uniform(85, 110), rng.uniform(170, 210)], [0.06, 0.03], [1.0, 0.4], rng) * 0.9
    x += ga.band_noise(rng, n, SR, 150, 1800) * ga.decay_env(n, SR, t, 0.035, 0.001) * 0.9
    x += ga.band_noise(rng, n, SR, 1500, 7000) * ga.decay_env(n, SR, t, 0.008, 0.0003) * 0.35
    x += ga.modal(n, SR, t, [rng.uniform(600, 900)], [0.015], [1.0], rng) * 0.2
    x = ga.reverb(x, rng, SR, 0.35, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.05)


def combat_swing(seed):
    """0.49: variants, a heavier and a lighter weapon, faster or slower."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.38)
    k, rise = rng.uniform(0.75, 1.3), rng.uniform(0.09, 0.15)
    x = ga.band_noise(rng, n, SR, 400 * k, 3500 * k) * ga.bump(n, SR, 0.02, rise, 0.08)
    x += ga.band_noise(rng, n, SR, 1500 * k, 6000 * k) * ga.bump(n, SR, rise * 0.7, 0.05, 0.05) * 0.4
    return ga.finish(x, fade_out=0.05)


def hero_hurt(seed=6300):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.5)
    t = ga.axis(n, SR)
    f = 170 - 50 * np.clip(t / 0.3, 0, 1)
    x = voiced(n, f, 0.02, 0.18, rng, [(400, 900, 1.0), (1000, 1600, 0.5)], breath=0.3)
    x += ga.modal(n, SR, 0.01, [95, 180], [0.05, 0.03], [1.0, 0.4], rng) * 0.6
    x = ga.reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.1)
    return ga.finish(x, fade_out=0.06)


def wolf_growl(seed=6400):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.1)
    t = ga.axis(n, SR)
    f = 85 + 12 * np.sin(ga.TAU * 1.3 * t) + 6 * rng.standard_normal(n).cumsum() / np.sqrt(n)
    x = voiced(n, f, 0.04, 0.75, rng, [(150, 500, 1.0), (600, 1200, 0.5)], rough=0.8, breath=0.6)
    flutter = 0.6 + 0.4 * np.sin(ga.TAU * 26 * t) ** 2
    x *= flutter
    x = ga.reverb(x, rng, SR, 0.4, 0.3, 0.2, 0.15)
    return ga.finish(x, fade_out=0.15)


def wolf_howl(seed=6500):
    rng = np.random.default_rng(seed)
    n = ga.secs(3.6)
    t = ga.axis(n, SR)
    # rises from a low note, holds high, falls away
    f = np.interp(t, [0.0, 0.35, 1.6, 2.4, 2.9], [330, 560, 600, 520, 380])
    x = voiced(n, f, 0.05, 2.3, rng, [(350, 1100, 1.0), (1100, 2200, 0.25)], vibrato=0.012, breath=0.05)
    x = ga.spectral(x, SR, ga.lowpass(2500, 2))  # far away
    x = ga.reverb(x, rng, SR, 2.2, 1.6, 1.0, 0.5, predelay=0.06)
    return ga.finish(x, fade_out=0.6)


def wolf_death(seed=6600):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.2)
    t = ga.axis(n, SR)
    f = np.interp(t, [0.0, 0.12, 0.3, 0.9], [700, 900, 420, 300])
    x = voiced(n, f, 0.02, 0.6, rng, [(500, 1500, 1.0), (1500, 2800, 0.3)], vibrato=0.03, breath=0.2)
    x += ga.modal(n, SR, 0.55, [90, 160], [0.06, 0.03], [1.0, 0.4], rng) * 0.4  # falls over
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.15)
    return ga.finish(x, fade_out=0.2)


def bandit_death(seed=6700):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.1)
    t = ga.axis(n, SR)
    f = np.interp(t, [0.0, 0.5], [150, 95])
    x = voiced(n, f, 0.02, 0.45, rng, [(350, 800, 1.0), (900, 1500, 0.4)], rough=0.2, breath=0.3)
    x += ga.modal(n, SR, 0.5, [70, 140], [0.08, 0.04], [1.0, 0.5], rng) * 0.7
    x += ga.band_noise(rng, n, SR, 200, 3000) * ga.decay_env(n, SR, 0.5, 0.05, 0.002) * 0.4
    x = ga.reverb(x, rng, SR, 0.4, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.15)


def alarm_bell(seed=6800):
    rng = np.random.default_rng(seed)
    n = ga.secs(2.6)
    x = np.zeros(n)
    f0 = 620.0
    for k, t in enumerate((0.02, 0.45, 0.88)):
        amp = 1.0 if k == 0 else 0.85
        x += ga.modal(n, SR, t, [f0 * 0.5, f0, f0 * 1.19, f0 * 1.5, f0 * 2.0, f0 * 2.6],
                      [1.2, 0.9, 0.6, 0.5, 0.35, 0.2], [0.4, 1.0, 0.5, 0.35, 0.3, 0.15], rng) * amp
        x += ga.band_noise(rng, n, SR, 2000, 8000) * ga.decay_env(n, SR, t, 0.004, 0.0003) * 0.2 * amp
    x = ga.reverb(x, rng, SR, 1.0, 0.9, 0.6, 0.25)
    return ga.finish(x, fade_out=0.4)


def main():
    sounds = [(f"combat_hit_{i + 1}", (lambda s: (lambda: combat_hit(s)))(6100 + i)) for i in range(3)]
    sounds += [(f"combat_swing_{i + 1}", (lambda s: (lambda: combat_swing(s)))(6200 + i)) for i in range(3)]
    sounds += [("hero_hurt", hero_hurt), ("wolf_growl", wolf_growl),
               ("wolf_howl", wolf_howl), ("wolf_death", wolf_death), ("bandit_death", bandit_death),
               ("alarm_bell", alarm_bell)]
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
