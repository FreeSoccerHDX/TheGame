"""Generates the sound effects of building (roadmap stage 20) procedurally.

Usage:  python -I tools/generate_audio_building.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/build_place.wav    a building is set down: soft wooden thud, two hammer knocks
  sfx/build_remove.wav   a building is torn down: creak, loosened boards clattering down
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py (same
synthesis, reverb and finishing). Fixed seeds: the output is byte-identical on every run.
"""
import math
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR = ga.SR
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "assets" / "audio"


def build_place(seed=4100):
    """Set down: a low wooden body thud, then two dry hammer knocks on a board."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.75)
    x = np.zeros(n)
    # thud: low modes of a heavy wooden box plus a dull noise burst
    x += ga.modal(n, SR, 0.004, [118, 236, 395], [0.07, 0.045, 0.025], [1.0, 0.5, 0.25], rng) * 0.9
    x += ga.band_noise(rng, n, SR, 80, 900) * ga.decay_env(n, SR, 0.004, 0.03, 0.002) * 0.55
    # two hammer knocks (nail into wood): bright click and short board ring
    for start, amp in ((0.25, 0.65), (0.43, 0.8)):
        x += ga.modal(n, SR, start, [760, 1610, 2840], [0.03, 0.016, 0.008], [1.0, 0.5, 0.25], rng) * amp
        x += ga.band_noise(rng, n, SR, 2000, 8000) * ga.decay_env(n, SR, start, 0.002, 0.0002) * 0.3 * amp
    x = ga.spectral(x, SR, ga.lowpass(8000, 2))
    x = ga.reverb(x, rng, SR, 0.4, 0.4, 0.25, 0.18)
    return ga.finish(x, fade_out=0.06)


def build_remove(seed=4200):
    """Tear down: a short wooden creak (falling pitch), then boards and stones clattering down."""
    rng = np.random.default_rng(seed)
    n = ga.secs(0.95)
    x = np.zeros(n)
    # creak: a gliding, rough tone
    creak = ga.glide(n, SR, 0.0, 420, 260, 0.22, 0.12, 0.35)
    rough = 1.0 + 0.6 * np.sign(np.sin(ga.TAU * 38 * ga.axis(n, SR)))
    x += creak * rough * 0.5
    # clatter: falling boards (wooden modes) at irregular, accelerating times
    t = 0.2
    for i in range(7):
        f0 = rng.uniform(420, 900)
        amp = 0.75 * (0.85 ** i)
        x += ga.modal(n, SR, t, [f0, f0 * 2.13, f0 * 3.7], [0.05, 0.025, 0.012], [1.0, 0.45, 0.2], rng) * amp
        x += ga.band_noise(rng, n, SR, 800, 6000) * ga.decay_env(n, SR, t, 0.006, 0.0005) * 0.25 * amp
        t += rng.uniform(0.05, 0.12) * (0.92 ** i)
    # final low thump
    x += ga.modal(n, SR, t + 0.02, [95, 190], [0.08, 0.04], [1.0, 0.4], rng) * 0.6
    x = ga.spectral(x, SR, ga.lowpass(7500, 2))
    x = ga.reverb(x, rng, SR, 0.45, 0.4, 0.25, 0.2)
    return ga.finish(x, fade_out=0.08)


def main():
    for name, fn in (("build_place", build_place), ("build_remove", build_remove)):
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
