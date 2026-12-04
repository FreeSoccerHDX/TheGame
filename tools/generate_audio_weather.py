"""Generates the rain loop of roadmap stage 29 (weather stage 1) procedurally, with the helpers of
tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_weather.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/rain_loop.wav   soft, seamless rain (8 s stereo loop; hiss of many drops plus a few close
                      drips), played by World/DayNightCycle on the Ambience bus while it rains
Stereo 44.1 kHz 16-bit PCM, peak -3 dBFS, fixed seed (byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, add_at, axis, bandpass, finish_loop, lowpass, secs, spectral, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def rain_channel(rng, n):
    """One channel: circularly filtered noise (seamless) with a slow swell, plus wrapped drips."""
    hiss = spectral(rng.standard_normal(n), SR, bandpass(500, 7000, 2), circular=True)
    body = spectral(rng.standard_normal(n), SR, bandpass(150, 1200, 1), circular=True)
    t = axis(n, SR)
    length = n / SR
    swell = 1.0 + 0.12 * np.sin(2 * math.pi * 2 * t / length + rng.uniform(0, 2 * math.pi))
    x = (hiss * 0.55 + body * 0.35) * swell
    x = x / (np.sqrt(np.mean(x * x)) + 1e-12)
    # close drips: tiny damped pings at random places (wrapped around the loop end)
    drips = np.zeros(n)
    for _ in range(int(length * 9)):
        f = math.exp(rng.uniform(math.log(1800), math.log(5200)))
        tau = rng.uniform(0.004, 0.012)
        m = secs(tau * 6)
        tt = axis(m, SR)
        seg = np.sin(2 * math.pi * f * tt) * np.exp(-tt / tau) * rng.uniform(0.6, 2.2)
        add_at(drips, int(rng.integers(0, n)), seg, wrap=True)
    x = x + spectral(drips, SR, lowpass(8000, 1), circular=True)
    return x


def rain_loop(seed=5100):
    rng = np.random.default_rng(seed)
    n = secs(8.0)
    x = np.stack([rain_channel(rng, n), rain_channel(rng, n)], axis=1)
    return finish_loop(x, SR, peak_db=-3.0, lo=60.0, hi=9000.0)


def main():
    x = rain_loop()
    write_wav(OUT / "sfx" / "rain_loop.wav", x, SR, loop=(0, x.shape[0]))
    print("wrote", OUT / "sfx" / "rain_loop.wav")


if __name__ == "__main__":
    main()
