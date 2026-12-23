"""Generates the sounds that came with 0.49 (late weapons, progress, working and moving things, steps) procedurally.

Usage:  python -I tools/generate_audio_late49.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/cannon_shot_1..3, cannon_hit_1..3    the Kanonenturm: report and rolling echo; the ball strikes the ground
  sfx/drone_shot_1..3                      coil gun of a Kampfdrohne: a short falling zap
  sfx/tesla_zap_1..3                       flash of a Teslaturm: crack and buzzing arc
  sfx/age_fanfare                          a new age: horns and bells rise to a full chord (4.6 s)
  sfx/research_done                        a research is finished: quill scratch and three soft bells
  sfx/step_grass_1..4, step_sand_1..4      steps on meadow; on sand, snow and ice
  sfx/loop_fire, loop_hammer, loop_drill   ovens; smithies; drill (loops, 6 s)
  sfx/loop_boat, loop_drone                water along a boat; rotors of a drone (loops, 6 s and 4 s)
Mono 44.1 kHz 16-bit PCM; one-shots as loud as every other (generate_audio.finish), loops peak -3 dBFS and seamless.
Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)
from generate_audio_ambience import loop_noise, slow_curve, unit  # noqa: E402

SR, TAU = ga.SR, ga.TAU
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def noise_hit(n, rng, start, lo, hi, tau, amp, attack=0.0008):
    return ga.band_noise(rng, n, SR, lo, hi) * ga.decay_env(n, SR, start, tau, attack) * amp


# ---------------------------------------------------------------- late weapons
def cannon_shot(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.9)
    k = rng.uniform(0.88, 1.14)
    x = noise_hit(n, rng, 0.004, 200, 6000, 0.02, 1.1, 0.0004)
    x += ga.glide(n, SR, 0.004, 150 * k, 46 * k, 0.05, 0.2, 1.8, 0.0008)
    x += noise_hit(n, rng, 0.006, 60, 700, 0.11 * k, 1.1)
    x += ga.modal(n, SR, 0.005, [310 * k, 720 * k], [0.09, 0.05], [0.3, 0.15], rng)  # the barrel rings
    x += ga.band_noise(rng, n, SR, 80, 900) * ga.decay_env(n, SR, 0.12, 0.38, 0.06) * 0.2  # it rolls over the land
    x = ga.reverb(np.tanh(x * 1.2), rng, SR, 1.5, 1.3, 0.5, 0.25, predelay=0.03)
    return ga.finish(x, fade_out=0.4)


def cannon_hit(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.4)
    k = rng.uniform(0.85, 1.18)
    x = ga.glide(n, SR, 0.004, 105 * k, 42, 0.05, 0.13, 1.4, 0.001)
    x += noise_hit(n, rng, 0.004, 120, 2600, 0.05, 1.1)
    times = 0.04 + np.sort(rng.gamma(1.5, 0.11, 70))
    dirt = ga.band_noise(rng, n, SR, 700, 4500)
    ga.grains(x, rng, SR, times, 0.35 * rng.uniform(0.2, 1.0, 70) * np.exp(-times / 0.35), 500, 3500, 0.002, 0.007, dirt, 0.6)
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.3, 0.18)
    return ga.finish(x, fade_out=0.25)


def drone_shot(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.42)
    k = rng.uniform(0.86, 1.18)
    t = ga.axis(n, SR)
    f = 380 * k + 2300 * k * np.exp(-t / 0.035)
    phase = TAU * np.cumsum(f) / SR
    x = (np.sin(phase) + 0.4 * np.sin(2 * phase) + 0.2 * np.sin(3 * phase)) * ga.decay_env(n, SR, 0.004, 0.06, 0.001)
    x += noise_hit(n, rng, 0.004, 1800, 8000, 0.012, 0.5)
    x += ga.modal(n, SR, 0.004, [165 * k], [0.05], [0.7], rng)
    x = ga.reverb(x, rng, SR, 0.35, 0.3, 0.2, 0.12)
    return ga.finish(x, fade_out=0.08)


def tesla_zap(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.85)
    t = ga.axis(n, SR)
    x = noise_hit(n, rng, 0.003, 1200, 11000, 0.012, 1.3, 0.0003)
    buzz = np.zeros(n)  # the arc: sharp pulses at twice the mains hum, uneven
    rate = 100 * rng.uniform(0.92, 1.1)
    for at in np.arange(0.006, 0.42, 1.0 / rate):
        ga.add_at(buzz, ga.secs(at + rng.uniform(0, 0.002)), np.exp(-np.arange(200) / 22.0) * rng.uniform(0.3, 1.0) * rng.choice([-1, 1]))
    x += ga.spectral(buzz, SR, ga.bandpass(500, 7000, 2)) * np.exp(-t / 0.16) * 1.6
    for at in np.sort(rng.uniform(0.02, 0.5, 9)):  # single sparks after it
        x += noise_hit(n, rng, at, 2500, 10000, 0.004, rng.uniform(0.15, 0.5), 0.0003)
    x += ga.glide(n, SR, 0.003, 220, 70, 0.04, 0.09, 0.8)
    x = np.tanh(1.8 * x / np.max(np.abs(x)))  # the crack must not stand far above the arc
    x = ga.reverb(x, rng, SR, 0.6, 0.5, 0.35, 0.16)
    return ga.finish(x, fade_out=0.2)


# ---------------------------------------------------------------- progress
def horn(rng, n, start, length, f, amp):
    t = np.clip(ga.axis(n, SR) - start, 0, None)
    phase = TAU * np.cumsum(f * (0.97 + 0.03 * np.clip(t / 0.06, 0, 1)) * (1 + 0.003 * np.sin(TAU * 5.0 * t))) / SR
    x = np.zeros(n)
    for h in range(1, 11):
        x += np.sin(h * phase + 0.2 * h) * np.clip(t / (0.03 + 0.012 * h), 0, 1) / h ** 1.25
    return ga.spectral(x, SR, ga.lowpass(3200, 2)) * ga.bump(n, SR, start, 0.05, length) * amp


def age_fanfare(seed=12100):
    rng = np.random.default_rng(seed)
    n = ga.secs(4.6)
    x = np.zeros(n)
    # G C G C E, then C major with the octave
    for start, length, note, amp in ((0.02, 0.32, 55, 0.7), (0.32, 0.3, 60, 0.75), (0.58, 0.24, 60, 0.6), (0.78, 0.3, 64, 0.8), (1.04, 0.36, 67, 0.85)):
        x += horn(rng, n, start, length, ga.midi_hz(note), amp)
        x += horn(rng, n, start, length, ga.midi_hz(note - 12), amp * 0.5)
    for note, amp in ((48, 0.6), (55, 0.55), (60, 0.7), (64, 0.6), (67, 0.6), (72, 0.75)):
        x += horn(rng, n, 1.42, 1.9, ga.midi_hz(note), amp * 0.62)
    for i, note in enumerate((72, 76, 79, 84, 88)):
        start = 1.44 + 0.11 * i
        f = ga.midi_hz(note)
        x += ga.modal(n, SR, start, [f, f * 2.76, f * 5.4], [0.8, 0.3, 0.12], [0.3, 0.09, 0.03], rng, attack=0.002)
    for start, amp in ((0.02, 0.5), (1.42, 1.0)):  # drum
        x += ga.glide(n, SR, start, 120, 58, 0.04, 0.26, amp, 0.002)
        x += noise_hit(n, rng, start, 150, 1600, 0.03, 0.25 * amp)
    x = ga.reverb(x, rng, SR, 1.8, 1.6, 0.9, 0.3, predelay=0.02)
    return ga.finish(x, fade_out=0.7)


def research_done(seed=12200):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.45)
    t = ga.axis(n, SR)
    x = ga.band_noise(rng, n, SR, 2200, 6500) * (ga.bump(n, SR, 0.0, 0.05, 0.07) + ga.bump(n, SR, 0.13, 0.04, 0.08)) * (0.7 + 0.3 * np.sin(TAU * 62 * t)) * 0.12
    for start, note, amp in ((0.24, 69, 0.8), (0.38, 76, 0.8), (0.54, 81, 1.0)):
        f = ga.midi_hz(note)
        x += ga.modal(n, SR, start, [f, f * 2.0, f * 3.01], [0.42, 0.18, 0.08], [0.6 * amp, 0.14 * amp, 0.05 * amp], rng, attack=0.003)
    x = ga.reverb(x, rng, SR, 0.9, 0.8, 0.5, 0.22)
    return ga.finish(x, fade_out=0.3)


# ---------------------------------------------------------------- steps
def step(seed, sand):
    """Heel and toe: a soft thud with blades of grass, or the crunch of sand and snow."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.3)
    x = np.zeros(n)
    for start, amp in ((0.004, 1.0), (0.004 + rng.uniform(0.055, 0.075), 0.55)):
        x += ga.glide(n, SR, start, 125, 75, 0.03, 0.022, 0.5 * amp, 0.002)
        x += noise_hit(n, rng, start, 120, 700, 0.018, 0.5 * amp, 0.002)
        if sand:
            x += noise_hit(n, rng, start, 900, 4200, 0.034, 0.5 * amp, 0.006)
            m = 26
            times = start + rng.uniform(0, 0.07, m)
            ga.grains(x, rng, SR, times, 0.3 * amp * rng.uniform(0.3, 1.0, m), 1400, 4500, 0.0006, 0.002)
        else:
            x += noise_hit(n, rng, start, 1400, 5000, 0.028, 0.22 * amp, 0.008)
    x = ga.spectral(x, SR, ga.lowpass(5200, 2))
    return ga.finish(x, fade_out=0.06)


# ---------------------------------------------------------------- loops
def loop_fire(seed=12310):
    """An oven: low roar, breath of the bellows, crackling."""
    rng = np.random.default_rng(seed)
    n = ga.secs(6.0)
    t, period = ga.axis(n, SR), n / SR
    roar = loop_noise(rng, n, SR, 70, 420) * (0.75 + 0.25 * np.sin(TAU * 2 * t / period + 0.6))
    air = loop_noise(rng, n, SR, 500, 2200) * (0.4 + 0.6 * np.abs(slow_curve(rng, n, SR, 1.5)))
    x = roar * 0.3 + air * 0.07
    crackle = loop_noise(rng, n, SR, 1500, 8000)
    for at in rng.uniform(0, period, 60):
        m = ga.secs(rng.uniform(0.008, 0.03))
        i = int(rng.integers(0, n - m))
        ga.add_at(x, ga.secs(at), crackle[i:i + m] * np.exp(-np.arange(m) / (m * 0.2)) * rng.uniform(0.05, 0.3) * ga.onset(np.arange(m) / SR, 0.0005), wrap=True)
    return ga.finish_loop(x, SR, -3.0, lo=50.0, hi=9000.0)


def loop_hammer(seed=12320):
    """A smithy: a smith strikes the anvil in groups, a second one taps, the forge breathes low behind them."""
    rng = np.random.default_rng(seed)
    n = ga.secs(6.0)
    x = loop_noise(rng, n, SR, 80, 500) * 0.035
    for group in (0.15, 3.1):
        for k in range(4):
            at, amp = group + k * 0.56 + rng.uniform(-0.02, 0.02), rng.uniform(0.7, 1.0)
            m = ga.secs(0.7)
            f = rng.uniform(820, 900)
            seg = ga.modal(m, SR, 0.002, [f, f * 1.58, f * 2.42, f * 3.9], [0.16, 0.11, 0.06, 0.03], [0.6, 0.45, 0.3, 0.15], rng, attack=0.0006)
            seg += ga.modal(m, SR, 0.002, [150, 320], [0.04, 0.025], [0.9, 0.4], rng)
            seg += noise_hit(m, rng, 0.002, 1500, 7000, 0.004, 0.35)
            ga.add_at(x, ga.secs(at), seg * amp * 0.6, wrap=True)
            if k < 3:  # the hammer bounces lightly on the anvil
                ga.add_at(x, ga.secs(at + 0.26), seg[:ga.secs(0.3)] * np.linspace(1, 0, ga.secs(0.3)) * 0.12, wrap=True)
    x += 0.2 * ga.circular_convolve(x, ga.reverb_ir(rng, SR, 0.5, 0.4, 0.25))
    return ga.finish_loop(x, SR, -3.0, lo=60.0, hi=8000.0)


def loop_drill(seed=12330):
    """A drill in rock: slow grinding turns, gear teeth, a low hum of the shaft."""
    rng = np.random.default_rng(seed)
    n = ga.secs(6.0)
    t, period = ga.axis(n, SR), n / SR
    turn = 0.6 + 0.4 * np.sin(TAU * 9 * t / period) ** 2
    x = loop_noise(rng, n, SR, 90, 700) * turn * 0.3 + loop_noise(rng, n, SR, 1100, 4200) * turn ** 3 * 0.09
    base = round(62 * period) / period
    x += (np.sin(TAU * base * t) + 0.5 * np.sin(TAU * 2 * base * t) + 0.3 * np.sin(TAU * 3 * base * t)) * 0.12
    for k in range(36):
        m = ga.secs(0.08)
        seg = ga.modal(m, SR, 0.001, [480, 1130], [0.015, 0.008], [1.0, 0.4], rng) * 0.16 * (1.0 if k % 3 == 0 else 0.55)
        ga.add_at(x, ga.secs(k * period / 36), seg, wrap=True)
    return ga.finish_loop(x, SR, -3.0, lo=45.0, hi=7000.0)


def loop_boat(seed=12340):
    """Water along the hull: a soft rush in waves, plashes and bubbles."""
    rng = np.random.default_rng(seed)
    n = ga.secs(6.0)
    t, period = ga.axis(n, SR), n / SR
    wave = 0.5 + 0.5 * np.sin(TAU * 3 * t / period) ** 2
    x = loop_noise(rng, n, SR, 250, 1500) * wave * 0.16 + loop_noise(rng, n, SR, 1800, 5200) * wave ** 3 * 0.05
    for k in range(6):  # plashes at the bow
        m = ga.secs(0.45)
        seg = ga.band_noise(rng, m, SR, 500, 3500) * ga.bump(m, SR, 0.0, 0.05, 0.36) * rng.uniform(0.12, 0.24)
        ga.add_at(x, ga.secs(k * period / 6 + rng.uniform(0, 0.25)), seg, wrap=True)
    for at in rng.uniform(0, period, 34):  # bubbles
        f, m = rng.uniform(420, 1300), ga.secs(0.07)
        ga.add_at(x, ga.secs(at), ga.glide(m, SR, 0.0, f, f * 1.5, 0.02, 0.014, rng.uniform(0.05, 0.2), 0.002), wrap=True)
    return ga.finish_loop(x, SR, -3.0, lo=150.0, hi=6500.0)


def loop_drone(seed=12350):
    """Four small rotors, slightly apart, so the hum beats; a little air."""
    rng = np.random.default_rng(seed)
    n = ga.secs(4.0)
    t, period = ga.axis(n, SR), n / SR
    x = np.zeros(n)
    for f0 in (148.0, 150.0, 152.5, 155.0):
        f = round(f0 * period) / period
        for h in range(1, 9):
            x += np.sin(TAU * f * h * t + rng.uniform(0, TAU)) / h ** 1.15
    x = unit(x) * 0.2 * (0.9 + 0.1 * np.sin(TAU * 5 * t / period))
    x += loop_noise(rng, n, SR, 700, 3500) * 0.045
    return ga.finish_loop(x, SR, -3.0, lo=90.0, hi=4500.0)


def main():
    shots = [(f"{name}_{i + 1}", (lambda f, s: (lambda: f(s)))(fn, seed + i)) for name, fn, seed in (
        ("cannon_shot", cannon_shot, 12010), ("cannon_hit", cannon_hit, 12020), ("drone_shot", drone_shot, 12030), ("tesla_zap", tesla_zap, 12040)) for i in range(3)]
    shots += [("age_fanfare", age_fanfare), ("research_done", research_done)]
    shots += [(f"step_{'sand' if sand else 'grass'}_{i + 1}", (lambda s, q: (lambda: step(s, q)))(12400 + 10 * sand + i, sand)) for sand in (0, 1) for i in range(4)]
    for name, make in shots:
        x = make()
        ga.write_wav(OUT / "sfx" / f"{name}.wav", x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS  loud {ga.loudness(x):5.1f}")
    for name, make in (("loop_fire", loop_fire), ("loop_hammer", loop_hammer), ("loop_drill", loop_drill), ("loop_boat", loop_boat), ("loop_drone", loop_drone)):
        x = make()
        data, loop = ga.loop_file(x)
        ga.write_wav(OUT / "sfx" / f"{name}.wav", data, SR, loop)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s loop  loud {ga.loudness(x):5.1f}")


if __name__ == "__main__":
    main()
