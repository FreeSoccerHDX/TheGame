"""Generates the sound effects of defence (0.14) procedurally.

Usage:  python -I tools/generate_audio_defense.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/arrow_shot_1..3.wav  a tower archer looses an arrow: the bow string twangs, the arrow whooshes away
  sfx/arrow_hit_1..3.wav   the arrow strikes: a short thock in wood or flesh
  sfx/wall_hit.wav    a blow on a palisade or gate: a heavy dull knock on logs with a creak
  sfx/wall_break.wav  a wall segment breaks: splintering wood and logs falling
  sfx/worker_death.wav   a worker (gnome) dies: a small high cry falling away, a soft body fall
  sfx/player_death.wav   the hero is defeated: a deep groan, knees and body on the ground, a low sombre swell
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py.
Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)
from generate_audio_combat import voiced  # noqa: E402  (voice-like source)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def arrow_shot(seed):
    """0.49: variants, bows of other sizes."""
    rng = np.random.default_rng(seed)
    k = rng.uniform(0.82, 1.22)
    n = ga.secs(0.6)
    x = np.zeros(n)
    # string twang: a plucked low partial set that dies fast
    x += ga.modal(n, SR, 0.01, np.array([190, 382, 575, 1150]) * k, [0.09, 0.06, 0.04, 0.02], [1.0, 0.5, 0.3, 0.15], rng) * 0.8
    x += ga.band_noise(rng, n, SR, 800, 5000) * ga.decay_env(n, SR, 0.01, 0.01, 0.0005) * 0.4
    # the arrow whooshes away (falling band of noise)
    x += ga.band_noise(rng, n, SR, 1200 * k, 6000 * k) * ga.bump(n, SR, 0.04, 0.05, rng.uniform(0.17, 0.26)) * 0.5
    x = ga.reverb(x, rng, SR, 0.4, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.08)


def arrow_hit(seed):
    rng = np.random.default_rng(seed)
    k = rng.uniform(0.8, 1.25)
    n = ga.secs(0.35)
    x = ga.modal(n, SR, 0.01, np.array([420, 960, 1700]) * k, [0.03, 0.02, 0.01], [1.0, 0.5, 0.25], rng) * 0.7
    x += ga.band_noise(rng, n, SR, 300, 4000) * ga.decay_env(n, SR, 0.01, 0.02, 0.0005) * 0.8
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.15, 0.1)
    return ga.finish(x, fade_out=0.05)


def wall_hit(seed=7300):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.8)
    x = ga.modal(n, SR, 0.01, [68, 131, 207, 340], [0.16, 0.1, 0.06, 0.04], [1.0, 0.6, 0.35, 0.2], rng)
    x += ga.band_noise(rng, n, SR, 120, 2200) * ga.decay_env(n, SR, 0.01, 0.05, 0.001) * 0.9
    # creak of the logs after the knock
    t = ga.axis(n, SR)
    creak = np.sin(ga.TAU * np.cumsum(np.interp(t, [0.0, 0.5], [260, 180])) / SR)
    creak *= 0.6 + 0.4 * np.sign(np.sin(ga.TAU * 34 * t))
    x += ga.spectral(creak, SR, ga.bandpass(200, 1600, 2)) * ga.bump(n, SR, 0.12, 0.05, 0.25) * 0.15
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.15)
    return ga.finish(x, fade_out=0.1)


def wall_break(seed=7400):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.6)
    x = np.zeros(n)
    # splintering: a burst of cracks
    for _ in range(14):
        t = rng.uniform(0.0, 0.25)
        x += ga.band_noise(rng, n, SR, 900, 7000) * ga.decay_env(n, SR, t, 0.012, 0.0004) * rng.uniform(0.3, 0.8)
    # logs falling and bouncing
    for k, t in enumerate((0.3, 0.52, 0.7, 0.86)):
        amp = 1.0 / (1 + k * 0.5)
        x += ga.modal(n, SR, t, [rng.uniform(70, 95), rng.uniform(150, 190), rng.uniform(260, 320)],
                      [0.12, 0.07, 0.04], [1.0, 0.5, 0.3], rng) * amp
        x += ga.band_noise(rng, n, SR, 150, 2000) * ga.decay_env(n, SR, t, 0.04, 0.001) * 0.6 * amp
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.4, 0.2)
    return ga.finish(x, fade_out=0.3)


def worker_death(seed=7500):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.3)
    t = ga.axis(n, SR)
    # a small, high voice: a short cry gliding down into a sigh
    f = np.interp(t, [0.0, 0.08, 0.45, 0.8], [420, 470, 260, 210])
    x = voiced(n, f, 0.02, 0.55, rng, [(600, 1400, 1.0), (1800, 3200, 0.45)], vibrato=0.02, breath=0.25)
    # a light body on soft ground
    x += ga.modal(n, SR, 0.62, [110, 210], [0.06, 0.03], [1.0, 0.4], rng) * 0.55
    x += ga.band_noise(rng, n, SR, 200, 2500) * ga.decay_env(n, SR, 0.62, 0.05, 0.002) * 0.35
    x = ga.reverb(x, rng, SR, 0.45, 0.35, 0.25, 0.14)
    return ga.finish(x, fade_out=0.2)


def player_death(seed=7600):
    rng = np.random.default_rng(seed)
    n = ga.secs(2.4)
    t = ga.axis(n, SR)
    # a deep groan
    f = np.interp(t, [0.0, 0.15, 0.7], [140, 125, 82])
    x = voiced(n, f, 0.02, 0.7, rng, [(300, 800, 1.0), (850, 1500, 0.4)], rough=0.25, breath=0.35)
    # knees, then the body
    x += ga.modal(n, SR, 0.55, [85, 160], [0.07, 0.04], [1.0, 0.4], rng) * 0.5
    x += ga.modal(n, SR, 0.85, [62, 120, 190], [0.12, 0.06, 0.03], [1.0, 0.5, 0.25], rng) * 0.9
    x += ga.band_noise(rng, n, SR, 150, 2500) * ga.decay_env(n, SR, 0.85, 0.06, 0.002) * 0.5
    # a low sombre swell (two notes a minor third apart)
    swell = ga.bump(n, SR, 0.9, 0.5, 1.0)
    x += (np.sin(ga.TAU * 110 * t) + 0.6 * np.sin(ga.TAU * 130.8 * t) + 0.3 * np.sin(ga.TAU * 220 * t)) * swell * 0.12
    x = ga.reverb(x, rng, SR, 1.0, 0.8, 0.5, 0.22)
    return ga.finish(x, fade_out=0.5)


def main():
    sounds = [(f"{name}_{i + 1}", (lambda f, s: (lambda: f(s)))(fn, seed + i))
              for name, fn, seed in (("arrow_shot", arrow_shot, 7100), ("arrow_hit", arrow_hit, 7200)) for i in range(3)]
    sounds += [("wall_hit", wall_hit), ("wall_break", wall_break),
              ("worker_death", worker_death), ("player_death", player_death)]
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
