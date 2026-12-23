"""Generates the thunder of roadmap stage 50 (0.19 weather level 2) procedurally, with the helpers of
tools/generate_audio.py (which stays untouched).

Usage:  python -I tools/generate_audio_seasons.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/thunder.wav   a crack followed by a long rolling rumble (about 5 s, mono), played by World/SeasonLook
                    when lightning strikes during a thunderstorm
Mono 44.1 kHz 16-bit PCM, peak -2 dBFS, fixed seed (byte-identical on every run).
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from generate_audio import (  # noqa: E402  (helpers; its main() only runs as a script)
    SR, axis, bandpass, finish, lowpass, secs, spectral, write_wav,
)

OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def thunder(seed=5200):
    rng = np.random.default_rng(seed)
    n = secs(5.2)
    t = axis(n, SR)
    # crack: bright noise burst at the start
    crack = spectral(rng.standard_normal(n), SR, bandpass(300, 5000, 2)) * np.exp(-t / 0.09) * (t < 0.6)
    # rumble: deep noise with slow, uneven swells (several rolls)
    rumble = spectral(rng.standard_normal(n), SR, lowpass(140, 2))
    rumble = rumble / (np.sqrt(np.mean(rumble * rumble)) + 1e-12)
    rolls = np.zeros(n)
    for start, amp, rise, fall in ((0.05, 1.0, 0.08, 0.9), (0.7, 0.8, 0.25, 1.2), (1.6, 0.6, 0.3, 1.4), (2.6, 0.45, 0.4, 1.6)):
        tt = np.clip(t - start, 0, None)
        env = (1 - np.exp(-tt / rise)) * np.exp(-tt / fall) * (t >= start)
        rolls += env * amp
    mid = spectral(rng.standard_normal(n), SR, bandpass(80, 600, 1)) * 0.25
    x = crack * 0.9 + (rumble + mid) * rolls
    tail = np.clip((5.2 - t) / 0.8, 0, 1)
    return finish(x * tail, SR, peak_db=-2.0, fade_out=0.2, loud_db=None)  # its own player and level (DayNightCycle)


def main():
    x = thunder()
    write_wav(OUT / "sfx" / "thunder.wav", x, SR)
    print("wrote", OUT / "sfx" / "thunder.wav")


if __name__ == "__main__":
    main()
