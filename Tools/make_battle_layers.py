#!/usr/bin/env python3
"""Camadas da música de batalha (2026-12-26): a MESMA música inteira em três arquivos do mesmo tamanho, que o jogo toca juntos.
  camada_fundo       graves da banda (tubas, bombardinos): suave, sempre presente
  camada_sopros      o resto da banda (trompetes, clarinetas, flautas)
  camada_percussao   caixa, bumbo e pratos
Somadas dão a música original. Só o volume de cada uma muda na batalha, então nada troca de tom nem de tempo.
Uso: demucs -n htdemucs -o <pasta> musica.wav ; make_battle_layers.py <pasta com drums/bass/other/vocals.wav> [saída]
Os arquivos ficam só na máquina (Assets/Resources/Audio/Local, no .gitignore): a gravação não é nossa."""
import os, sys, wave
import numpy as np
SR = 44100
INICIO, FIM = 0.33, 234.01   # Dobrado 220: a volta cai dois tempos depois do acorde final (a primeira nota está em 0,39 s)
ALVO_PICO = 0.97

def ler(p):
    with wave.open(p) as w:
        assert w.getframerate() == SR and w.getsampwidth() == 2, p
        return np.frombuffer(w.readframes(w.getnframes()), "<i2").reshape(-1, w.getnchannels()).astype(np.float64) / 32768

src = sys.argv[1]; out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Assets", "Resources", "Audio", "Local")
perc = ler(os.path.join(src, "drums.wav")); banda = sum(ler(os.path.join(src, n + ".wav")) for n in ("other", "bass", "vocals"))
# divisão por frequência sem mexer na fase: graves inteiros até 350 Hz, nada acima de 1400 Hz; sopros = o que sobra
F = np.fft.rfft(banda, axis=0); f = np.fft.rfftfreq(len(banda), 1 / SR)
k = np.clip(np.log2(np.maximum(f, 1) / 350) / np.log2(1400 / 350), 0, 1); fundo = np.fft.irfft(F * (np.cos(k * np.pi / 2) ** 2)[:, None], len(banda), axis=0)
cam = {"camada_fundo": fundo, "camada_sopros": banda - fundo, "camada_percussao": perc}
a, z = int(INICIO * SR), int(FIM * SR); cam = {n: x[a:z].copy() for n, x in cam.items()}
# o trio do meio é bem mais fraco: sobe devagar (mesmo ganho nas três camadas) para as ações não murcharem ali
tot = sum(cam.values()).mean(1); h = SR // 2; r = np.array([np.sqrt((tot[i:i + h] ** 2).mean()) + 1e-6 for i in range(0, len(tot), h)])
db = 20 * np.log10(r); jan = np.hanning(25); jan /= jan.sum(); suave = np.convolve(np.concatenate([db[-12:], db, db[:12]]), jan, "valid")   # circular: a volta do loop não pula
sobe = np.clip((np.percentile(suave, 70) - suave) * 0.7, -1, 4.5); g = 10 ** (np.interp(np.arange(len(tot)) / h, np.arange(len(sobe)) + 0.5, sobe) / 20)
for n in cam: cam[n] *= g[:, None]
print("ganho do trio: ate +%.1f dB" % sobe.max())
ganho = ALVO_PICO / max(np.abs(x).max() for x in cam.values())   # por camada: a soma passa de 1, mas o jogo toca a música a no máximo 35%
b = int(0.01 * SR); rampa = np.linspace(0, 1, b)[:, None]
os.makedirs(out, exist_ok=True)
for n, x in cam.items():
    x *= ganho; x[:b] *= rampa; x[-b:] *= rampa[::-1]
    with wave.open(os.path.join(out, n + ".wav"), "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR); w.writeframes((np.clip(x, -1, 1) * 32767).astype("<i2").tobytes())
    print(n, len(x), "amostras")
print("ganho %.3f" % ganho)
