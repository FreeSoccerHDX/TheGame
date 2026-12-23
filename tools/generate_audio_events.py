"""Generates the signal sounds of events (0.36, playtest "Ereignisse haben keinen Sound") procedurally.

Usage:  python -I tools/generate_audio_events.py [output_dir]
Default output: assets/audio next to this tools folder:
  sfx/event_notice.wav  a new event: two soft bell tones rising a fourth (short, friendly)
  sfx/event_alert.wav   an important event (a question to answer, enemies coming): three brighter bell tones
                        falling and rising, with a low horn underneath
Mono 44.1 kHz 16-bit PCM, loudness of generate_audio.finish. Uses the helpers of tools/generate_audio.py.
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


def bell(n, start, f, amp, rng, tau=0.5):
    # a small hand bell: inharmonic partials that die at different speeds
    return ga.modal(n, SR, start, [f, f * 2.0, f * 2.76, f * 5.4], [tau, tau * 0.6, tau * 0.35, tau * 0.15],
                    [amp, amp * 0.45, amp * 0.25, amp * 0.1], rng, attack=0.002)


def event_notice(seed=9100):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.1)
    x = bell(n, 0.01, 660, 0.6, rng) + bell(n, 0.17, 880, 0.7, rng)
    x = ga.reverb(x, rng, SR, 0.7, 0.6, 0.4, 0.18)
    return ga.finish(x, fade_out=0.2)


def event_alert(seed=9200):
    rng = np.random.default_rng(seed)
    n = ga.secs(1.6)
    t = ga.axis(n)
    x = bell(n, 0.01, 988, 0.7, rng, 0.45) + bell(n, 0.16, 784, 0.7, rng, 0.45) + bell(n, 0.32, 1175, 0.8, rng, 0.6)
    # a low horn under the bells (two partials, soft swell)
    horn = ga.bump(n, SR, 0.0, 0.08, 0.9)
    x += (np.sin(ga.TAU * 196 * t) + 0.5 * np.sin(ga.TAU * 392 * t) + 0.2 * np.sin(ga.TAU * 588 * t)) * horn * 0.25
    x = ga.reverb(x, rng, SR, 0.9, 0.7, 0.45, 0.2)
    return ga.finish(x, fade_out=0.3)


def main():
    for name, fn in [("event_notice", event_notice), ("event_alert", event_alert)]:
        path = OUT / "sfx" / f"{name}.wav"
        x = fn()
        ga.write_wav(path, x, SR)
        print(f"sfx/{name}.wav  {len(x) / SR:5.2f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f} dBFS")


if __name__ == "__main__":
    main()
