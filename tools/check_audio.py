"""Measures every sound file of the game (nobody has to listen for it).

Usage:  python -I tools/check_audio.py [audio_dir] [--quiet]
For each file: length, peak, loudness (the loudest 125 ms window, A-weighted, dBFS), spectral centre and, for loops, the step
at the seam compared with the steps inside. Problems (exit code 1): clipped samples, a one-shot that does not start and end
at silence, a loop with a jump at its seam, a variant more than 1.5 dB away from the others of its set.
The levels of the mix (file + src/Game/AudioMix49.cs) are checked by tools/CoreTests ("audio49: …").
"""
import re
import struct
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)


def read_wav(path):
    """(samples -1..1 with shape (n, channels), rate, loop or None) of a 16-bit PCM file."""
    b = path.read_bytes()
    pos, fmt, data, loop = 12, None, None, None
    while pos + 8 <= len(b):
        cid, size = b[pos:pos + 4], struct.unpack_from("<I", b, pos + 4)[0]
        if cid == b"fmt ":
            fmt = struct.unpack_from("<HHIIHH", b, pos + 8)
        elif cid == b"data":
            data = np.frombuffer(b, "<i2", size // 2, pos + 8)
        elif cid == b"smpl" and size >= 60:
            loop = struct.unpack_from("<2I", b, pos + 8 + 44)
        pos += 8 + size + (size & 1)
    return data.reshape(-1, fmt[1]) / 32767.0, fmt[2], loop


def centre_hz(x, sr):
    p = np.abs(np.fft.rfft(x)) ** 2
    f = np.fft.rfftfreq(len(x), 1.0 / sr)
    return float(np.sum(f * p) / (np.sum(p) + 1e-20))


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    quiet = "--quiet" in sys.argv
    root = Path(args[0]) if args else Path(__file__).resolve().parent.parent / "assets" / "audio"
    problems, sets = [], {}
    for path in sorted(root.glob("*/*.wav")):
        x, sr, loop = read_wav(path)
        mono = x.mean(axis=1)
        peak = 20 * np.log10(np.max(np.abs(x)) + 1e-9)
        loud = ga.loudness(mono, sr)
        note = ""
        if np.sum(np.abs(x) >= 0.99999) > 1:
            problems.append(f"{path.name}: clipped")
        if loop is None:
            if max(np.max(np.abs(x[0])), np.max(np.abs(x[-1]))) > 0.002:
                problems.append(f"{path.name}: does not start and end at silence")
            sets.setdefault(re.sub(r"_\d$", "", path.stem), []).append(loud)
        else:
            body = x[loop[0]:loop[1]]
            seam = float(np.max(np.abs(body[0] - body[-1])))
            inside = float(np.quantile(np.abs(np.diff(body, axis=0)), 0.9995))
            note = f"  seam {seam:.4f} (steps up to {inside:.4f})"
            if seam > inside + 0.002:
                problems.append(f"{path.name}: jump at the loop seam")
        if not quiet:
            print(f"{path.parent.name}/{path.stem:22s} {len(x) / sr:6.2f} s  peak {peak:6.1f}  loud {loud:6.1f}  centre {centre_hz(mono, sr):6.0f} Hz{note}")
    for name, louds in sets.items():
        if max(louds) - min(louds) > 1.5:
            problems.append(f"{name}: variants {min(louds):.1f} to {max(louds):.1f} dB")
    for p in problems:
        print("PROBLEM " + p)
    print("audio: ALLES OK" if not problems else f"audio: {len(problems)} problems")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
