"""Generates the sounds of the portals (0.40) procedurally.

Usage:  python -I tools/generate_audio_portal.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/portal_warmup.wav  2.9 s: a deep drone that rises a fifth, shimmering glass overtones that come in one by one, air
  sfx/portal_depart.wav  2.6 s: a deep whoosh that falls away, a low thump, a bell-like tail going up
  sfx/portal_arrive.wav  2.8 s: the whoosh swells in, then a soft low bell with a long shimmering tail
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS (levels in AudioManager Mix). Uses the helpers of tools/generate_audio.py.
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
# D with fifth, ninth and eleventh: open and a little strange, never a plain major chord.
ROOT = 73.42


def sweep(n, f0, f1, power=1.6):
    """Phase of a pitch rising smoothly from f0 to f1 over the whole sound."""
    k = (np.arange(n) / n) ** power
    return ga.TAU * np.cumsum(f0 * (f1 / f0) ** k) / SR


def swept_noise(rng, n, centre, width):
    """Noise through a band that moves along `centre` (Hz per sample): overlapping windows, each filtered alone."""
    size = 4096
    hop = size // 4
    src = rng.standard_normal(n + 2 * size)
    out = np.zeros(n + 2 * size)
    win = np.hanning(size)
    f = np.fft.rfftfreq(size, 1.0 / SR)
    for s in range(0, n + size, hop):
        c = centre[min(max(s - size // 2, 0), n - 1)]
        gain = np.exp(-0.5 * (np.log(np.maximum(f, 1.0) / c) / width) ** 2)
        out[s:s + size] += np.fft.irfft(np.fft.rfft(src[s:s + size] * win) * gain, size) * win
    out = out[size:size + n]
    return out / (np.sqrt(np.mean(out ** 2)) + 1e-9)


def warmup(seed=40100):
    rng = np.random.default_rng(seed)
    n = ga.secs(2.9)
    t = ga.axis(n, SR)
    u = np.clip(t / 2.5, 0.0, 1.0)
    x = np.zeros(n)
    # The drone: detuned partials, slowly beating, rising by a fifth.
    for mul, amp in ((1.0, 1.0), (2.0, 0.55), (3.0, 0.3), (4.0, 0.16)):
        for det in (-0.35, 0.0, 0.4):
            p = sweep(n, (ROOT + det) * mul, (ROOT * 1.5 + det) * mul, 2.0)
            x += np.sin(p + rng.uniform(0, ga.TAU)) * amp * 0.28
    x *= 0.15 + 0.85 * u ** 1.7
    # Glass overtones that enter one after the other, each with its own slow tremolo.
    for i, ratio in enumerate((6.0, 8.0, 9.0, 12.0, 13.5, 18.0, 24.0)):
        env = np.clip((t - 0.15 - i * 0.3) / 0.7, 0.0, 1.0) ** 1.5 * (0.6 + 0.4 * u)
        trem = 0.6 + 0.4 * np.sin(ga.TAU * rng.uniform(4.0, 8.5) * t + rng.uniform(0, ga.TAU))
        p = sweep(n, ROOT * ratio, ROOT * ratio * 1.5, 2.0) + 0.6 * np.sin(ga.TAU * 5.1 * t)
        x += np.sin(p) * env * trem * 0.15 / (1.0 + i * 0.12)
    # Sparkle: tiny bells, denser towards the end.
    for _ in range(26):
        at = 2.5 * rng.uniform(0.1, 1.0) ** 0.6
        f = ROOT * rng.choice([24.0, 27.0, 32.0, 36.0, 40.0]) * 1.2
        x += ga.modal(n, SR, at, [f, f * 2.76], [0.16, 0.06], [1.0, 0.35], rng) * 0.05 * (0.4 + at / 2.5)
    x += swept_noise(rng, n, 300.0 * (3200.0 / 300.0) ** u, 0.35) * 0.16 * u ** 2
    x *= 1.0 - 0.9 * np.clip((t - 2.55) / 0.35, 0.0, 1.0)
    x = ga.reverb(x, rng, SR, 1.4, 1.5, 0.9, 0.35, predelay=0.02)
    return ga.finish(x, fade_out=0.2)


def bell(n, at, f, rng, amp=1.0, long=1.0):
    """Inharmonic bell with a slight beating between two almost equal partials."""
    freqs = [f * 0.5, f, f * 1.004, f * 1.19, f * 1.5, f * 2.0, f * 2.74, f * 4.07]
    taus = [1.2, 0.95, 0.95, 0.6, 0.45, 0.38, 0.2, 0.1]
    amps = [0.45, 0.8, 0.7, 0.28, 0.2, 0.3, 0.16, 0.1]
    return ga.modal(n, SR, at, freqs, [v * long for v in taus], amps, rng, attack=0.004) * amp


def depart(seed=40200):
    rng = np.random.default_rng(seed)
    n = ga.secs(2.6)
    t = ga.axis(n, SR)
    x = swept_noise(rng, n, 170.0 + 2400.0 * np.exp(-np.maximum(t - 0.12, 0.0) / 0.28), 0.5) * ga.bump(n, SR, 0.0, 0.14, 1.15) * 0.42
    x += ga.glide(n, SR, 0.07, 130, 36, 0.12, 0.45, 1.1, 0.01)  # the body: everything is pulled down
    for i, ratio in enumerate((6.0, 9.0, 12.0)):
        x += bell(n, 0.12 + i * 0.11, ROOT * ratio, rng, 0.17 / (1 + i * 0.3), 0.8)
    for i in range(12):
        x += ga.modal(n, SR, 0.3 + i * 0.075, [ROOT * 24 * 1.122 ** (i % 7)], [0.18], [1.0], rng) * 0.035 * 0.92 ** i
    x = ga.reverb(x, rng, SR, 1.9, 2.0, 1.1, 0.42, predelay=0.02)
    return ga.finish(x, fade_out=0.5)


def arrive(seed=40300):
    rng = np.random.default_rng(seed)
    n = ga.secs(2.8)
    t = ga.axis(n, SR)
    up = np.clip(t / 0.34, 0.0, 1.0)
    centre = np.where(t < 0.34, 220.0 * 8.0 ** up, 160.0 + 1600.0 * np.exp(-np.maximum(t - 0.34, 0.0) / 0.3))
    x = swept_noise(rng, n, centre, 0.5) * ga.bump(n, SR, 0.0, 0.32, 0.9) * 0.36
    x += ga.glide(n, SR, 0.30, 95, 42, 0.1, 0.4, 0.95, 0.012)
    x += bell(n, 0.33, ROOT * 4.0, rng, 0.42, 1.25)
    x += bell(n, 0.36, ROOT * 6.0, rng, 0.2, 1.0)
    for i in range(14):
        x += ga.modal(n, SR, 0.45 + i * 0.11, [ROOT * 40 / 1.122 ** (i % 8)], [0.22], [1.0], rng) * 0.03 * 0.93 ** i
    x = ga.reverb(x, rng, SR, 2.1, 2.2, 1.2, 0.45, predelay=0.025)
    return ga.finish(x, fade_out=0.6)


def main():
    for name, fn in (("portal_warmup", warmup), ("portal_depart", depart), ("portal_arrive", arrive)):
        x = fn()
        ga.write_wav(OUT / "sfx" / f"{name}.wav", x, SR)
        rms = 20 * math.log10(np.sqrt(np.mean(x ** 2)))
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS  rms {rms:5.1f}")


if __name__ == "__main__":
    main()
