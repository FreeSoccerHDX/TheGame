"""Generates the combat sounds of 0.49 procedurally.

Usage:  python -I tools/generate_audio_combat49.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/raid_horn.wav            a raid is announced: two long calls of a war horn from afar
  sfx/warn_tone.wav            something of the village is attacked: two short low knocks on a gong
  sfx/war_cry.wav              the hero's battle cry and orders: a short shout of several voices
  sfx/dodge_roll.wav           the hero rolls aside: cloth and a soft tumble
  sfx/hit_metal_1..2.wav       a blow on iron (Eisengnom, Drohne)
  sfx/hit_wood_1..2.wav        a blow on timber (Rammbock)
  sfx/hit_bone_1..2.wav        a blow on bones
  sfx/hit_stone_1..2.wav       a blow on stony hide (Höhlentroll)
  sfx/hit_fur_1..2.wav         0.51: a dull blow into fur with a short yelp (Wolf)
  sfx/hit_wing_1..2.wav        0.51: a slap on a leathery wing and a thin squeak (Fledermaus)
  sfx/hit_chitin_1..2.wav      0.51: a crack in a shell and a short hiss (spiders)
  sfx/ironclad_death.wav       iron plates fall in a heap
  sfx/drone_death.wav          a rotor runs down, crash and sparks
  sfx/ram_death.wav            beams crack and the ram breaks down
  sfx/bat_death.wav            a thin falling squeak
  sfx/spider_death.wav         a hiss and dry legs folding
  sfx/skeleton_death.wav       bones rattle to the ground
  sfx/troll_death.wav          a deep groan and a heavy fall
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py and generate_audio_combat.py.
Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)
from generate_audio_combat import voiced  # noqa: E402

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def noise_hit(n, rng, start, lo, hi, tau, amp):
    return ga.band_noise(rng, n, SR, lo, hi) * ga.decay_env(n, SR, start, tau, 0.0008) * amp


def raid_horn(seed=10100):
    rng = np.random.default_rng(seed)
    n = ga.secs(3.2)
    t = ga.axis(n, SR)
    x = np.zeros(n)
    for start, length, base in ((0.03, 0.75, 146.8), (1.05, 1.15, 196.0)):
        local = np.clip(t - start, 0, None)
        f = base * (0.94 + 0.06 * np.clip(local / 0.12, 0, 1)) * (1 + 0.004 * np.sin(ga.TAU * 4.6 * local))
        for detune, gain in ((1.0, 1.0), (1.006, 0.6)):
            phase = ga.TAU * np.cumsum(f * detune) / SR
            voice = np.zeros(n)
            for h in range(1, 15):
                # brass: the upper partials come later and go first
                bright = np.clip(local / (0.05 + 0.02 * h), 0, 1)
                voice += np.sin(h * phase + 0.3 * h) * bright / h ** 1.05
            x += voice * gain * ga.bump(n, SR, start, 0.07, length)
    x += ga.band_noise(rng, n, SR, 200, 1800) * (ga.bump(n, SR, 0.02, 0.05, 0.3) + ga.bump(n, SR, 1.04, 0.05, 0.3)) * 0.06
    x = ga.spectral(x, SR, ga.lowpass(2600, 2))
    x = ga.reverb(x, rng, SR, 1.8, 1.4, 0.8, 0.35, predelay=0.03)
    return ga.finish(x, fade_out=0.5)


def warn_tone(seed=10200):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.0)
    x = np.zeros(n)
    for start, amp in ((0.01, 1.0), (0.2, 0.8)):
        x += ga.modal(n, SR, start, [294, 441, 588, 811], [0.32, 0.22, 0.14, 0.07], [amp, amp * 0.55, amp * 0.3, amp * 0.18], rng, attack=0.002)
        x += noise_hit(n, rng, start, 300, 2500, 0.012, 0.25 * amp)
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.25, 0.15)
    return ga.finish(x, fade_out=0.2)


def war_cry(seed=10300):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.4)
    t = ga.axis(n, SR)
    x = np.zeros(n)
    for k, (pitch, start, amp) in enumerate(((165, 0.02, 1.0), (196, 0.05, 0.6), (131, 0.07, 0.6), (220, 0.10, 0.35))):
        f = pitch * np.interp(t, [0.0, 0.12, 0.35, 0.8], [0.85, 1.25, 1.2, 0.9])
        x += voiced(n, f, start, 0.55, rng, [(500, 1100, 1.0), (1100, 1900, 0.6), (2300, 3200, 0.2)], rough=0.12, vibrato=0.01, breath=0.25) * amp
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.4, 0.2)
    return ga.finish(x, fade_out=0.25)


def dodge_roll(seed=10400):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.65)
    x = ga.band_noise(rng, n, SR, 500, 4200) * ga.bump(n, SR, 0.01, 0.07, 0.12) * 0.8
    x += noise_hit(n, rng, 0.17, 80, 500, 0.05, 1.2)
    x += ga.modal(n, SR, 0.17, [78, 130], [0.06, 0.035], [0.9, 0.4], rng)
    x += ga.band_noise(rng, n, SR, 900, 5200) * ga.bump(n, SR, 0.25, 0.05, 0.12) * 0.35
    x += noise_hit(n, rng, 0.37, 120, 900, 0.03, 0.5)
    x = ga.reverb(x, rng, SR, 0.25, 0.2, 0.15, 0.08)
    return ga.finish(x, fade_out=0.1)


def hit_metal(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.7)
    base = rng.uniform(560, 700)
    x = ga.modal(n, SR, 0.006, [base, base * 1.52, base * 2.31, base * 3.42, base * 4.9], [0.16, 0.12, 0.08, 0.05, 0.03], [1.0, 0.7, 0.55, 0.4, 0.25], rng)
    x += noise_hit(n, rng, 0.006, 1500, 9000, 0.006, 0.9)
    x += ga.modal(n, SR, 0.006, [150], [0.04], [0.8], rng)
    x = ga.reverb(x, rng, SR, 0.4, 0.3, 0.25, 0.12)
    return ga.finish(x, fade_out=0.15)


def hit_wood(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.5)
    base = rng.uniform(170, 220)
    x = ga.modal(n, SR, 0.006, [base, base * 1.9, base * 3.1, base * 4.7], [0.06, 0.045, 0.03, 0.02], [1.0, 0.7, 0.45, 0.25], rng)
    x += noise_hit(n, rng, 0.006, 700, 5000, 0.012, 0.7)
    x += noise_hit(n, rng, 0.03, 1500, 6000, 0.02, 0.2)
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.2, 0.1)
    return ga.finish(x, fade_out=0.1)


def hit_bone(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.45)
    x = np.zeros(n)
    for k in range(3):
        f = rng.uniform(780, 1500)
        x += ga.modal(n, SR, 0.006 + k * rng.uniform(0.018, 0.035), [f, f * 2.4], [0.022, 0.012], [1.0 / (k + 1), 0.4 / (k + 1)], rng)
    x += noise_hit(n, rng, 0.006, 900, 6000, 0.008, 0.7)
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.2, 0.1)
    return ga.finish(x, fade_out=0.1)


def hit_stone(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.55)
    x = ga.modal(n, SR, 0.006, [rng.uniform(95, 120), rng.uniform(260, 330), rng.uniform(600, 760)], [0.07, 0.04, 0.02], [1.0, 0.6, 0.35], rng)
    x += noise_hit(n, rng, 0.006, 300, 4500, 0.025, 1.0)
    x += noise_hit(n, rng, 0.09, 1200, 5000, 0.03, 0.18)  # grit trickles off
    x = ga.reverb(x, rng, SR, 0.4, 0.35, 0.25, 0.14)
    return ga.finish(x, fade_out=0.12)


def hit_fur(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.5)
    t = ga.axis(n, SR)
    x = ga.modal(n, SR, 0.006, [rng.uniform(85, 105), rng.uniform(170, 210)], [0.05, 0.03], [1.0, 0.5], rng)
    x += noise_hit(n, rng, 0.006, 150, 1600, 0.03, 0.9)
    f = rng.uniform(520, 600) * np.interp(t, [0.0, 0.05, 0.1, 0.24], [0.9, 0.9, 1.35, 0.8])
    x += voiced(n, f, 0.05, 0.16, rng, [(700, 1500, 1.0), (1800, 2800, 0.5)], rough=0.15, vibrato=0.01, breath=0.3) * 0.45
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.2, 0.1)
    return ga.finish(x, fade_out=0.12)


def hit_wing(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.4)
    t = ga.axis(n, SR)
    x = noise_hit(n, rng, 0.006, 500, 3500, 0.02, 1.0)
    x += noise_hit(n, rng, 0.07, 400, 2500, 0.025, 0.45)  # the wing flaps back
    x += ga.modal(n, SR, 0.006, [rng.uniform(210, 260)], [0.03], [0.6], rng)
    f = rng.uniform(2500, 2900) * np.interp(t, [0.0, 0.04, 0.16], [0.9, 1.15, 0.8])
    x += np.sin(ga.TAU * np.cumsum(f) / SR) * ga.bump(n, SR, 0.03, 0.015, 0.1) * 0.3
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.2, 0.1)
    return ga.finish(x, fade_out=0.1)


def hit_chitin(seed):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.45)
    x = np.zeros(n)
    for start, amp in ((0.006, 1.0), (0.028, 0.5), (0.052, 0.3)):  # the shell cracks
        f = rng.uniform(420, 640)
        x += ga.modal(n, SR, start, [f, f * 2.7, f * 4.3], [0.02, 0.012, 0.008], [amp, amp * 0.6, amp * 0.3], rng)
        x += noise_hit(n, rng, start, 1200, 7000, 0.006, amp * 0.7)
    x += noise_hit(n, rng, 0.006, 120, 900, 0.035, 0.7)
    x += ga.band_noise(rng, n, SR, 2500, 7000) * ga.bump(n, SR, 0.07, 0.03, 0.14) * 0.18
    x = ga.reverb(x, rng, SR, 0.3, 0.25, 0.2, 0.1)
    return ga.finish(x, fade_out=0.1)


def ironclad_death(seed=11100):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.7)
    x = np.zeros(n)
    for k, start in enumerate((0.02, 0.16, 0.27, 0.46, 0.6, 0.71, 0.79)):
        base = rng.uniform(380, 900)
        amp = 1.0 / (1 + 0.25 * k)
        x += ga.modal(n, SR, start, [base, base * 1.49, base * 2.6, base * 3.7], [0.2, 0.13, 0.08, 0.05], [amp, amp * 0.7, amp * 0.5, amp * 0.3], rng)
        x += noise_hit(n, rng, start, 1200, 8000, 0.01, 0.6 * amp)
    x += ga.modal(n, SR, 0.46, [62, 118], [0.12, 0.06], [1.6, 0.6], rng)
    x = ga.reverb(x, rng, SR, 0.6, 0.5, 0.4, 0.16)
    return ga.finish(x, fade_out=0.35)


def drone_death(seed=11200):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.8)
    t = ga.axis(n, SR)
    f = np.interp(t, [0.0, 0.75], [240, 70])
    phase = ga.TAU * np.cumsum(f) / SR
    whir = sum(np.sin(h * phase) / h for h in range(1, 9))
    x = whir * (0.6 + 0.4 * np.sin(phase * 0.25)) * ga.bump(n, SR, 0.01, 0.03, 0.75) * 0.5
    for start, amp in ((0.78, 1.0), (0.95, 0.5), (1.06, 0.3)):
        base = rng.uniform(420, 700)
        x += ga.modal(n, SR, start, [base, base * 1.7, base * 2.9], [0.12, 0.08, 0.05], [amp, amp * 0.6, amp * 0.4], rng)
        x += noise_hit(n, rng, start, 500, 7000, 0.03, amp)
    x += ga.modal(n, SR, 0.78, [70], [0.1], [1.3], rng)
    for _ in range(9):  # sparks
        x += noise_hit(n, rng, rng.uniform(0.85, 1.45), 3000, 11000, 0.006, rng.uniform(0.1, 0.35))
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.12)
    return ga.finish(x, fade_out=0.3)


def ram_death(seed=11300):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.9)
    x = np.zeros(n)
    for start, amp in ((0.02, 0.9), (0.13, 0.5), (0.3, 0.7), (0.62, 1.1), (0.74, 0.6), (0.93, 0.4)):
        base = rng.uniform(110, 210)
        x += ga.modal(n, SR, start, [base, base * 2.1, base * 3.6], [0.09, 0.05, 0.03], [amp, amp * 0.6, amp * 0.3], rng)
        x += noise_hit(n, rng, start, 600, 6000, 0.03, amp * 0.8)
    x += ga.modal(n, SR, 0.62, [55, 92], [0.16, 0.08], [1.6, 0.8], rng)
    x += ga.band_noise(rng, n, SR, 200, 2500) * ga.bump(n, SR, 0.6, 0.05, 0.5) * 0.25
    x = ga.reverb(x, rng, SR, 0.6, 0.5, 0.35, 0.16)
    return ga.finish(x, fade_out=0.35)


def bat_death(seed=11400):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.75)
    t = ga.axis(n, SR)
    f = np.interp(t, [0.0, 0.06, 0.4], [2300, 2900, 1200]) * (1 + 0.05 * np.sin(ga.TAU * 34 * t))
    x = np.sin(ga.TAU * np.cumsum(f) / SR) * ga.bump(n, SR, 0.01, 0.02, 0.34)
    x += 0.35 * np.sin(ga.TAU * np.cumsum(f * 1.98) / SR) * ga.bump(n, SR, 0.01, 0.02, 0.25)
    x += noise_hit(n, rng, 0.42, 150, 1500, 0.03, 0.4)
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.18)
    return ga.finish(x, fade_out=0.15)


def spider_death(seed=11500):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.1)
    t = ga.axis(n, SR)
    x = ga.band_noise(rng, n, SR, 2200, 7500) * ga.bump(n, SR, 0.01, 0.05, 0.4) * (0.7 + 0.3 * np.sin(ga.TAU * 41 * t)) * 0.7
    for k in range(9):
        f = rng.uniform(900, 2200)
        x += ga.modal(n, SR, 0.32 + k * 0.045 + rng.uniform(0, 0.02), [f], [0.012], [0.6 * (1 - k / 12)], rng)
    x += noise_hit(n, rng, 0.4, 120, 900, 0.05, 0.7)
    x = ga.reverb(x, rng, SR, 0.4, 0.35, 0.3, 0.15)
    return ga.finish(x, fade_out=0.2)


def skeleton_death(seed=11600):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.4)
    x = np.zeros(n)
    at = 0.01
    for k in range(18):
        f = rng.uniform(520, 1700)
        amp = rng.uniform(0.4, 1.0) * (1 - k / 24)
        x += ga.modal(n, SR, at, [f, f * 2.35], [0.03, 0.015], [amp, amp * 0.4], rng)
        x += noise_hit(n, rng, at, 900, 5000, 0.005, amp * 0.4)
        at += rng.uniform(0.02, 0.07) * (1 + k * 0.04)
    x += noise_hit(n, rng, 0.22, 100, 700, 0.05, 0.6)
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.16)
    return ga.finish(x, fade_out=0.25)


def troll_death(seed=11700):
    rng = np.random.default_rng(seed)
    n = ga.secs(3.0)
    t = ga.axis(n, SR)
    f = np.interp(t, [0.0, 0.25, 1.3], [78, 92, 44])
    x = voiced(n, f, 0.03, 1.2, rng, [(120, 420, 1.0), (450, 900, 0.6), (1000, 1700, 0.2)], rough=0.35, vibrato=0.02, breath=0.35)
    for start, amp in ((1.35, 1.8), (1.62, 0.6)):
        x += ga.modal(n, SR, start, [42, 74, 120], [0.28, 0.16, 0.08], [amp, amp * 0.6, amp * 0.3], rng)
        x += noise_hit(n, rng, start, 80, 1800, 0.09, amp * 0.6)
    x += ga.band_noise(rng, n, SR, 400, 3500) * ga.bump(n, SR, 1.38, 0.08, 0.7) * 0.18  # stones and dust
    x = ga.reverb(x, rng, SR, 1.2, 1.0, 0.6, 0.28, predelay=0.02)
    return ga.finish(x, fade_out=0.5)


def main():
    sounds = [("raid_horn", raid_horn), ("warn_tone", warn_tone), ("war_cry", war_cry), ("dodge_roll", dodge_roll)]
    for name, fn, seed in (("hit_metal", hit_metal, 10500), ("hit_wood", hit_wood, 10600), ("hit_bone", hit_bone, 10700), ("hit_stone", hit_stone, 10800),
                           ("hit_fur", hit_fur, 10900), ("hit_wing", hit_wing, 11000), ("hit_chitin", hit_chitin, 11050)):
        sounds += [(f"{name}_{i + 1}", (lambda g, s: (lambda: g(s)))(fn, seed + i)) for i in range(2)]
    sounds += [("ironclad_death", ironclad_death), ("drone_death", drone_death), ("ram_death", ram_death), ("bat_death", bat_death),
               ("spider_death", spider_death), ("skeleton_death", skeleton_death), ("troll_death", troll_death)]
    for name, fn in sounds:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        rms = 20 * math.log10(max(1e-9, float(np.sqrt(np.mean(np.square(x))))))
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS  rms {rms:5.1f}")


if __name__ == "__main__":
    main()
