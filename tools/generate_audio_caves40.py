"""Generates the cave sounds of 0.40 procedurally: footsteps on rock and the troll.

Usage:  python -I tools/generate_audio_caves40.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/step_rock_1..4.wav     a boot on cave rock: a soft heel thud and a little grit
  sfx/troll_step_1..3.wav    the troll puts a foot down: deep, heavy, pebbles rattle
  sfx/troll_slam_windup.wav  Bodenstampfer: a rising roar while both arms go up (1.3 s)
  sfx/troll_slam_hit.wav     the fists hit the ground: boom, crack and falling stones
  sfx/troll_sweep_windup.wav Keulenschwung: two short snorts and the club scraping over rock (1.0 s)
  sfx/troll_sweep_hit.wav    the club sweeps past: a deep, wide whoosh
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


def grit(rng, n, start, length, count, lo, hi):
    """Small stones: many tiny clicks spread over `length` seconds, getting rarer and quieter."""
    x = np.zeros(n)
    for _ in range(count):
        u = rng.uniform() ** 1.6
        t = start + u * length
        f = rng.uniform(lo, hi)
        x += ga.modal(n, SR, t, [f, f * 1.7], [0.006, 0.003], [1.0, 0.5], rng) * (1.0 - 0.7 * u) * rng.uniform(0.3, 1.0)
    return x


def step_rock(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.32)
    heel, toe = 0.008, 0.008 + rng.uniform(0.055, 0.075)
    x = ga.modal(n, SR, heel, [rng.uniform(95, 125), rng.uniform(210, 260)], [0.03, 0.018], [1.0, 0.45], rng) * 0.8
    x += ga.band_noise(rng, n, SR, 250, 2400) * ga.decay_env(n, SR, heel, 0.016, 0.0015) * 0.55
    x += ga.band_noise(rng, n, SR, 900, 5200) * ga.decay_env(n, SR, toe, 0.022, 0.004) * 0.28
    x += grit(rng, n, toe, 0.09, 7, 1800, 4200) * 0.12
    x = ga.reverb(x, rng, SR, 0.3, 0.35, 0.2, 0.16)
    return ga.finish(x, fade_out=0.06)


def troll_step(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.9)
    t = 0.012
    x = ga.modal(n, SR, t, [rng.uniform(42, 50), rng.uniform(78, 92), rng.uniform(150, 175)], [0.16, 0.09, 0.04], [1.0, 0.7, 0.3], rng, attack=0.003)
    x += ga.band_noise(rng, n, SR, 60, 420) * ga.decay_env(n, SR, t, 0.07, 0.003) * 0.7
    x += ga.band_noise(rng, n, SR, 400, 2600) * ga.decay_env(n, SR, t, 0.025, 0.001) * 0.25
    x += grit(rng, n, t + 0.05, 0.4, 16, 1100, 3400) * 0.12
    x = ga.reverb(x, rng, SR, 0.8, 0.8, 0.35, 0.22)
    return ga.finish(np.tanh(x * 1.3), fade_out=0.15)


def growl(rng, n, f, env, formants, rough):
    """A throat: a rough pulse train following the pitch curve f (array, Hz) through formant bands."""
    phase = np.cumsum(f) / SR
    src = np.zeros(n)
    for h in range(1, 22):
        src += np.sin(ga.TAU * h * phase + 0.6 * np.sin(ga.TAU * 0.5 * phase)) / h ** 0.9
    src *= 1.0 + rough * np.sin(ga.TAU * 0.5 * phase)
    src += ga.band_noise(rng, n, SR, 200, 3000) * 0.5
    out = np.zeros(n)
    for lo, hi, g in formants:
        out += ga.spectral(src, SR, ga.bandpass(lo, hi, 2)) * g
    return out * env


def troll_slam_windup(seed=7300):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.4)
    t = ga.axis(n, SR)
    u = np.clip(t / 1.2, 0.0, 1.0)
    f = 48.0 + 62.0 * u ** 1.5
    env = np.clip(t / 0.15, 0, 1) * (0.35 + 0.65 * u) * np.clip((1.35 - t) / 0.12, 0, 1)
    x = growl(rng, n, f, env, [(90, 320, 1.0), (380, 800, 0.9), (1000, 2100, 0.45)], 0.6)
    x = ga.reverb(np.tanh(x * 0.8), rng, SR, 0.9, 0.9, 0.45, 0.25)
    return ga.finish(x, fade_out=0.08)


def troll_slam_hit(seed=7310):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.8)
    t = 0.01
    x = ga.modal(n, SR, t, [36, 58, 97, 170], [0.4, 0.25, 0.12, 0.06], [1.0, 0.9, 0.5, 0.3], rng, attack=0.002) * 1.2
    x += ga.band_noise(rng, n, SR, 45, 300) * ga.decay_env(n, SR, t, 0.16, 0.002) * 1.0
    x += ga.band_noise(rng, n, SR, 500, 5000) * ga.decay_env(n, SR, t, 0.04, 0.0005) * 0.6
    x += grit(rng, n, t + 0.08, 1.1, 46, 700, 3200) * 0.28
    x = ga.reverb(np.tanh(x * 1.4), rng, SR, 1.4, 1.3, 0.5, 0.3)
    return ga.finish(x, fade_out=0.3)


def troll_sweep_windup(seed=7320):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.15)
    t = ga.axis(n, SR)
    x = np.zeros(n)
    for start in (0.02, 0.3):  # two short snorts: clearly not the long roar of the slam
        env = ga.bump(n, SR, start, 0.03, 0.17)
        x += growl(rng, n, np.full(n, 92.0) - 26.0 * np.clip((t - start) / 0.2, 0, 1), env, [(140, 420, 1.0), (600, 1300, 0.8)], 0.4) * 0.8
        x += ga.band_noise(rng, n, SR, 700, 3200) * env * 0.35
    scrape = ga.band_noise(rng, n, SR, 900, 4500) * (0.55 + 0.45 * np.sign(np.sin(ga.TAU * 31.0 * t + 2.0 * np.sin(ga.TAU * 3.1 * t))))
    x += ga.spectral(scrape, SR, ga.lowpass(5200)) * ga.bump(n, SR, 0.5, 0.18, 0.4) * 0.55
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.35, 0.2)
    return ga.finish(x, fade_out=0.08)


def troll_sweep_hit(seed=7330):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.85)
    t = ga.axis(n, SR)
    x = np.zeros(n)
    for lo, hi, delay, g in ((120, 420, 0.0, 1.0), (350, 1100, 0.02, 0.8), (900, 2600, 0.045, 0.35)):
        x += ga.band_noise(rng, n, SR, lo, hi) * ga.bump(n, SR, 0.01 + delay, 0.12, 0.28) * g
    x *= 1.0 + 0.35 * np.sin(ga.TAU * 23.0 * t)
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.3, 0.16)
    return ga.finish(x, fade_out=0.15)


def main():
    sounds = [(f"step_rock_{i + 1}", lambda s=7100 + i: step_rock(s)) for i in range(4)]
    sounds += [(f"troll_step_{i + 1}", lambda s=7200 + i: troll_step(s)) for i in range(3)]
    sounds += [("troll_slam_windup", troll_slam_windup), ("troll_slam_hit", troll_slam_hit),
               ("troll_sweep_windup", troll_sweep_windup), ("troll_sweep_hit", troll_sweep_hit)]
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS  rms {20 * math.log10(np.sqrt(np.mean(x ** 2))):5.1f} dB")


if __name__ == "__main__":
    main()
