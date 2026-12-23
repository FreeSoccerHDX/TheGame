"""Generates all sound effects and the music of the prototype procedurally (no samples).

Usage:  python tools/generate_audio.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/<id>.wav, sfx/<id>_<n>.wav   mono 44.1 kHz 16-bit PCM, loudness -22 dB(A) or peak -1 dBFS, variants numbered from 1
  music/explore.wav                stereo 22.05 kHz loop, 72 s (80 BPM, 24 bars), peak -3 dBFS
  music/ambience.wav               mono 22.05 kHz loop, 45 s: wind, leaves and the odd bird
Loops are rendered circularly (every tail wraps around to the start), so they are seamless by
construction. Their files carry a 'smpl' chunk with Godot's convention (loop end exclusive) and
LOOP_PAD wrap-around samples before and after the loop, so interpolation at the seam is clean too.
Every sound uses fixed seeds: the output is byte-identical on every run.
"""
import math
import struct
import sys
from pathlib import Path

import numpy as np

SR = 44100   # sound effects
MSR = 22050  # music and ambience
LOOP_PAD = 16
LOUD_DB = -22.0  # loudness of every one-shot (loudest 125 ms, A-weighted); the mix is in src/Game/AudioMix49.cs
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"
TAU = 2.0 * math.pi


# ---------------------------------------------------------------- wav output
def write_wav(path, data, sr, loop=None):
    """Writes 16-bit PCM. data: (n,) or (n, channels) floats in -1..1; loop: (begin, end) frames."""
    data = np.asarray(data, dtype=np.float64)
    channels = 1 if data.ndim == 1 else data.shape[1]
    pcm = np.clip(np.round(data * 32767.0), -32768, 32767).astype("<i2").tobytes()
    chunks = [(b"fmt ", struct.pack("<HHIIHH", 1, channels, sr, sr * channels * 2, channels * 2, 16))]
    if loop is not None:
        smpl = struct.pack("<9I", 0, 0, round(1e9 / sr), 60, 0, 0, 0, 1, 0)
        smpl += struct.pack("<6I", 0, 0, int(loop[0]), int(loop[1]), 0, 0)
        chunks.append((b"smpl", smpl))
    chunks.append((b"data", pcm))
    body = bytearray(b"WAVE")
    for cid, payload in chunks:
        body += cid + struct.pack("<I", len(payload)) + payload
        if len(payload) % 2:
            body += b"\0"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(b"RIFF" + struct.pack("<I", len(body)) + bytes(body))


# ---------------------------------------------------------------- dsp helpers
def secs(d, sr=SR):
    return int(round(d * sr))


def axis(n, sr=SR):
    return np.arange(n) / sr


def next_pow2(n):
    return 1 << (int(n) - 1).bit_length()


def lowpass(fc, order=2):
    return lambda f: 1.0 / np.sqrt(1.0 + (f / fc) ** (2 * order))


def highpass(fc, order=2):
    return lambda f: 1.0 / np.sqrt(1.0 + (fc / np.maximum(f, 1e-3)) ** (2 * order))


def bandpass(lo, hi, order=2):
    lp, hp = lowpass(hi, order), highpass(lo, order)
    return lambda f: lp(f) * hp(f)


def spectral(x, sr, gain, circular=False):
    """Zero-phase filter: multiplies the spectrum by gain(freqs). Works on (n,) or (n, ch).
    circular=True filters a loop in place (no padding, so the result wraps seamlessly)."""
    n = x.shape[0]
    m = n if circular else next_pow2(2 * n)
    g = gain(np.fft.rfftfreq(m, 1.0 / sr))
    if x.ndim > 1:
        g = g[:, None]
    return np.fft.irfft(np.fft.rfft(x, m, axis=0) * g, m, axis=0)[:n]


def band_noise(rng, n, sr, lo=None, hi=None, order=2):
    """Gaussian noise limited to lo..hi Hz, scaled to unit RMS."""
    x = rng.standard_normal(n)
    if lo and hi:
        x = spectral(x, sr, bandpass(lo, hi, order))
    elif hi:
        x = spectral(x, sr, lowpass(hi, order))
    elif lo:
        x = spectral(x, sr, highpass(lo, order))
    return x / (np.sqrt(np.mean(x * x)) + 1e-12)


def onset(t, attack):
    """0 before t = 0, then a sine-shaped rise over attack seconds."""
    return np.sin(0.5 * np.pi * np.clip(t / max(attack, 1e-6), 0.0, 1.0)) ** 2


def decay_env(n, sr, start, tau, attack=0.001):
    t = axis(n, sr) - start
    return onset(t, attack) * np.exp(-np.maximum(t, 0.0) / tau)


def bump(n, sr, start, rise, fall):
    """Smooth swell: sine rise over `rise`, cosine fall over `fall` (zero elsewhere)."""
    t = axis(n, sr) - start
    up = onset(t, rise)
    down = np.cos(0.5 * np.pi * np.clip((t - rise) / fall, 0.0, 1.0)) ** 2
    return np.where(t < rise, up, down) * (t >= 0)


def tone(n, sr, start, f, tau, amp=1.0, phase=0.0, attack=0.0008):
    t = np.maximum(axis(n, sr) - start, 0.0)
    return amp * decay_env(n, sr, start, tau, attack) * np.sin(TAU * f * t + phase)


def glide(n, sr, start, f0, f1, time, tau, amp=1.0, attack=0.001):
    """Decaying sine whose pitch moves exponentially from f0 towards f1 (time constant `time`)."""
    t = np.maximum(axis(n, sr) - start, 0.0)
    f = f1 + (f0 - f1) * np.exp(-t / time)
    return amp * decay_env(n, sr, start, tau, attack) * np.sin(TAU * np.cumsum(f) / sr)


def modal(n, sr, start, freqs, taus, amps, rng, attack=0.0008):
    """A struck body: a few exponentially damped modes with random phases."""
    out = np.zeros(n)
    for f, tau, a in zip(freqs, taus, amps):
        if f < sr * 0.45:
            out += tone(n, sr, start, f, tau, a, rng.uniform(0, TAU), attack)
    return out


def add_at(buf, start, seg, wrap=False):
    """Adds seg into buf at sample `start`; clipped at the ends, or wrapped around for loops."""
    n = buf.shape[0]
    if wrap:
        pos = start % n
        while len(seg):
            k = min(len(seg), n - pos)
            buf[pos:pos + k] += seg[:k]
            seg = seg[k:]
            pos = 0
        return
    if start >= n:
        return
    if start < 0:
        seg = seg[-start:]
        start = 0
    k = min(len(seg), n - start)
    buf[start:start + k] += seg[:k]


def grains(buf, rng, sr, times, amps, fmin, fmax, tmin, tmax, noise=None, noise_share=0.0):
    """Tiny impacts (gravel, splinters, leaves): damped sine pings or slices of a noise source."""
    for t0, a in zip(times, amps):
        tau = rng.uniform(tmin, tmax)
        n = max(8, secs(tau * 6.0, sr))
        tt = axis(n, sr)
        env = np.exp(-tt / tau) * onset(tt, 0.00015)
        if noise is not None and rng.random() < noise_share:
            i = int(rng.integers(0, len(noise) - n))
            seg = noise[i:i + n] * env * 0.7
        else:
            f = math.exp(rng.uniform(math.log(fmin), math.log(fmax)))
            seg = np.sin(TAU * f * tt + rng.uniform(0, TAU)) * env
        add_at(buf, secs(t0, sr), a * seg)


def convolve(x, h):
    m = next_pow2(len(x) + len(h))
    return np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(h, m), m)[:len(x)]


def circular_convolve(x, h):
    return np.fft.irfft(np.fft.rfft(x) * np.fft.rfft(h, len(x)), len(x))


def reverb_ir(rng, sr, length, rt_low, rt_high, predelay=0.012, crossover=1500.0):
    """Diffuse tail: noise whose lows and highs decay with their own RT60, unit energy."""
    n = secs(length, sr)
    t = axis(n, sr)
    w = rng.standard_normal(n)
    low = spectral(w, sr, lowpass(crossover, 2))
    ir = low * np.exp(-6.91 * t / rt_low) + (w - low) * np.exp(-6.91 * t / rt_high)
    ir *= onset(t, 0.004)
    ir = np.concatenate([np.zeros(secs(predelay, sr)), ir])[:n]
    return ir / np.sqrt(np.sum(ir * ir))


def reverb(x, rng, sr, length, rt_low, rt_high, wet, predelay=0.012):
    return x + wet * convolve(x, reverb_ir(rng, sr, length, rt_low, rt_high, predelay))


def a_weight(f):
    """Gain of the A-weighting curve (how loud the ear finds a frequency; 1.0 at 1 kHz)."""
    f2 = np.square(np.asarray(f, dtype=np.float64))
    r = 12194.0 ** 2 * f2 ** 2 / ((f2 + 20.6 ** 2) * np.sqrt((f2 + 107.7 ** 2) * (f2 + 737.9 ** 2)) * (f2 + 12194.0 ** 2) + 1e-30)
    return r * 10 ** (2.0 / 20.0)


def loudness(x, sr=SR, window=0.125):
    """The loudest window of a sound in dBFS, A-weighted."""
    w = spectral(np.concatenate([x, np.zeros(secs(window, sr))]), sr, a_weight)
    c = np.concatenate([[0.0], np.cumsum(w * w)])
    k = secs(window, sr)
    return 10.0 * math.log10(max(float(np.max(c[k:] - c[:-k])) / k, 1e-12))


def finish(x, sr=SR, peak_db=-1.0, fade_out=0.04, loud_db=LOUD_DB):
    """Removes DC/rumble, fades both ends to zero and brings every sound to the same loudness (0.49; before: the same
    peak, so a howl was 10 dB louder than a blow). A sound too short or sharp for it stays at peak_db. loud_db=None: peak only."""
    x = spectral(x, sr, highpass(30.0, 2))
    fi, fo = secs(0.001, sr), secs(fade_out, sr)
    x[:fi] *= np.sin(0.5 * np.pi * np.arange(fi) / fi) ** 2
    x[-fo:] *= np.cos(0.5 * np.pi * np.arange(1, fo + 1) / fo) ** 2
    x = x * (10 ** (peak_db / 20.0) / np.max(np.abs(x)))
    if loud_db is None:
        return x
    return x * 10 ** (min(0.0, loud_db - loudness(x, sr)) / 20.0)


def finish_loop(x, sr, peak_db=-3.0, lo=35.0, hi=None):
    """Circular high-pass (and optional low-pass) of a loop, exact zero mean, peak normalisation."""
    gain = highpass(lo, 2) if hi is None else bandpass(lo, hi, 2)
    x = spectral(x, sr, gain, circular=True)
    x = x - np.mean(x, axis=0)
    return x * (10 ** (peak_db / 20.0) / np.max(np.abs(x)))


def loop_file(x):
    """Loop samples plus wrap-around padding on both sides; returns (data, (loop_begin, loop_end))."""
    data = np.concatenate([x[-LOOP_PAD:], x, x[:LOOP_PAD]], axis=0)
    return data, (LOOP_PAD, LOOP_PAD + x.shape[0])


def midi_hz(m):
    return 440.0 * 2.0 ** ((m - 69) / 12.0)


def pan_gains(p):
    """Constant-power pan, p in -1 (left) .. 1 (right)."""
    a = (p + 1.0) * math.pi / 4.0
    return math.cos(a), math.sin(a)


# ---------------------------------------------------------------- sound effects
def chop_wood(seed):
    """Stone axe biting into a trunk: dull woody knock, short splinter crack, a little forest air."""
    rng = np.random.default_rng(seed)
    n, t0 = secs(0.6), 0.004
    k = rng.uniform(0.88, 1.12)  # thickness of the trunk
    x = modal(n, SR, t0,
              np.array([190, 420, 760, 1180, 1750, 2600]) * k * rng.uniform(0.97, 1.03, 6),
              np.array([0.09, 0.06, 0.042, 0.03, 0.02, 0.012]) * rng.uniform(0.85, 1.15, 6),
              np.array([1.0, 0.8, 0.55, 0.42, 0.3, 0.2]) * rng.uniform(0.8, 1.2, 6), rng)
    x += glide(n, SR, t0, 150 * k, 85 * k, 0.02, 0.05, 0.9)
    x += band_noise(rng, n, SR, 700, 7000) * decay_env(n, SR, t0, 0.0012, 0.0002) * 0.7
    # Fibres splitting right after the hit.
    splinter = band_noise(rng, n, SR, 1500, 9000)
    m = int(rng.integers(6, 12))
    times = t0 + 0.006 + np.cumsum(rng.exponential(0.004, m))
    grains(x, rng, SR, times, 0.8 * np.exp(-(times - t0) / 0.03) * rng.uniform(0.4, 1.0, m),
           2000, 6000, 0.0004, 0.0012, splinter, 0.7)
    x += band_noise(rng, n, SR, 1200, 5000) * decay_env(n, SR, t0 + 0.008, 0.012, 0.002) * 0.25
    x = reverb(x, rng, SR, 0.45, 0.38, 0.18, 0.3)
    return finish(x)


def mine_rock(seed):
    """Stone pick on rock: bright clink, the knock of the rock, gritty crumble of chips."""
    rng = np.random.default_rng(seed)
    n, t0 = secs(0.62), 0.004
    fb = rng.uniform(1900, 2400)
    x = modal(n, SR, t0,
              fb * np.array([1.0, 1.58, 2.31, 3.02, 3.87]) * rng.uniform(0.97, 1.03, 5),
              np.array([0.06, 0.045, 0.03, 0.02, 0.013]) * rng.uniform(0.8, 1.2, 5),
              np.array([1.0, 0.7, 0.55, 0.35, 0.25]) * rng.uniform(0.8, 1.2, 5), rng, attack=0.0003)
    k = rng.uniform(0.9, 1.1)
    x += modal(n, SR, t0, np.array([520, 880, 1350]) * k, [0.03, 0.022, 0.015], [0.7, 0.5, 0.3], rng)
    x += glide(n, SR, t0, 170, 110, 0.015, 0.035, 0.5)
    x += band_noise(rng, n, SR, 2000, 12000) * decay_env(n, SR, t0, 0.001, 0.0001) * 0.6
    # Chips and grit trickling off.
    grit_lo, grit_hi = band_noise(rng, n, SR, 1000, 3000), band_noise(rng, n, SR, 3000, 7000)
    m = int(rng.integers(45, 70))
    times = t0 + 0.01 + np.minimum(rng.exponential(0.08, m), 0.42)
    amps = rng.uniform(0.08, 0.35, m) * np.exp(-(times - t0) / 0.15)
    half = m // 2
    grains(x, rng, SR, times[:half], amps[:half], 1200, 5500, 0.0015, 0.005, grit_lo, 0.6)
    grains(x, rng, SR, times[half:], amps[half:], 1200, 5500, 0.001, 0.004, grit_hi, 0.6)
    rough = np.abs(band_noise(rng, n, SR, None, 120))
    x += band_noise(rng, n, SR, 1000, 5000) * decay_env(n, SR, t0 + 0.004, 0.09, 0.005) * rough * 0.08
    x = reverb(x, rng, SR, 0.4, 0.33, 0.16, 0.25)
    return finish(x)


def tree_fall(seed=3100):
    """Creak, snap, swoosh of the crown, heavy thud at 1.2 s, then settling leaves (1.65 s)."""
    rng = np.random.default_rng(seed)
    n = secs(1.65)
    t = axis(n)
    x = np.zeros(n)

    # Creak (0.03-0.52 s): stick-slip pulses through the resonances of the trunk.
    c0, c1 = 0.03, 0.52
    u = np.clip((t - c0) / (c1 - c0), 0.0, 1.0)
    rate = (32 + 58 * u ** 1.5) * (1 + 0.12 * np.sin(TAU * 3.1 * t))
    phase = np.cumsum(rate) / SR
    pulses = np.zeros(n)
    idx = np.nonzero(np.diff(np.floor(phase)) > 0)[0] + 1
    idx = idx[(t[idx] >= c0) & (t[idx] < c1)]
    pulses[idx] = rng.uniform(0.6, 1.0, len(idx)) * (0.25 + 0.75 * np.sin(0.5 * np.pi * u[idx]) ** 2)
    creak_ir = modal(secs(0.12), SR, 0.0, [230, 410, 690, 1100, 1650, 2400],
                     [0.025, 0.02, 0.016, 0.012, 0.009, 0.006], [0.8, 1.0, 0.8, 0.6, 0.4, 0.25], rng, attack=0.0002)
    creak = convolve(pulses, creak_ir)
    creak *= np.clip((c1 + 0.01 - t) / 0.01, 0.0, 1.0)
    x += creak / (np.max(np.abs(creak)) + 1e-12) * 0.35

    # Snap of the last fibres.
    s0 = 0.52
    x += band_noise(rng, n, SR, 1000, 9000) * decay_env(n, SR, s0, 0.004, 0.0003) * 0.5
    x += modal(n, SR, s0, [300, 640, 1150, 2100], [0.05, 0.035, 0.025, 0.015], [0.5, 0.45, 0.35, 0.25], rng)
    m = int(rng.integers(12, 20))
    times = s0 + np.sort(rng.uniform(0.0, 0.11, m))
    grains(x, rng, SR, times, 0.35 * rng.uniform(0.3, 1.0, m) * np.exp(-(times - s0) / 0.05),
           1500, 6000, 0.0004, 0.0015, band_noise(rng, n, SR, 1500, 9000), 0.7)

    # Swoosh of the falling crown (0.5-1.2 s), louder and brighter as it speeds up.
    w0, hit = 0.5, 1.2
    p = np.clip((t - w0) / (hit - w0), 0.0, 1.0)
    bands = [band_noise(rng, n, SR, lo, hi) for lo, hi in ((300, 900), (800, 2000), (1800, 4500), (4000, 9000))]
    weights = [0.6 + 0 * p, 0.3 + 0.5 * p, 0.15 + 0.6 * p ** 2, 0.05 + 0.4 * p ** 3]
    swoosh = sum(b * w for b, w in zip(bands, weights))
    flutter = 1.0 + 0.45 * band_noise(rng, n, SR, None, 25)
    level = (0.03 + 0.3 * p ** 2.2) * (t >= w0) * np.where(t < hit, 1.0, np.exp(-(t - hit) / 0.07))
    x += swoosh * flutter * level * 0.5
    m = 260
    times = np.sort(w0 + (hit - w0) * rng.random(m) ** 0.45)
    leaves = band_noise(rng, n, SR, 3000, 9000)
    grains(x, rng, SR, times, 0.12 * rng.uniform(0.3, 1.0, m) * ((times - w0) / (hit - w0)) ** 1.5,
           3000, 8000, 0.0005, 0.002, leaves, 0.8)

    # The trunk hits the ground, with one small bounce.
    for start, amp in ((hit, 1.0), (hit + 0.14, 0.3)):
        x += glide(n, SR, start, 72, 40, 0.12, 0.2, amp, attack=0.003)
        x += modal(n, SR, start, [95, 160, 260, 410], [0.15, 0.1, 0.07, 0.05],
                   np.array([0.6, 0.5, 0.35, 0.25]) * amp, rng, attack=0.002)
        x += band_noise(rng, n, SR, None, 500) * decay_env(n, SR, start, 0.05, 0.001) * 0.8 * amp
        x += band_noise(rng, n, SR, 400, 2500) * decay_env(n, SR, start, 0.04, 0.001) * 0.35 * amp

    # Leaves and twigs settling.
    x += bands[2] * decay_env(n, SR, hit + 0.01, 0.18, 0.02) * 0.1 * flutter
    x += band_noise(rng, n, SR, 500, 1500) * decay_env(n, SR, hit + 0.01, 0.12, 0.01) * 0.12
    m = int(rng.integers(6, 10))
    times = hit + 0.03 + np.sort(rng.uniform(0.0, 0.3, m))
    grains(x, rng, SR, times, 0.25 * rng.uniform(0.4, 1.0, m), 1500, 5000, 0.0005, 0.002, leaves, 0.5)
    m = 90
    times = hit + rng.exponential(0.12, m)
    grains(x, rng, SR, times, 0.045 * rng.uniform(0.3, 1.0, m) * np.exp(-(times - hit) / 0.2),
           3000, 8000, 0.0005, 0.002, leaves, 0.8)

    x = reverb(x, rng, SR, 0.9, 0.8, 0.35, 0.3, predelay=0.015)
    return finish(x, fade_out=0.12)


def rock_crumble(seed=3200):
    """A used-up rock collapsing into gravel (about 0.6 s)."""
    rng = np.random.default_rng(seed)
    n, t0 = secs(0.7), 0.004
    x = band_noise(rng, n, SR, 1500, 10000) * decay_env(n, SR, t0, 0.003, 0.0002) * 0.6
    x += modal(n, SR, t0, [800, 1450, 2300, 3600], [0.03, 0.022, 0.015, 0.01], [0.6, 0.5, 0.4, 0.3], rng)
    noise = band_noise(rng, n, SR, 1000, 6000)
    m = 180
    times = t0 + np.minimum(rng.gamma(1.6, 0.09, m), 0.6)
    amps = rng.uniform(0.08, 0.35, m) * np.exp(-(times - t0) / 0.3)
    grains(x, rng, SR, times, amps, 900, 5500, 0.0015, 0.005, noise, 0.3)
    m = 14
    times = t0 + np.minimum(rng.gamma(1.3, 0.08, m), 0.5)
    grains(x, rng, SR, times, rng.uniform(0.3, 0.6, m), 250, 800, 0.008, 0.02)
    x += band_noise(rng, n, SR, None, 200) * decay_env(n, SR, t0, 0.22, 0.015) * 0.45
    x += band_noise(rng, n, SR, 1000, 6000) * decay_env(n, SR, t0, 0.15, 0.01) * 0.12
    x = reverb(x, rng, SR, 0.5, 0.4, 0.18, 0.25)
    return finish(x, fade_out=0.08)


def pickup(seed=3300):
    """Soft pop and a little two-note pluck (G5, D6)."""
    rng = np.random.default_rng(seed)
    n = secs(0.34)
    x = glide(n, SR, 0.002, 380, 820, 0.022, 0.018, 0.5, attack=0.001)
    for start, f, amp, tau in ((0.012, 783.99, 0.7, 0.11), (0.07, 1174.66, 0.55, 0.13)):
        for h, a, tk in ((1, 1.0, 1.0), (2, 0.18, 0.45), (3, 0.06, 0.3)):
            x += tone(n, SR, start, f * h, tau * tk, amp * a, rng.uniform(0, TAU), attack=0.0015)
    x = reverb(x, rng, SR, 0.3, 0.3, 0.2, 0.2)
    return finish(x)


def drop(seed=3400):
    """Something soft landing on grass: low thump, a brush of grass blades."""
    rng = np.random.default_rng(seed)
    n, t0 = secs(0.38), 0.003
    x = glide(n, SR, t0, 120, 70, 0.05, 0.055, 1.0, attack=0.002)
    x += glide(n, SR, t0 + 0.06, 85, 60, 0.03, 0.04, 0.25, attack=0.002)
    x += band_noise(rng, n, SR, None, 450) * decay_env(n, SR, t0, 0.035, 0.001) * 0.6
    grass = band_noise(rng, n, SR, 1500, 5000, order=3)
    x += grass * decay_env(n, SR, t0, 0.05, 0.004) * 0.06
    m = 40
    times = t0 + rng.exponential(0.035, m)
    grains(x, rng, SR, times, rng.uniform(0.04, 0.1, m) * np.exp(-(times - t0) / 0.06),
           1500, 4500, 0.0005, 0.002, grass, 0.8)
    x = spectral(x, SR, lowpass(5000, 2))
    x = reverb(x, rng, SR, 0.3, 0.25, 0.12, 0.15)
    return finish(x)


def denied(seed=3500):
    """Short, low, muted two-note blip going down."""
    rng = np.random.default_rng(seed)
    n = secs(0.27)
    t = axis(n)
    x = np.zeros(n)
    for start, length, f0, f1 in ((0.003, 0.095, 233.08, 230.0), (0.12, 0.13, 185.0, 178.0)):
        tt = t - start
        f = f0 + (f1 - f0) * np.clip(tt / length, 0.0, 1.0)
        ph = TAU * np.cumsum(f) / SR
        wave = np.sin(ph) + 0.35 * np.sin(2 * ph) + 0.12 * np.sin(3 * ph)
        env = onset(tt, 0.008) * np.exp(-np.maximum(tt, 0.0) / 0.07)
        env *= np.cos(0.5 * np.pi * np.clip((tt - (length - 0.025)) / 0.025, 0.0, 1.0)) ** 2
        x += wave * env
    x = spectral(x, SR, lowpass(900, 2))
    return finish(reverb(x, rng, SR, 0.25, 0.2, 0.1, 0.1), fade_out=0.02)


def ui_click(seed=3600):
    """Subtle, short click."""
    rng = np.random.default_rng(seed)
    n, t0 = secs(0.07), 0.002
    x = band_noise(rng, n, SR, 2000, 12000) * decay_env(n, SR, t0, 0.0006, 0.0001) * 0.6
    x += tone(n, SR, t0, 1750, 0.004, 0.5, rng.uniform(0, TAU), attack=0.0002)
    x += tone(n, SR, t0, 3400, 0.002, 0.2, rng.uniform(0, TAU), attack=0.0002)
    x += tone(n, SR, t0, 520, 0.006, 0.35, rng.uniform(0, TAU), attack=0.0004)
    return finish(x, fade_out=0.015)


def cloth(rng, n, sr, start, rise, fall, bright_from, bright_to, amp):
    """A swish of cloth or leather: band noise with fabric flutter, brightness moving over the swell."""
    t = axis(n, sr) - start
    p = np.clip(t / (rise + fall), 0.0, 1.0)
    b = bright_from + (bright_to - bright_from) * p
    dull, bright = band_noise(rng, n, sr, 300, 1200), band_noise(rng, n, sr, 1200, 4500)
    flutter = 1.0 + 0.5 * band_noise(rng, n, sr, None, 35)
    return (dull * (1 - b) + bright * b) * flutter * bump(n, sr, start, rise, fall) * amp


def inventory_open(seed=3700):
    """Bag flap opening: rising swish, then a soft leather flap."""
    rng = np.random.default_rng(seed)
    n = secs(0.36)
    x = cloth(rng, n, SR, 0.002, 0.06, 0.09, 0.2, 0.8, 0.5)
    x += cloth(rng, n, SR, 0.15, 0.025, 0.05, 0.6, 0.4, 0.4)
    x += band_noise(rng, n, SR, None, 900) * decay_env(n, SR, 0.17, 0.012, 0.001) * 0.35
    x += tone(n, SR, 0.17, 160, 0.025, 0.3, attack=0.002)
    x = spectral(x, SR, lowpass(4500, 3))
    return finish(reverb(x, rng, SR, 0.3, 0.25, 0.12, 0.15))


def inventory_close(seed=3800):
    """Bag flap closing: falling swish ending in a soft leather slap."""
    rng = np.random.default_rng(seed)
    n = secs(0.34)
    x = cloth(rng, n, SR, 0.002, 0.04, 0.07, 0.75, 0.15, 0.45)
    x += band_noise(rng, n, SR, None, 700) * decay_env(n, SR, 0.11, 0.015, 0.001) * 0.6
    x += tone(n, SR, 0.11, 130, 0.035, 0.55, attack=0.002)
    x = spectral(x, SR, lowpass(4500, 3))
    x += tone(n, SR, 0.13, 2500, 0.003, 0.12, rng.uniform(0, TAU), attack=0.0002)
    return finish(reverb(x, rng, SR, 0.3, 0.25, 0.12, 0.15))


# ---------------------------------------------------------------- music
BPM = 80.0
BARS = 24
# Two bars per chord: (bass, pad voicing) as MIDI notes, D major / B minor colours.
CHORDS = [
    (38, [57, 62, 64, 66, 69]),  # Dadd9
    (35, [54, 59, 62, 69, 73]),  # Bm9
    (43, [55, 59, 62, 66, 69]),  # Gmaj9
    (45, [57, 62, 64, 71]),      # Asus4 add9
    (42, [57, 62, 64, 66, 69]),  # D/F#
    (40, [55, 59, 62, 66]),      # Em9
    (43, [59, 62, 66, 69, 73]),  # Gmaj9#11
    (45, [57, 62, 64, 66, 71]),  # A6sus4 add9
    (35, [57, 59, 62, 66, 73]),  # Bm9
    (42, [57, 61, 64, 66, 69]),  # F#m7
    (40, [55, 62, 66, 69, 71]),  # Em11
    (45, [57, 62, 64, 67, 71]),  # A7sus4 add9
]
# D major pentatonic, D4..A5: the marimba melody stays on these notes.
SCALE = [62, 64, 66, 69, 71, 74, 76, 78, 81]
# Rhythms of a two-bar phrase in eighth notes; PLAN picks one per chord (sparse at the loop seam).
RHYTHMS = [
    [0, 3, 6, 8, 12],
    [0, 2, 4, 8, 11],
    [0, 4, 7, 10, 12, 14],
    [2, 4, 6, 8, 12],
    [0, 6, 8, 9, 12],
    [0, 3, 4, 8, 10, 11],
    [0, 8, 12],
    [4, 6, 8, 12, 14],
]
PLAN = [6, 0, 1, 3, 2, 4, 6, 5, 0, 2, 7, 6]


def pad_voice(rng, f, length, sr):
    """Soft additive tone with a few warm harmonics and a slow swell of its own."""
    t = axis(length, sr)
    wave = np.zeros(length)
    for h in range(1, 7):
        if f * h > 4000:
            break
        wave += np.exp(-((f * h) / 1800.0) ** 2) / h ** 2 * np.sin(TAU * f * h * t + rng.uniform(0, TAU))
    return wave * (1.0 + 0.12 * np.sin(TAU * rng.uniform(0.07, 0.16) * t + rng.uniform(0, TAU)))


def marimba(rng, f, vel, sr):
    """Soft mallet on a tuned bar: partials 1 : 3.98 : 9.9 with fast-decaying overtones."""
    n = secs(2.4, sr)
    tau = 0.9 * (440.0 / f) ** 0.5
    x = np.zeros(n)
    for ratio, amp, tk in ((1.0, 1.0, 1.0), (3.98, 0.22 * vel, 0.18), (9.9, 0.05 * vel, 0.06)):
        if f * ratio < sr * 0.45:
            x += tone(n, sr, 0.0, f * ratio, tau * tk, amp, rng.uniform(0, TAU), attack=0.004)
    x += band_noise(rng, n, sr, None, 3000) * decay_env(n, sr, 0.0, 0.0015, 0.0005) * 0.03 * vel
    return x * vel


def pluck(rng, f, vel, sr):
    """Gentle harp-like pluck for the arpeggio: bright start, mellow ring."""
    n = secs(1.8, sr)
    tau = 0.55
    x = np.zeros(n)
    for h in range(1, 9):
        if f * h > sr * 0.4:
            break
        x += tone(n, sr, 0.0, f * h, tau / (1 + 0.7 * (h - 1)), h ** -1.4, rng.uniform(0, TAU), attack=0.003)
    return x * vel


def bell(rng, f, sr):
    n = secs(4.0, sr)
    x = tone(n, sr, 0.0, f, 1.8, 1.0, rng.uniform(0, TAU), attack=0.006)
    x += tone(n, sr, 0.0, f * 2.76, 0.6, 0.25, rng.uniform(0, TAU), attack=0.006)
    return x


def place_stereo(buf, start, seg, pan):
    gl, gr = pan_gains(pan)
    add_at(buf, start, np.stack([seg * gl, seg * gr], axis=1), wrap=True)


def rms(x):
    return float(np.sqrt(np.mean(np.square(x))))


def music():
    """Calm exploration loop: warm pads, soft bass, a pentatonic marimba melody, a quiet
    arpeggio in the middle part, rare bells, all in a gentle stereo reverb."""
    sr = MSR
    rng = np.random.default_rng(20261203)
    beat = 60.0 * sr / BPM
    slot = 8 * beat
    n = int(round(BARS * 4 * beat))
    assert n == int(round(len(CHORDS) * slot))
    pads, bass, mel, arp, bells = (np.zeros((n, 2)) for _ in range(5))

    for s, (root, notes) in enumerate(CHORDS):
        # Pad: fades in before the bar line, rings into the next chord (crossfade).
        pre, post = 0.6 * sr, 2.6 * sr
        length = int(round(slot + pre + post))
        t = axis(length, sr)
        env = onset(t, 2.0) * np.cos(0.5 * np.pi * np.clip((t - (length / sr - 2.6)) / 2.6, 0.0, 1.0)) ** 2
        env *= 1.0 - 0.15 * t / t[-1]
        seg = np.zeros((length, 2))
        for note in notes:
            for cents, pan in ((-6.0, -0.7), (0.0, 0.0), (6.0, 0.7)):
                f = midi_hz(note) * 2 ** ((cents + rng.uniform(-1.5, 1.5)) / 1200.0)
                v = pad_voice(rng, f, length, sr)
                gl, gr = pan_gains(pan)
                seg[:, 0] += v * gl
                seg[:, 1] += v * gr
        add_at(pads, int(round(s * slot - pre)), seg * env[:, None], wrap=True)

        # Bass: one soft note per bar.
        for b in range(2):
            length = int(round(4 * beat + 0.5 * sr))
            t = axis(length, sr)
            f = midi_hz(root)
            ph = TAU * f * t
            v = np.sin(ph) + 0.3 * np.sin(2 * ph) + 0.1 * np.sin(3 * ph)
            env = onset(t, 0.06) * np.exp(-t / 2.2)
            env *= np.cos(0.5 * np.pi * np.clip((t - (length / sr - 0.5)) / 0.5, 0.0, 1.0)) ** 2
            place_stereo(bass, int(round(s * slot + b * 4 * beat)), v * env, 0.0)

        # Arpeggio in the middle of the loop: quarter notes over the chord tones.
        if 2 <= s <= 9:
            order = sorted(notes)
            figure = [order[0], order[2], order[1], order[3], order[1], order[3], order[2], order[-1]]
            for i, note in enumerate(figure):
                pos = int(round(s * slot + i * beat + rng.uniform(-0.006, 0.006) * sr))
                place_stereo(arp, pos, pluck(rng, midi_hz(note), rng.uniform(0.5, 0.75), sr), 0.3 if i % 2 else -0.3)

        # Rare high bell on the top chord tone.
        if s % 3 == 0:
            place_stereo(bells, int(round(s * slot + 1.5 * beat)), bell(rng, midi_hz(max(notes) + 12), sr),
                         rng.uniform(-0.5, 0.5))

    # Melody: a random walk on the pentatonic scale; phrase starts and ends land on chord tones,
    # and notes a semitone above a chord tone are avoided.
    idx = 3
    for s, (root, notes) in enumerate(CHORDS):
        pcs = {m % 12 for m in notes} | {root % 12}
        ok = [i for i, m in enumerate(SCALE) if all((m - p) % 12 != 1 for p in pcs)]
        tones = [i for i in ok if SCALE[i] % 12 in pcs]
        steps = RHYTHMS[PLAN[s]]
        for j, step in enumerate(steps):
            if j == 0 or j == len(steps) - 1:
                best = min(abs(i - idx) for i in tones)
                near = [i for i in tones if abs(i - idx) == best]
                idx = near[int(rng.integers(0, len(near)))]
            else:
                delta = int(rng.choice([-2, -1, -1, 0, 1, 1, 2]))
                if idx >= 6 and delta > 0 and rng.random() < 0.5:
                    delta = -delta
                if idx <= 1 and delta < 0 and rng.random() < 0.5:
                    delta = -delta
                cand = min(max(idx + delta, 0), len(SCALE) - 1)
                direction = 1 if delta >= 0 else -1
                while cand not in ok:
                    cand += direction
                    if cand < 0 or cand >= len(SCALE):
                        direction = -direction
                        cand = min(max(cand, 0), len(SCALE) - 1)
                idx = cand
            vel = 0.8 if j == 0 else (0.62 if j == len(steps) - 1 else rng.uniform(0.5, 0.72))
            pos = int(round(s * slot + step * beat / 2 + rng.uniform(-0.006, 0.006) * sr))
            place_stereo(mel, pos, marimba(rng, midi_hz(SCALE[idx]), vel, sr), rng.uniform(-0.35, 0.35))

    # Mix by RMS so the balance does not depend on how many notes ended up in a layer.
    layers = [(pads, 0.1, 0.55), (bass, 0.055, 0.05), (mel, 0.05, 0.45), (arp, 0.022, 0.5), (bells, 0.012, 0.8)]
    dry, send = np.zeros((n, 2)), np.zeros((n, 2))
    for layer, target, send_level in layers:
        layer *= target / rms(layer)
        dry += layer
        send += layer * send_level
    wet = np.stack([circular_convolve(send[:, c], reverb_ir(rng, sr, 3.5, 3.0, 1.4, predelay=0.03))
                    for c in range(2)], axis=1)
    return finish_loop(dry + 0.6 * wet, sr, -3.0, lo=35.0, hi=8000.0)


# ---------------------------------------------------------------- ambience
def bird_call(rng, sr, kind):
    """One call: 0 = two-note whistle, 1 = row of chirps, 2 = trill, 3 = short warble."""
    if kind == 0:
        f1 = rng.uniform(2600, 3400)
        notes = [(f1, 0.15), (f1 * rng.uniform(0.8, 0.9), 0.17)] * int(rng.integers(1, 3))
        parts = []
        for f, d in notes:
            n = secs(d, sr)
            t = axis(n, sr)
            fr = f * (0.94 + 0.06 * onset(t, 0.03)) * (1 + 0.015 * np.sin(TAU * 30 * t))
            parts += [np.sin(TAU * np.cumsum(fr) / sr) * np.sin(np.pi * t / d) ** 2, np.zeros(secs(0.06, sr))]
        return np.concatenate(parts)
    if kind == 1:
        parts = []
        for i in range(int(rng.integers(3, 7))):
            d = 0.045
            n = secs(d, sr)
            t = axis(n, sr)
            fr = 3200 + 1600 * np.exp(-t / 0.015)
            parts += [np.sin(TAU * np.cumsum(fr) / sr) * np.sin(np.pi * t / d) ** 2 * (1 - 0.1 * i),
                      np.zeros(secs(rng.uniform(0.045, 0.075), sr))]
        return np.concatenate(parts)
    if kind == 2:
        d = rng.uniform(0.5, 0.8)
        n = secs(d, sr)
        t = axis(n, sr)
        fr = rng.uniform(3800, 4400) * (1 - 0.05 * t / d)
        am = np.abs(np.sin(np.pi * 22 * t)) ** 3
        return np.sin(TAU * np.cumsum(fr) / sr) * am * np.sin(np.pi * t / d) ** 0.5
    parts = []
    f = rng.uniform(2400, 4200)
    for _ in range(int(rng.integers(5, 8))):
        d = rng.uniform(0.06, 0.12)
        n = secs(d, sr)
        t = axis(n, sr)
        g = rng.uniform(2400, 4200)
        fr = g + (f - g) * np.exp(-t / 0.02)
        f = g
        parts += [np.sin(TAU * np.cumsum(fr) / sr) * np.sin(np.pi * t / d) ** 2, np.zeros(secs(0.02, sr))]
    return np.concatenate(parts)


def ambience():
    """Nature bed: wind in gusts (periodic, so the loop is seamless), leaves, a few birds."""
    sr = MSR
    rng = np.random.default_rng(777001)
    n = secs(45.0, sr)
    t = axis(n, sr)
    period = n / sr
    gust = 0.6 + 0.22 * np.sin(TAU * 2 * t / period + 0.7) + 0.12 * np.sin(TAU * 5 * t / period + 2.1) \
        + 0.06 * np.sin(TAU * 11 * t / period + 4.0)
    # Noise filtered in one FFT over the whole loop is periodic as well.
    low = spectral(rng.standard_normal(n), sr, lambda f: lowpass(320, 1)(f) * highpass(60, 2)(f), circular=True)
    mid = spectral(rng.standard_normal(n), sr, bandpass(500, 1400, 2), circular=True)
    leaves = spectral(rng.standard_normal(n), sr, bandpass(2000, 7000, 2), circular=True)
    rustle = 0.4 + np.abs(spectral(rng.standard_normal(n), sr, lowpass(12, 2), circular=True))
    low, mid, leaves, rustle = low / rms(low), mid / rms(mid), leaves / rms(leaves), rustle / rms(rustle)
    x = low * gust ** 1.3 * 0.3 + mid * gust ** 3 * 0.05 + leaves * rustle * gust ** 4 * 0.035

    birds = np.zeros(n)
    times = np.sort(rng.uniform(0.0, period, 13))
    for t0 in times:
        call = bird_call(rng, sr, int(rng.integers(0, 4)))
        amp = rng.uniform(0.15, 0.45)
        if amp < 0.25:  # far away: duller
            call = spectral(call, sr, lowpass(4500, 2))
        add_at(birds, secs(t0, sr), call * amp, wrap=True)
    birds += 0.35 * circular_convolve(birds, reverb_ir(rng, sr, 1.8, 1.4, 0.7, predelay=0.02))
    return finish_loop(x + birds, sr, -3.0, lo=40.0, hi=7000.0)


# ---------------------------------------------------------------- main
def main():
    sfx = OUT / "sfx"
    jobs = [("chop_wood_%d" % (i + 1), lambda i=i: chop_wood(1100 + i)) for i in range(4)]
    jobs += [("mine_rock_%d" % (i + 1), lambda i=i: mine_rock(1200 + i)) for i in range(4)]
    jobs += [("tree_fall", tree_fall), ("rock_crumble", rock_crumble), ("pickup", pickup), ("drop", drop),
             ("denied", denied), ("ui_click", ui_click), ("inventory_open", inventory_open),
             ("inventory_close", inventory_close)]
    for name, make in jobs:
        x = make()
        write_wav(sfx / (name + ".wav"), x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")
    for name, make in (("explore", music), ("ambience", ambience)):
        x = make()
        data, loop = loop_file(x)
        write_wav(OUT / "music" / (name + ".wav"), data, MSR, loop)
        print(f"music/{name}.wav  {x.shape[0] / MSR:5.1f} s loop  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
