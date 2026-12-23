"""Generates the calm music of 0.49: seven pieces of two to three minutes with a beginning, a middle and an end.

Usage:  python -I tools/generate_audio_music49.py [output_dir] [--only=music_day_1] [--wav]
Default output: assets/audio next to this tools folder, stereo Ogg Vorbis 32 kHz (needs ffmpeg on the PATH; --wav writes
16-bit PCM instead):
  music/music_day_1..3     day: G major with harp and flute; C with marimba and a light rhythm; F with flute over slow pads
  music/music_night_1..2   night: E minor and A minor, slow, celesta over dark pads
  music/music_late_1..2    late ages: D mixolydian and B flat lydian, ticking clockwork, soft horns
Every piece is built from sections (which layers play, how loud), so it opens, grows, rests and closes; the melody is a motif
that comes back changed. All pieces end in silence (they do not loop): the game plays them in turn with pauses
(src/Game/MusicPlan49.cs). Same loudness for all: -27 dB(A) on average over the piece, peak at most -3 dBFS.
Fixed seeds: the PCM is identical on every run, the Ogg file with the same ffmpeg version.
"""
import math
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_audio as ga  # noqa: E402  (main() of that script is guarded)

SR, TAU = 32000, ga.TAU
ARGS = [a for a in sys.argv[1:] if not a.startswith("--")]
OUT = Path(ARGS[0]) if ARGS else Path(__file__).resolve().parent.parent / "assets" / "audio"
MEAN_DB, PEAK_DB = -27.0, -3.0


# ---------------------------------------------------------------- instruments (mono, one note each)
def fade_tail(x, seconds):
    k = ga.secs(seconds, SR)
    x[-k:] *= np.cos(0.5 * np.pi * np.arange(1, k + 1) / k) ** 2
    return x


def flute(rng, f, length, vel):
    n = ga.secs(length + 0.12, SR)
    t = ga.axis(n, SR)
    vib = 1 + 0.005 * np.sin(TAU * 4.8 * t + rng.uniform(0, TAU)) * ga.onset(t - 0.25, 0.4)
    ph = TAU * np.cumsum(f * vib) / SR
    x = np.sin(ph) + 0.22 * np.sin(2 * ph) + 0.09 * np.sin(3 * ph)
    x += ga.band_noise(rng, n, SR, f * 0.8, min(f * 4, 9000)) * 0.035
    env = ga.onset(t, 0.07) * (0.8 + 0.2 * np.sin(np.pi * np.clip(t / length, 0, 1)))
    return fade_tail(x * env, 0.12) * vel


def celesta(rng, f, length, vel):
    n = ga.secs(2.8, SR)
    x = np.zeros(n)
    for ratio, amp, tau in ((1.0, 1.0, 0.9), (2.0, 0.12, 0.5), (4.02, 0.16, 0.22), (6.8, 0.05, 0.09)):
        if f * ratio < SR * 0.42:
            x += ga.tone(n, SR, 0.0, f * ratio, tau, amp, rng.uniform(0, TAU), attack=0.003)
    return fade_tail(x, 0.3) * vel


def soft_horn(rng, f, length, vel):
    n = ga.secs(length + 0.25, SR)
    t = ga.axis(n, SR)
    ph = TAU * np.cumsum(f * (1 + 0.002 * np.sin(TAU * 4.4 * t))) / SR
    x = np.zeros(n)
    for h in range(1, 8):
        x += np.sin(h * ph + 0.3 * h) * np.clip(t / (0.05 + 0.03 * h), 0, 1) / h ** 1.6
    return fade_tail(x * ga.onset(t, 0.1), 0.25) * vel


def marimba(rng, f, length, vel):
    return fade_tail(ga.marimba(rng, f, vel, SR), 0.2)


def harp(rng, f, length, vel):
    return fade_tail(ga.pluck(rng, f, vel, SR), 0.25)


def clockwork(rng, high):
    n = ga.secs(0.09, SR)
    f = 2400 if high else 1650
    return ga.modal(n, SR, 0.0005, [f, f * 1.72], [0.012, 0.007], [0.6, 0.3], rng) + ga.band_noise(rng, n, SR, 2500, 8000) * ga.decay_env(n, SR, 0.0005, 0.003, 0.0003) * 0.3


def shaker(rng, _):
    n = ga.secs(0.12, SR)
    return ga.band_noise(rng, n, SR, 4000, 10000) * ga.bump(n, SR, 0.0, 0.025, 0.07)


def hand_drum(rng, high):
    n = ga.secs(0.5, SR)
    f = 118 if high else 74
    return ga.glide(n, SR, 0.0, f * 1.5, f, 0.02, 0.12, 1.0, 0.002) + ga.band_noise(rng, n, SR, 200, 1500) * ga.decay_env(n, SR, 0.0, 0.015, 0.001) * 0.2


# ---------------------------------------------------------------- a piece
MAJOR, MINOR, MIXO, LYDIAN = (0, 2, 4, 5, 7, 9, 11), (0, 2, 3, 5, 7, 8, 10), (0, 2, 4, 5, 7, 9, 10), (0, 2, 4, 6, 7, 9, 11)


class Piece:
    """root: MIDI note of the key (around 48); chords are scale degrees 0..6; one chord lasts two bars of four beats."""

    def __init__(self, seed, bpm, root, mode, lead, arp, percussion=None, motifs=None):
        self.rng = np.random.default_rng(seed)
        self.beat, self.root, self.mode = 60.0 / bpm, root, mode
        self.lead, self.arp, self.percussion = lead, arp, percussion
        self.motifs = motifs
        self.sections = []

    def note(self, degree):
        """MIDI note of a scale degree counted from the root (7 = one octave up)."""
        return self.root + 12 * (degree // 7) + self.mode[degree % 7]

    def section(self, chords, pad=0.0, bass=0.0, arp=0.0, lead=0.0, high=0.0, beat=0.0, motif=0):
        self.sections.append((chords, dict(pad=pad, bass=bass, arp=arp, lead=lead, high=high, beat=beat), motif))
        return self

    def render(self):
        rng, beat = self.rng, self.beat
        slot = 8 * beat
        total = sum(len(c) for c, _, _ in self.sections) * slot
        n = ga.secs(1.0 + total + 7.0, SR)
        layers = {k: np.zeros((n, 2)) for k in ("pad", "bass", "arp", "lead", "high", "beat")}

        def put(layer, at, seg, pan):
            gl, gr = ga.pan_gains(pan)
            ga.add_at(layers[layer], ga.secs(1.0 + at, SR), np.stack([seg * gl, seg * gr], axis=1))

        at, index = 0.0, 0
        for chords, level, motif in self.sections:
            for c, degree in enumerate(chords):
                chord = [degree, degree + 2, degree + 4, degree + 6 if degree in (0, 1, 3, 5) else degree + 7]
                last = index + 1 == sum(len(s[0]) for s in self.sections)
                if level["pad"]:
                    length = slot + (5.5 if last else 2.6)
                    m = ga.secs(length, SR)
                    t = ga.axis(m, SR)
                    env = ga.onset(t, 1.8) * np.cos(0.5 * np.pi * np.clip((t - (length - 2.6 - 2.0 * last)) / (2.6 + 2.0 * last), 0, 1)) ** 2
                    for k, d in enumerate(chord):
                        f = ga.midi_hz(self.note(d) + (12 if self.note(d) < 52 else 0))
                        for cents, pan in ((-6, -0.7), (6, 0.7)):
                            v = ga.pad_voice(rng, f * 2 ** ((cents + rng.uniform(-1.5, 1.5)) / 1200), m, SR)
                            put("pad", at - 0.5, v * env * level["pad"], pan)
                if level["bass"]:
                    for b, (d, share) in enumerate(((degree, 1.0), (degree + (4 if c % 2 else 0), 0.8))):
                        m = ga.secs(4 * beat + (3.0 if last and b else 0.4), SR)
                        t = ga.axis(m, SR)
                        ph = TAU * ga.midi_hz(self.note(d) - 12) * t
                        put("bass", at + b * 4 * beat, fade_tail((np.sin(ph) + 0.35 * np.sin(2 * ph) + 0.12 * np.sin(3 * ph)) * ga.onset(t, 0.05) * np.exp(-t / 2.0), 0.4) * share * level["bass"], 0.0)
                if level["arp"]:
                    figure = [0, 4, 2, 7, 4, 2, 9, 4] if c % 2 == 0 else [0, 2, 4, 7, 9, 7, 4, 2]
                    for i, d in enumerate(figure):
                        if last and i > 4:
                            break
                        put("arp", at + i * beat + rng.uniform(0, 0.012), self.arp(rng, ga.midi_hz(self.note(degree + d)), beat, rng.uniform(0.55, 0.8) * level["arp"]), 0.35 if i % 2 else -0.35)
                if level["lead"]:
                    self.melody(put, at, degree, c, len(chords), motif, level["lead"], last)
                if level["high"] and c % 2 == 0:
                    f = ga.midi_hz(self.note(degree + 4) + 24)
                    put("high", at + 1.5 * beat, fade_tail(ga.bell(rng, f, SR), 0.5) * level["high"], rng.uniform(-0.6, 0.6))
                if level["beat"] and self.percussion and not last:
                    for pos, voice, high, vel, pan in self.percussion:
                        for bar in (0, 4):
                            put("beat", at + (bar + pos) * beat + rng.uniform(0, 0.006), voice(rng, high) * vel * rng.uniform(0.85, 1.0) * level["beat"], pan)
                at += slot
                index += 1
        # Mix by the loudness of the layers where they play, so the balance does not depend on the number of notes.
        dry, send = np.zeros((n, 2)), np.zeros((n, 2))
        for name, target, wet in (("pad", 0.085, 0.5), ("bass", 0.05, 0.05), ("lead", 0.055, 0.45), ("arp", 0.03, 0.45), ("high", 0.012, 0.8), ("beat", 0.011, 0.25)):
            x = layers[name]
            loud = np.abs(x).max(axis=1) > 1e-4
            if not loud.any():
                continue
            x *= target / (np.sqrt(np.mean(np.square(x[loud]))) + 1e-12)
            dry += x
            send += x * wet
        for c in range(2):
            dry[:, c] += 0.6 * ga.convolve(send[:, c], ga.reverb_ir(rng, SR, 3.2, 2.8, 1.3, predelay=0.03))
        x = ga.spectral(dry, SR, ga.bandpass(35.0, 11000.0, 2))
        k = ga.secs(2.5, SR)
        x[-k:] *= (np.cos(0.5 * np.pi * np.arange(1, k + 1) / k) ** 2)[:, None]
        x[:200] *= np.linspace(0, 1, 200)[:, None]
        x *= 10 ** ((MEAN_DB - mean_loudness(x)) / 20.0)
        peak = 20 * math.log10(np.max(np.abs(x)))
        return x * 10 ** (min(0.0, PEAK_DB - peak) / 20.0)

    def melody(self, put, at, degree, c, count, motif, level, last):
        """The motif of the section: (eighth, length in eighths, steps from the chord's root). Every second chord answers it."""
        rng, beat = self.rng, self.beat
        if last:
            put("lead", at, self.lead(rng, ga.midi_hz(self.note(7) + 12), 6 * beat, 0.7 * level), 0.05)
            return
        notes = self.motifs[(motif + c % 2) % len(self.motifs)]
        lift = 7 if self.note(degree) + 12 < 60 else 0
        if c == count - 2:  # towards the end of a phrase it reaches up
            notes = [(e, l, s + (2 if i == len(notes) - 2 else 0)) for i, (e, l, s) in enumerate(notes)]
        for i, (e, length, step) in enumerate(notes):
            note = self.note(degree + step + lift) + 12
            while note > 86:
                note -= 12
            vel = (0.85 if i == 0 else rng.uniform(0.6, 0.78)) * level
            put("lead", at + e * beat / 2 + rng.uniform(0, 0.012), self.lead(rng, ga.midi_hz(note), length * beat / 2, vel), rng.uniform(-0.2, 0.2))


def mean_loudness(x):
    w = ga.spectral(x.mean(axis=1), SR, ga.a_weight)
    return 10 * math.log10(np.mean(w * w) + 1e-12)


SINGING = [[(0, 3, 4), (3, 1, 5), (4, 4, 7), (10, 2, 4), (12, 4, 2)], [(0, 4, 4), (4, 2, 2), (6, 2, 1), (8, 6, 0)],
           [(2, 2, 7), (4, 2, 8), (6, 2, 9), (8, 5, 7), (13, 3, 4)], [(0, 6, 5), (6, 2, 4), (8, 7, 2)]]
DANCING = [[(0, 2, 0), (2, 1, 2), (3, 2, 4), (6, 2, 7), (8, 3, 4), (12, 2, 2)], [(0, 2, 4), (3, 2, 2), (6, 1, 1), (8, 4, 0)],
           [(0, 1, 7), (1, 1, 6), (2, 2, 4), (6, 2, 9), (8, 2, 7), (11, 3, 4)], [(2, 2, 4), (4, 2, 5), (6, 2, 4), (8, 5, 2)]]
DREAMING = [[(0, 6, 4), (8, 6, 7)], [(2, 4, 2), (8, 8, 4)], [(0, 4, 7), (6, 2, 8), (8, 8, 9)], [(4, 10, 4)]]
STRIDING = [[(0, 3, 0), (3, 1, 0), (4, 3, 4), (8, 6, 7)], [(0, 3, 4), (3, 1, 5), (4, 4, 4), (8, 6, 2)],
            [(0, 2, 7), (2, 2, 8), (4, 4, 9), (8, 3, 7), (12, 3, 4)], [(0, 4, 4), (4, 4, 2), (8, 7, 0)]]

LIGHT = [(0.0, hand_drum, 0, 0.8, 0.0), (1.5, hand_drum, 1, 0.45, 0.2), (2.5, hand_drum, 1, 0.5, 0.2)] + [(i + 0.5, shaker, 0, 0.35, -0.3) for i in range(4)]
CLOCK = [(i * 0.5, clockwork, i % 2 == 0, 0.8 if i % 4 == 0 else 0.45, -0.35 if i % 2 else 0.35) for i in range(8)] + [(0.0, hand_drum, 0, 0.9, 0.0), (2.5, hand_drum, 0, 0.5, 0.0)]


def music_day_1():
    p = Piece(4931, 76, 43, MAJOR, flute, harp, motifs=SINGING)
    p.section([0, 3], pad=0.5, arp=0.7)
    p.section([0, 5, 3, 4], pad=0.8, bass=0.8, arp=0.8, lead=0.8)
    p.section([0, 5, 1, 4], pad=1, bass=1, arp=1, lead=1, high=1)
    p.section([3, 2, 5, 4], pad=1, bass=1, arp=0.6, lead=1, motif=2)
    p.section([3, 1], pad=0.7, arp=0.7, high=1)
    p.section([0, 5, 3, 4], pad=1, bass=1, arp=1, lead=0.9, high=1)
    return p.section([3, 0], pad=0.7, bass=0.7, arp=0.5, lead=0.7)


def music_day_2():
    p = Piece(4932, 92, 48, MAJOR, marimba, harp, LIGHT, DANCING)
    p.section([0, 4], arp=0.9, pad=0.3)
    p.section([0, 4, 5, 3], pad=0.5, bass=0.9, lead=0.9, beat=0.5)
    p.section([0, 4, 5, 3], pad=0.7, bass=1, arp=0.8, lead=1, beat=1)
    p.section([5, 2, 3, 4], pad=0.9, bass=1, arp=0.6, lead=1, beat=0.9, motif=2)
    p.section([3, 4, 5, 5], pad=0.8, arp=0.9, high=1)
    p.section([0, 4, 5, 3, 1, 4], pad=0.8, bass=1, arp=0.8, lead=1, beat=1, high=1)
    return p.section([3, 0], pad=0.6, bass=0.6, arp=0.6, lead=0.8)


def music_day_3():
    p = Piece(4933, 66, 41, MAJOR, flute, marimba, motifs=DREAMING + SINGING[:2])
    p.section([0, 5], pad=0.8)
    p.section([0, 2, 3, 1], pad=1, bass=0.7, lead=0.8)
    p.section([5, 3, 0, 4], pad=1, bass=1, arp=0.7, lead=0.9, motif=2)
    p.section([3, 0, 1, 4], pad=0.9, arp=0.8, high=1)
    p.section([0, 2, 3, 4], pad=1, bass=1, arp=0.8, lead=1, high=0.8, motif=4)
    return p.section([3, 0], pad=0.8, bass=0.6, lead=0.7)


def music_night_1():
    p = Piece(4934, 58, 40, MINOR, celesta, harp, motifs=DREAMING)
    p.section([0, 5], pad=0.8)
    p.section([0, 5, 2, 6], pad=1, bass=0.7, lead=0.9)
    p.section([3, 0, 5, 6], pad=1, bass=0.9, arp=0.5, lead=1, motif=2)
    p.section([5, 3], pad=0.8, high=1)
    p.section([0, 5, 3, 6], pad=1, bass=0.8, arp=0.6, lead=0.9, high=0.8)
    return p.section([3, 0], pad=0.8, bass=0.5, lead=0.7)


def music_night_2():
    p = Piece(4935, 54, 45, MINOR, flute, celesta, motifs=[DREAMING[3], DREAMING[1], DREAMING[0], DREAMING[2]])
    p.section([0, 3], pad=0.7, arp=0.4)
    p.section([0, 2, 5, 6], pad=1, bass=0.7, arp=0.6)
    p.section([0, 3, 5, 4], pad=1, bass=0.9, arp=0.6, lead=0.8)
    p.section([5, 6, 2, 3], pad=1, bass=0.9, lead=0.8, high=1, motif=2)
    return p.section([5, 0], pad=0.8, arp=0.5, lead=0.5)


def music_late_1():
    p = Piece(4936, 96, 50, MIXO, soft_horn, marimba, CLOCK, STRIDING)
    p.section([0, 0], pad=0.3, beat=0.7)
    p.section([0, 6, 3, 0], pad=0.6, bass=1, arp=0.8, beat=1)
    p.section([0, 6, 3, 0], pad=0.8, bass=1, arp=0.8, lead=0.9, beat=1)
    p.section([5, 3, 6, 4], pad=1, bass=1, arp=0.6, lead=1, beat=1, high=1, motif=2)
    p.section([3, 6], pad=0.9, arp=0.8, high=1)
    p.section([0, 6, 3, 0, 3, 6], pad=0.9, bass=1, arp=0.9, lead=1, beat=1)
    return p.section([3, 0], pad=0.8, bass=0.8, lead=0.7, beat=0.4)


def music_late_2():
    p = Piece(4937, 84, 46, LYDIAN, celesta, harp, CLOCK[:8], DANCING[:2] + SINGING[2:])
    p.section([0, 1], pad=0.6, arp=0.7)
    p.section([0, 1, 5, 4], pad=0.8, bass=0.9, arp=0.8, lead=0.9, beat=0.6)
    p.section([0, 1, 5, 4], pad=1, bass=1, arp=1, lead=1, beat=0.9)
    p.section([2, 5, 1, 4], pad=1, bass=1, arp=0.6, lead=1, high=1, motif=2)
    p.section([5, 1], pad=0.8, beat=0.6, high=1)
    p.section([0, 1, 5, 4], pad=1, bass=1, arp=1, lead=1, beat=0.9)
    return p.section([1, 0], pad=0.8, bass=0.7, arp=0.6, lead=0.7)


PIECES = {f.__name__: f for f in (music_day_1, music_day_2, music_day_3, music_night_1, music_night_2, music_late_1, music_late_2)}


def main():
    only = next((a[7:] for a in sys.argv if a.startswith("--only=")), None)
    ffmpeg = shutil.which("ffmpeg")
    wav = "--wav" in sys.argv
    if not wav and ffmpeg is None:
        sys.exit("ffmpeg not found on the PATH (or use --wav)")
    (OUT / "music").mkdir(parents=True, exist_ok=True)
    for name, make in PIECES.items():
        if only and name != only:
            continue
        x = make().render()
        w = ga.spectral(x.mean(axis=1), SR, ga.a_weight)
        k = 8 * SR
        course = " ".join(f"{10 * math.log10(np.mean(w[i:i + k] ** 2) + 1e-12):.0f}" for i in range(0, len(w) - k, k))
        if wav:
            ga.write_wav(OUT / "music" / f"{name}.wav", x, SR)
        else:
            with tempfile.TemporaryDirectory() as tmp:
                source = Path(tmp) / f"{name}.wav"
                ga.write_wav(source, x, SR)
                subprocess.run([ffmpeg, "-v", "error", "-y", "-i", str(source), "-c:a", "libvorbis", "-q:a", "4", "-map_metadata", "-1", "-fflags", "+bitexact",
                                "-flags:a", "+bitexact", "-serial_offset", "49", str(OUT / "music" / f"{name}.ogg")], check=True)
        print(f"music/{name}  {len(x) / SR:5.1f} s  peak {20 * math.log10(np.max(np.abs(x))):5.1f}  mean {mean_loudness(x):5.1f} dB(A)  each 8 s: {course}")


if __name__ == "__main__":
    main()
