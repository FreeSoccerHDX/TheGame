"""Generates the audio of roadmap stage 49 part 2 (ambience layers, building loops, situation music)
procedurally, with the helpers of tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_ambience.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/amb_birds.wav      day layer: birds in the trees, a little leaf rustle   (mono 22.05 kHz, 40 s loop)
  sfx/amb_crickets.wav   night layer: crickets, a distant owl now and then     (mono 22.05 kHz, 24 s loop)
  sfx/amb_wind.wav       wind in gusts (open land, mountains, storms)          (mono 22.05 kHz, 30 s loop)
  sfx/amb_cave.wav       cave: low rumble, dripping water in a stone room      (mono 22.05 kHz, 30 s loop)
  sfx/loop_mill.wav      a working mill: creaking sails, grinding millstone     (mono 44.1 kHz, 8 s loop)
  sfx/loop_sawmill.wav   a working sawmill: blade whine, cutting rasp         (mono 44.1 kHz, 6 s loop)
  sfx/loop_steam.wav     a running steam engine: chuffs, hiss, crank clank    (mono 44.1 kHz, 4 s loop)
  music/music_danger.wav danger music: drums, ostinato bass, tense strings    (stereo 22.05 kHz, 28.8 s loop)
  music/music_cave.wav   cave music: dark drones, slow low bells              (stereo 22.05 kHz, 40 s loop)
Every file is a seamless loop: circular filtering, events wrapped around the end, and a 'smpl' chunk
(Godot convention, loop end exclusive). Peak -3 dBFS. Fixed seeds: byte-identical on every run.
The ids (file names) are Sfx ids in src/Core/AudioManager.cs, so asset packs can replace them.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR, MSR, TAU = ga.SR, ga.MSR, ga.TAU
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def unit(x):
    return x / (ga.rms(x) + 1e-12)


def loop_noise(rng, n, sr, lo, hi, order=2):
    """Periodic band noise (one FFT over the whole loop), unit RMS."""
    return unit(ga.spectral(rng.standard_normal(n), sr, ga.bandpass(lo, hi, order), circular=True))


def slow_curve(rng, n, sr, hz):
    """Smooth positive random curve that wraps around the loop (lowpassed noise)."""
    c = ga.spectral(rng.standard_normal(n), sr, ga.lowpass(hz, 2), circular=True)
    return c / (np.max(np.abs(c)) + 1e-12)


# ---------------------------------------------------------------- ambience layers
def amb_birds(seed=4901):
    sr = MSR
    rng = np.random.default_rng(seed)
    n = ga.secs(40.0, sr)
    period = n / sr
    leaves = loop_noise(rng, n, sr, 2000, 7000) * (0.5 + 0.5 * np.abs(slow_curve(rng, n, sr, 0.4))) * 0.03
    birds = np.zeros(n)
    for t0 in np.sort(rng.uniform(0.0, period, 26)):
        call = ga.bird_call(rng, sr, int(rng.integers(0, 4)))
        amp = rng.uniform(0.12, 0.45)
        if amp < 0.22:
            call = ga.spectral(call, sr, ga.lowpass(4200, 2))
        ga.add_at(birds, ga.secs(t0, sr), call * amp, wrap=True)
    birds += 0.35 * ga.circular_convolve(birds, ga.reverb_ir(rng, sr, 1.8, 1.4, 0.7, predelay=0.02))
    return ga.finish_loop(birds + leaves, sr, -3.0, lo=300.0, hi=8000.0)


def cricket_chirp(rng, sr, f):
    """One chirp: 3-5 pulses of a ~4.5 kHz carrier."""
    pulses = int(rng.integers(3, 6))
    pulse, gap = 0.012, 0.009
    n = ga.secs(pulses * (pulse + gap) + 0.02, sr)
    t = ga.axis(n, sr)
    env = np.zeros(n)
    for i in range(pulses):
        env += ga.bump(n, sr, i * (pulse + gap), pulse * 0.3, pulse * 0.7)
    return np.sin(TAU * f * t) * env


def amb_crickets(seed=4902):
    sr = MSR
    rng = np.random.default_rng(seed)
    n = ga.secs(24.0, sr)
    period = n / sr
    x = np.zeros(n)
    # A handful of crickets, each with its own pitch, rate, level and a slow on/off.
    for c in range(7):
        f = rng.uniform(3900, 5200)
        rate = rng.uniform(1.6, 3.2)  # chirps per second
        amp = rng.uniform(0.15, 0.6) * (0.5 if c > 3 else 1.0)
        mood = 0.5 + 0.5 * np.sin(TAU * int(rng.integers(1, 4)) * ga.axis(n, sr) / period + rng.uniform(0, TAU))
        layer = np.zeros(n)
        t0 = rng.uniform(0, 1.0 / rate)
        while t0 < period:
            ga.add_at(layer, ga.secs(t0, sr), cricket_chirp(rng, sr, f) * rng.uniform(0.7, 1.0), wrap=True)
            t0 += 1.0 / rate * rng.uniform(0.92, 1.08)
        if amp < 0.3:
            layer = ga.spectral(layer, sr, ga.lowpass(4600, 2), circular=True)
        x += layer * amp * mood
    # A distant owl twice per loop.
    for t0 in (period * 0.31, period * 0.78):
        n2 = ga.secs(1.6, sr)
        owl = np.zeros(n2)
        for k, (s, d) in enumerate(((0.0, 0.32), (0.55, 0.18), (0.8, 0.5))):
            m = ga.secs(d, sr)
            tt = ga.axis(m, sr)
            f = 420 * (1.0 - 0.06 * tt / d) * (0.97 if k == 1 else 1.0)
            seg = np.sin(TAU * np.cumsum(f) / sr) * np.sin(np.pi * tt / d) ** 2
            ga.add_at(owl, ga.secs(s, sr), seg)
        ga.add_at(x, ga.secs(t0, sr), ga.spectral(owl, sr, ga.lowpass(900, 2)) * 0.18, wrap=True)
    x += 0.3 * ga.circular_convolve(x, ga.reverb_ir(rng, sr, 1.5, 1.2, 0.6, predelay=0.02))
    hum = loop_noise(rng, n, sr, 60, 300) * 0.02  # night air
    return ga.finish_loop(x + hum, sr, -3.0, lo=50.0, hi=8500.0)


def amb_wind(seed=4903):
    sr = MSR
    rng = np.random.default_rng(seed)
    n = ga.secs(30.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    gust = 0.55 + 0.25 * np.sin(TAU * 2 * t / period + 0.3) + 0.15 * np.sin(TAU * 5 * t / period + 1.9) \
        + 0.08 * np.sin(TAU * 9 * t / period + 4.4)
    low = unit(ga.spectral(rng.standard_normal(n), sr, lambda f: ga.lowpass(300, 1)(f) * ga.highpass(50, 2)(f), circular=True))
    mid = loop_noise(rng, n, sr, 400, 1300)
    # A whistling band that moves with the gusts (two fixed bands crossfaded).
    w1, w2 = loop_noise(rng, n, sr, 700, 760, 4), loop_noise(rng, n, sr, 950, 1010, 4)
    whistle = (w1 * (1 - gust) + w2 * gust) * gust ** 4 * 0.03
    x = low * gust ** 1.4 * 0.32 + mid * gust ** 3 * 0.06 + whistle
    return ga.finish_loop(x, sr, -3.0, lo=40.0, hi=5000.0)


def amb_cave(seed=4904):
    sr = MSR
    rng = np.random.default_rng(seed)
    n = ga.secs(30.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    rumble = unit(ga.spectral(rng.standard_normal(n), sr, lambda f: ga.lowpass(140, 2)(f) * ga.highpass(30, 2)(f), circular=True))
    rumble *= 0.8 + 0.2 * np.sin(TAU * 3 * t / period)
    air = loop_noise(rng, n, sr, 200, 900) * 0.15
    drips = np.zeros(n)
    for t0 in rng.uniform(0.0, period, 22):
        f0 = math.exp(rng.uniform(math.log(900), math.log(2400)))
        m = ga.secs(0.12, sr)
        seg = ga.glide(m, sr, 0.0, f0, f0 * 1.6, 0.02, 0.025, rng.uniform(0.3, 1.0))
        ga.add_at(drips, ga.secs(t0, sr), seg, wrap=True)
    wet = ga.circular_convolve(drips, ga.reverb_ir(rng, sr, 3.0, 2.6, 1.6, predelay=0.04))
    x = rumble * 0.5 + air + drips * 0.35 + unit(wet) * ga.rms(drips) * 0.9
    return ga.finish_loop(x, sr, -3.0, lo=30.0, hi=7000.0)


# ---------------------------------------------------------------- building loops (positional, mono)
def loop_mill(seed=4911):
    """Creaking sail shaft (two turns per loop), a grinding stone, wooden gear knocks."""
    sr = SR
    rng = np.random.default_rng(seed)
    n = ga.secs(8.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    grind = unit(ga.spectral(rng.standard_normal(n), sr, ga.bandpass(80, 600, 2), circular=True))
    grind *= 0.75 + 0.25 * np.sin(TAU * 8 * t / period)  # stone wobble
    grit = loop_noise(rng, n, sr, 1500, 5000) * (0.5 + 0.5 * np.abs(slow_curve(rng, n, sr, 3.0)))
    x = grind * 0.35 + grit * 0.04
    # Wooden gear teeth: soft knocks, 12 per loop.
    for k in range(12):
        m = ga.secs(0.12, sr)
        seg = ga.modal(m, sr, 0.0, [310, 690, 1210], [0.03, 0.02, 0.012], [1.0, 0.4, 0.2], rng) * 0.35
        ga.add_at(x, ga.secs(k * period / 12 + rng.uniform(-0.01, 0.01), sr), seg, wrap=True)
    # Creak of the shaft twice per loop.
    for k in range(2):
        m = ga.secs(0.9, sr)
        tt = ga.axis(m, sr)
        f = 180 + 60 * np.sin(np.pi * tt / 0.9)
        saw = np.sign(np.sin(TAU * np.cumsum(f) / sr))
        creak = ga.spectral(saw, sr, ga.bandpass(300, 2500, 2)) * np.sin(np.pi * tt / 0.9) ** 2 * 0.12
        ga.add_at(x, ga.secs(k * period / 2 + 1.3, sr), creak, wrap=True)
    return ga.finish_loop(x, sr, -3.0, lo=50.0, hi=9000.0)


def loop_sawmill(seed=4912):
    """Circular blade whine with cutting rasps (three cuts per loop) and a belt rumble."""
    sr = SR
    rng = np.random.default_rng(seed)
    n = ga.secs(6.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    cut = np.zeros(n)
    for k in range(3):
        cut += ga.bump(n, sr, k * 2.0 + 0.2, 0.25, 1.3)
    # Harmonics of a fixed base with whole cycles per loop (seamless).
    base = round(330 * period) / period
    phase = TAU * base * t
    whine = sum(np.sin(h * phase + rng.uniform(0, TAU)) / h for h in range(1, 7))
    whine = unit(whine) * (0.25 + 0.2 * cut)
    rasp = loop_noise(rng, n, sr, 1800, 7000) * (0.6 + 0.4 * np.abs(np.sin(TAU * round(38 * period) * t / period)))
    rumble = loop_noise(rng, n, sr, 50, 220)
    x = whine * 0.25 + rasp * cut * 0.22 + rumble * 0.12
    return ga.finish_loop(x, sr, -3.0, lo=45.0, hi=10000.0)


def loop_steam(seed=4913):
    """Steam engine: four chuffs per second-pair, a steady hiss, crank clanks."""
    sr = SR
    rng = np.random.default_rng(seed)
    n = ga.secs(4.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    hiss = loop_noise(rng, n, sr, 2500, 9000) * 0.05
    chuff_src = loop_noise(rng, n, sr, 150, 2500)
    env = np.zeros(n)
    beats = 8  # two strokes per turn, one turn per second
    for k in range(beats):
        env += ga.bump(n, sr, k * period / beats, 0.015, 0.22) * (1.0 if k % 2 == 0 else 0.8)
    x = chuff_src * env * 0.45 + hiss
    for k in range(4):
        m = ga.secs(0.15, sr)
        seg = ga.modal(m, sr, 0.0, [520, 1340, 2650], [0.04, 0.025, 0.015], [1.0, 0.5, 0.3], rng) * 0.25
        ga.add_at(x, ga.secs(k * period / 4 + 0.36, sr), seg, wrap=True)
    thump = np.sin(TAU * round(48 * period) / period * t) * (0.5 + 0.5 * np.cos(TAU * 4 * t / period)) * 0.12
    return ga.finish_loop(x + thump, sr, -3.0, lo=40.0, hi=11000.0)


# ---------------------------------------------------------------- situation music (stereo)
def drum(rng, sr, f, tau, amp):
    m = ga.secs(1.2, sr)
    x = ga.glide(m, sr, 0.0, f * 1.8, f, 0.03, tau, amp)
    x += ga.band_noise(rng, m, sr, 80, 1200) * ga.decay_env(m, sr, 0.0, 0.03, 0.001) * amp * 0.3
    return x


def string_note(rng, f, length, sr):
    """Bowed tone: detuned saws through a lowpass, with a swell."""
    t = ga.axis(length, sr)
    w = np.zeros(length)
    for cents in (-7, 0, 7):
        ff = f * 2 ** ((cents + rng.uniform(-2, 2)) / 1200)
        for h in range(1, 10):
            if ff * h > 5000:
                break
            w += np.sin(TAU * ff * h * t + rng.uniform(0, TAU)) / h
    w = ga.spectral(w, sr, ga.lowpass(1800, 2))
    return w * ga.onset(t, 0.08) * np.cos(0.5 * np.pi * np.clip((t - (length / sr - 0.12)) / 0.12, 0, 1)) ** 2


def music_danger(seed=4921):
    sr = MSR
    rng = np.random.default_rng(seed)
    bpm = 100.0
    beat = 60.0 * sr / bpm
    bars = 12
    n = int(round(bars * 4 * beat))
    drums, bass, strings, hits = (np.zeros((n, 2)) for _ in range(4))
    # D minor: i - VI - VII - i ... (roots as MIDI)
    roots = [38, 38, 34, 36, 38, 38, 41, 40, 38, 34, 36, 37]
    for b in range(bars):
        r = roots[b]
        bar0 = b * 4 * beat
        # Drums: low taiko on 1 and 3 (+ an off-beat), toms on the "and" of 4.
        for pos, f, a, pan in ((0.0, 55, 1.0, 0.0), (1.5, 62, 0.55, -0.3), (2.0, 55, 0.85, 0.0), (3.5, 82, 0.5, 0.35), (3.75, 82, 0.4, 0.35)):
            ga.place_stereo(drums, int(round(bar0 + pos * beat)), drum(rng, sr, f, 0.22, a), pan)
        # Ostinato bass in eighths: root, root, fifth, root, octave, root, fifth, minor third.
        for i, step in enumerate((0, 0, 7, 0, 12, 0, 7, 3)):
            length = int(round(beat * 0.45))
            tt = ga.axis(length, sr)
            f = ga.midi_hz(r + step)
            v = (np.sin(TAU * f * tt) + 0.4 * np.sin(TAU * 2 * f * tt) + 0.2 * np.sin(TAU * 3 * f * tt))
            v *= ga.onset(tt, 0.004) * np.exp(-tt / 0.18)
            ga.place_stereo(bass, int(round(bar0 + i * beat / 2)), v * (1.0 if i % 2 == 0 else 0.75), 0.0)
        # Tense strings: minor triad + a semitone rub on every second bar.
        notes = [r + 24, r + 27, r + 31] + ([r + 32] if b % 2 else [])
        length = int(round(4 * beat))
        for k, note in enumerate(notes):
            ga.place_stereo(strings, int(round(bar0)), string_note(rng, ga.midi_hz(note), length, sr) * (0.6 if k == 3 else 1.0), (-0.6, 0.0, 0.6, 0.3)[k])
        # A metallic hit every four bars.
        if b % 4 == 3:
            m = ga.secs(2.0, sr)
            hit = ga.modal(m, sr, 0.0, [410, 1130, 2210, 3580], [0.7, 0.4, 0.25, 0.15], [1.0, 0.6, 0.4, 0.2], rng)
            ga.place_stereo(hits, int(round(bar0 + 3 * beat)), hit, rng.uniform(-0.4, 0.4))
    layers = [(drums, 0.12, 0.25), (bass, 0.07, 0.1), (strings, 0.06, 0.6), (hits, 0.02, 0.8)]
    dry, send = np.zeros((n, 2)), np.zeros((n, 2))
    for layer, target, send_level in layers:
        layer *= target / ga.rms(layer)
        dry += layer
        send += layer * send_level
    wet = np.stack([ga.circular_convolve(send[:, c], ga.reverb_ir(rng, sr, 2.5, 2.0, 1.0, predelay=0.02)) for c in range(2)], axis=1)
    return ga.finish_loop(dry + 0.5 * wet, sr, -3.0, lo=35.0, hi=8000.0)


def music_cave(seed=4922):
    sr = MSR
    rng = np.random.default_rng(seed)
    n = ga.secs(40.0, sr)
    t = ga.axis(n, sr)
    period = n / sr
    drone = np.zeros((n, 2))
    # Drones on whole-loop frequencies (periodic), slowly beating pairs: D1/A1/D2 with a dark minor second.
    for note, amp in ((38, 1.0), (45, 0.5), (50, 0.35), (51, 0.12)):
        f = round(ga.midi_hz(note) * period) / period
        for side, det in ((0, -1), (1, 1)):
            fd = f + det * 2.0 / period  # beats twice per loop
            w = np.zeros(n)
            for h in range(1, 6):
                w += np.sin(TAU * fd * h * t + rng.uniform(0, TAU)) / h ** 1.5
            drone[:, side] += w * amp
    swell = 0.7 + 0.3 * np.sin(TAU * 2 * t / period + 0.5)
    drone *= swell[:, None]
    bells = np.zeros((n, 2))
    for k, note in enumerate((62, 65, 57, 69, 62)):
        m = ga.secs(5.0, sr)
        f = ga.midi_hz(note)
        seg = ga.tone(m, sr, 0.0, f, 2.2, 1.0, rng.uniform(0, TAU), attack=0.01) + ga.tone(m, sr, 0.0, f * 2.76, 0.8, 0.25, rng.uniform(0, TAU), attack=0.01)
        ga.place_stereo(bells, ga.secs(k * period / 5 + 2.0, sr), seg, rng.uniform(-0.6, 0.6))
    air = np.stack([loop_noise(rng, n, sr, 300, 1500), loop_noise(rng, n, sr, 300, 1500)], axis=1) * slow_curve(rng, n, sr, 0.2)[:, None] ** 2
    layers = [(drone, 0.12, 0.4), (bells, 0.035, 0.9), (air, 0.01, 0.5)]
    dry, send = np.zeros((n, 2)), np.zeros((n, 2))
    for layer, target, send_level in layers:
        layer *= target / ga.rms(layer)
        dry += layer
        send += layer * send_level
    wet = np.stack([ga.circular_convolve(send[:, c], ga.reverb_ir(rng, sr, 5.0, 4.5, 2.5, predelay=0.05)) for c in range(2)], axis=1)
    return ga.finish_loop(dry + 0.7 * wet, sr, -3.0, lo=30.0, hi=6000.0)


# ---------------------------------------------------------------- main
def main():
    jobs = [
        ("sfx", "amb_birds", amb_birds, MSR), ("sfx", "amb_crickets", amb_crickets, MSR),
        ("sfx", "amb_wind", amb_wind, MSR), ("sfx", "amb_cave", amb_cave, MSR),
        ("sfx", "loop_mill", loop_mill, SR), ("sfx", "loop_sawmill", loop_sawmill, SR), ("sfx", "loop_steam", loop_steam, SR),
        ("music", "music_danger", music_danger, MSR), ("music", "music_cave", music_cave, MSR),
    ]
    for folder, name, make, sr in jobs:
        x = make()
        data, loop = ga.loop_file(x)
        path = OUT / folder / (name + ".wav")
        ga.write_wav(path, data, sr, loop)
        print(f"{folder}/{name}.wav  {x.shape[0] / sr:5.1f} s loop  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
