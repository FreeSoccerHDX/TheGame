"""Generates the signal sounds (0.42 "Pings") procedurally.

Usage:  python -I tools/generate_audio_pings.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/ping_mark.wav   "Hier hin", "Verteidigen", "Rohstoffe hier": a short bright double blip with a glassy tail
  sfx/ping_alert.wav  "Achtung, Gefahr!", "Angriff!": two quick, sharper falling tones over a short low pulse
  sfx/ping_help.wav   "Hilfe!": three rising tones, a little urgent, softer than the alert
Mono 44.1 kHz 16-bit PCM, peak -1 dBFS (levels in AudioManager Mix, bus "UI"). Uses the helpers of tools/generate_audio.py.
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


def blip(n, start, f, amp, rng, tau=0.16):
    """A clean, slightly glassy blip: the fundamental, an octave and a faint inharmonic partial."""
    return ga.modal(n, SR, start, [f, f * 2.0, f * 3.01, f * 4.2], [tau, tau * 0.55, tau * 0.3, tau * 0.18],
                    [amp, amp * 0.35, amp * 0.12, amp * 0.06], rng, attack=0.0015)


def ping_mark(seed=42100):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.75)
    x = blip(n, 0.005, 1318.5, 0.7, rng) + blip(n, 0.085, 1760.0, 0.8, rng, 0.22)
    x = ga.reverb(x, rng, SR, 0.5, 0.45, 0.35, 0.25)
    return ga.finish(x, fade_out=0.15)


def ping_alert(seed=42200):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.85)
    t = ga.axis(n)
    x = ga.glide(n, SR, 0.005, 1480, 1170, 0.05, 0.12, 0.8) + ga.glide(n, SR, 0.13, 1480, 1170, 0.05, 0.16, 0.85)
    # a square-ish edge: a little of the third harmonic follows the glides
    x += ga.glide(n, SR, 0.005, 4440, 3510, 0.05, 0.06, 0.12) + ga.glide(n, SR, 0.13, 4440, 3510, 0.05, 0.07, 0.12)
    pulse = ga.bump(n, SR, 0.0, 0.02, 0.28)
    x += (np.sin(ga.TAU * 147 * t) + 0.4 * np.sin(ga.TAU * 294 * t)) * pulse * 0.3
    x = ga.reverb(x, rng, SR, 0.5, 0.4, 0.3, 0.22)
    return ga.finish(x, fade_out=0.15)


def ping_help(seed=42300):
    rng = np.random.default_rng(seed)
    n = ga.secs(0.95)
    x = blip(n, 0.005, 988, 0.6, rng, 0.13) + blip(n, 0.11, 1175, 0.65, rng, 0.13) + blip(n, 0.22, 1480, 0.75, rng, 0.24)
    x = ga.reverb(x, rng, SR, 0.6, 0.5, 0.35, 0.25)
    return ga.finish(x, fade_out=0.18)


def main():
    for name, fn in [("ping_mark", ping_mark), ("ping_alert", ping_alert), ("ping_help", ping_help)]:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
