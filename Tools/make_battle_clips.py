#!/usr/bin/env python3
"""Recorta os clipes da música de batalha. Uso: make_battle_clips.py "Dobrado 220ogg.ogg"
Os clipes ficam só na máquina (Assets/Resources/Audio/Local, no .gitignore)."""
import os, subprocess, sys, wave
import numpy as np

SR = 44100
GAIN = 0.7  # a fonte passa de 0 dBFS (pico ~1,4); o mesmo ganho em todos mantém o equilíbrio
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Resources", "Audio", "Local")

src = np.frombuffer(subprocess.check_output(
    ["ffmpeg", "-v", "error", "-i", sys.argv[1], "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"]),
    np.float32).reshape(-1, 2)
n = lambda s: int(round(s * SR))

def fades(x, fin, fout):
    x = x.copy()
    if fin: x[:n(fin)] *= np.linspace(0, 1, n(fin))[:, None]
    if fout: x[-n(fout):] *= np.linspace(1, 0, n(fout))[:, None]
    return x

def loop(start, length):
    """O começo do trecho entra em crossfade (sin/cos) com o que vem logo depois do fim."""
    x, x_n = src[start:start + length].copy(), n(0.5)
    a = np.linspace(0, np.pi / 2, x_n)[:, None]
    x[:x_n] = x[:x_n] * np.sin(a) + src[start + length:start + length + x_n] * np.cos(a)
    return x

clips = {
    "intro": fades(src[n(0.34):n(0.34) + n(14.06)], 0.02, 0.16),
    "planejamento": loop(4892454, 1462804),
    "iniciativa": loop(676053, 1462598),
    "acoes": loop(1315944, 1460713),
    "ataque": fades(src[n(80.13):n(80.13) + n(1.0)], 0, 0.3),
}
os.makedirs(OUT, exist_ok=True)
for name, x in clips.items():
    with wave.open(os.path.join(OUT, name + ".wav"), "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((np.clip(x * GAIN, -1, 1) * 32767).astype("<i2").tobytes())
    print(name, len(x), "amostras", "pico %.2f" % (np.abs(x).max() * GAIN))
