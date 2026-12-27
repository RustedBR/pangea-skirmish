#!/usr/bin/env python3
"""Sons das ações (2026-12-26): gravações livres da Kenney (CC0: Impact Sounds e RPG Audio) cortadas e somadas, com vento, água, fogo e
graves sintetizados aqui. Cada som sai em várias tomadas (nome.wav, nome_2.wav...), que o jogo sorteia para não repetir.
O ponto forte de cada golpe fica no instante anotado em MARCOS: o jogo adianta o som para esse ponto cair no acerto.
Uso: make_action_sfx.py <pasta kenney-impactos> <pasta kenney-rpg> <saída>"""
import glob, os, sys, wave
import numpy as np
import soundfile as sf
from scipy.signal import butter, resample_poly, sosfilt
SR = 44100
IMP, RPG, OUT = sys.argv[1:4]
R = np.random.default_rng(7)
ARQ = {os.path.basename(f).rsplit(".", 1)[0]: f for d in (IMP, RPG) for f in glob.glob(d + "/**/*", recursive=True) if f.lower().endswith((".wav", ".ogg"))}

def filtro(x, lo=None, hi=None, ordem=2):
    if lo: x = sosfilt(butter(ordem, lo, "high", fs=SR, output="sos"), x)
    if hi: x = sosfilt(butter(ordem, min(hi, SR * .45), "low", fs=SR, output="sos"), x)
    return x
def grava(nome, tom=0., db=0., lo=None, hi=None, corta=None, some=.02):
    """uma gravação: tom em semitons (muda junto a duração), corte e fade no fim"""
    x, sr = sf.read(ARQ[nome], always_2d=True); x = x.mean(1); alvo = SR / sr / 2 ** (tom / 12); x = resample_poly(x, int(round(alvo * 1000)), 1000)
    ini = np.argmax(np.abs(x) > .02 * np.abs(x).max()); x = x[max(0, ini - 40):]                     # começa no ataque
    if corta: x = x[:int(corta * SR)]
    n = min(len(x), int(some * SR)); x[-n:] *= np.linspace(1, 0, n) ** 1.5
    x = filtro(x, lo, hi); return x / (np.abs(x).max() + 1e-9) * 10 ** (db / 20)
def ruido(d): return R.standard_normal(int(d * SR))
def curva(d, pico, sobe=2., cai=2.5):
    t = np.arange(int(d * SR)) / SR; return np.where(t < pico, (t / max(pico, 1e-4)) ** sobe, np.clip(1 - (t - pico) / max(d - pico, 1e-4), 0, 1) ** cai)
def vento(d, pico, f0, f1, f2, db=0., q=1.3, sobe=2.2, cai=2.2):
    """ar cortado: ruído numa faixa que sobe de f0 até f1 no pico e desce até f2"""
    x = ruido(d); t = np.arange(len(x)) / SR; f = np.interp(t, [0, pico, d], [f0, f1, f2]); lo = ba = 0.; y = np.empty_like(x); k = 1 / q
    for i in range(len(x)):                                                                                              # filtro de estado variável: a faixa anda a cada amostra
        g = 2 * np.sin(np.pi * min(f[i], 9000) / SR); lo += g * ba; hi = x[i] - lo - k * ba; ba += g * hi; y[i] = ba
    y *= curva(d, pico, sobe, cai); return y / (np.abs(y).max() + 1e-9) * 10 ** (db / 20)
def grave(d, f0, f1, db=0., cai=3.):
    t = np.arange(int(d * SR)) / SR; f = f1 + (f0 - f1) * np.exp(-t * 14); x = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * cai / d) * np.clip(t / .003, 0, 1); x = np.tanh(1.6 * x); x[-400:] *= np.linspace(1, 0, 400)
    return x / np.abs(x).max() * 10 ** (db / 20)
def estalos(d, n, db=0., lo=1200, hi=9000, ini=0., cai=1.5):
    """faíscas e brasa: estalos curtos espalhados, mais juntos no começo"""
    y = np.zeros(int(d * SR))
    for p in ini + (d - ini - .03) * R.random(n) ** cai:
        m = int(R.uniform(.003, .016) * SR); s = R.standard_normal(m) * np.exp(-np.arange(m) / m * 5) * R.uniform(.25, 1); i = int(p * SR); y[i:i + m] += s
    y = filtro(y, lo, hi); return y / (np.abs(y).max() + 1e-9) * 10 ** (db / 20)
def sino(d, fs, db=0., cai=4., bate=0.):
    t = np.arange(int(d * SR)) / SR; y = sum(np.sin(2 * np.pi * f * t + R.uniform(0, 6)) * np.exp(-t * cai * (1 + .25 * i)) * (1 + bate * np.sin(2 * np.pi * (5 + i) * t)) / (1 + .5 * i) for i, f in enumerate(fs))
    y *= np.clip(t / .004, 0, 1); y[-600:] *= np.linspace(1, 0, 600); return y / np.abs(y).max() * 10 ** (db / 20)
def agua(d, pico, db=0., bolhas=26, f=(300, 1500)):
    y = vento(d, pico, f[0], f[1], f[0] * .8, 0, 1.0, 1.6, 1.8) * .8; t0 = np.arange(int(.05 * SR)) / SR
    for _ in range(bolhas):
        p = R.uniform(.05, d - .1); f0 = R.uniform(380, 1500); b = np.sin(2 * np.pi * (f0 * t0 + f0 * 5 * t0 ** 2)) * np.exp(-t0 * 70) * R.uniform(.08, .30) * np.interp(p, [0, pico, d], [.3, 1, .4]); i = int(p * SR); y[i:i + len(b)] += b
    y = filtro(y, 120, 9000); return y / np.abs(y).max() * 10 ** (db / 20)
def junta(*cam, cauda=0.):
    """(inicio em s, som)"""
    n = max(int(a * SR) + len(x) for a, x in cam); y = np.zeros(n + int(cauda * SR))
    for a, x in cam: i = int(a * SR); y[i:i + len(x)] += x
    if cauda:                                                                                                            # sala pequena: poucas repetições filtradas
        e = np.zeros_like(y)
        for k, (at, g) in enumerate(((.031, .22), (.053, .16), (.079, .12), (.113, .08), (.151, .05))): i = int(at * SR); e[i:] += filtro(y, 200, 4500 - 500 * k)[:len(y) - i] * g
        y += e
    return y
def limita(x, teto=.84, olha=.0015, solta=.070):
    """segura os picos olhando um pouco à frente e devolve o volume em 70 ms, sem distorcer"""
    n = int(olha * SR); a = np.abs(x); a = np.max(np.lib.stride_tricks.sliding_window_view(np.pad(a, (0, n)), n + 1), axis=1); alvo = np.minimum(1, teto / np.maximum(a, 1e-9)); g = np.empty_like(alvo); v = 1.; k = 1 - np.exp(-1 / (solta * SR))
    for i, t in enumerate(alvo): v = t if t < v else v + (t - v) * k; g[i] = v
    return x * g
S = {}      # nome -> (lista de tomadas, volume alvo em LUFS, marco em s)
def som(nome, tomadas, lufs, marco=0.): S[nome] = (tomadas, lufs, marco)

# ---- golpes: o marco é o instante do acerto (o ar vem antes, a pancada é o sfx_hit do dano)
som("sfx_slash", [junta((0, vento(.30, .15, 500, 2600 + 300 * i, 900, 0)), (.03, vento(.24, .12, 2500, 6500, 3000, -9, 2.5)), (.05, grava(f"knife_slice{'_2' if i % 2 else ''}", -1 + i, -9, 1500, corta=.30))) for i in range(3)], -17, .16)
som("sfx_chop", [junta((0, vento(.40, .22, 180, 1100 + 120 * i, 350, 0, 1.1)), (.05, vento(.30, .17, 900, 2400, 900, -10)), (.0, grava(f"cloth_{1 + i}", -5, -13, corta=.35))) for i in range(3)], -17, .23)
som("sfx_thrust", [junta((0, sino(.34, (660 * 1.06 ** i, 990 * 1.06 ** i, 1490, 2210), -7, 9, .3)), (0, vento(.34, .06, 900, 3600, 700, -2, 1.6, 1.2)), (0, grave(.16, 260, 90, -8))) for i in range(2)], -17, .02)
def corda(f, d=.30):
    n = int(SR / f); b = R.uniform(-1, 1, n); y = np.empty(int(d * SR))
    for i in range(len(y)): y[i] = b[i % n]; b[i % n] = .985 * .5 * (b[i % n] + b[(i + 1) % n])
    y *= np.linspace(1, 0, len(y)) ** 1.3; return filtro(y, 90, 5000) / np.abs(y).max()
som("sfx_bow", [junta((0, corda(150 + 12 * i, .22) * .8), (0, grava(f"impact_wood_light_00{i}", -3, -9)), (.01, vento(.30, .07, 1200, 4200, 1800, -4, 2., 1.3))) for i in range(3)], -17, .0)
som("sfx_bite", [junta((.02, vento(.22, .13, 160, 600, 200, -6, 1.4)), (.14, grava(f"impact_soft_heavy_00{i}", -4, -2, corta=.2)), (.14, grava(f"impact_wood_medium_00{i}", 5, -9, 700)), (.19, grava(f"impact_punch_medium_00{i}", -2, -6, corta=.2))) for i in range(3)], -17, .15)
som("sfx_hit", [junta((0, grava(f"impact_punch_heavy_00{i}", -2 + i % 3, 0, corta=.32, some=.12)), (0, grava(f"impact_soft_heavy_00{i}", -3, -3, corta=.25, some=.1)), (.004, grava(f"impact_metal_light_00{i % 5}", -4, -17, 900, corta=.12)), (0, grave(.16, 120, 52, -5))) for i in range(4)], -16)
som("sfx_critical", [junta((0, grava("impact_punch_heavy_000", -4, 0, corta=.4, some=.15)), (0, grave(.45, 150, 38, -1)), (.01, grava("impact_metal_heavy_001", -3, -7)), (.02, grava("impact_bell_heavy_004", 2, -13)), (.01, estalos(.25, 22, -14)), cauda=.2)], -14)
som("sfx_block", [junta((0, grava(f"impact_plate_heavy_00{i}", -1 + i, 0, corta=.40, some=.15)), (0, grava(f"impact_plank_medium_00{i}", -4, -5, corta=.25, some=.1)), (0, grava(f"impact_metal_medium_00{i}", 1, -6)), (0, grave(.12, 160, 70, -8))) for i in range(3)], -16)
som("sfx_dodge", [junta((0, vento(.32, .11, 350, 1700 + 250 * i, 500, 0, 1.2)), (.02, grava(f"cloth_{2 + i}", 1, -5, corta=.30)), (.20, grava(f"footstep_grass_00{i}", 0, -12, corta=.25))) for i in range(3)], -20)
som("sfx_miss", [vento(.26, .11, 600, 2300 + 200 * i, 900, 0, 1.5) for i in range(2)], -22)
som("sfx_dash", [junta((0, grave(.20, 150, 45, -4)), (0, vento(.42, .07, 300, 2600, 350, 0, 1.0, 1.1, 2.)), (.01, vento(.30, .06, 2200, 6000, 2200, -12, 2.)), (0, grava("impact_soft_heavy_001", -5, -6, corta=.2)))], -16)
som("sfx_tackle", [junta((0, grava("impact_punch_heavy_001", -5, 0, corta=.45, some=.2)), (0, grava("impact_plate_heavy_002", -4, -3, corta=.45, some=.2)), (0, grave(.40, 130, 36, 0)), (.015, grava("impact_plank_medium_001", -6, -8, corta=.3)), (.05, grava("handle_small_leather", -3, -14)), cauda=.15)], -14)
som("sfx_death", [junta((0, grava("cloth_belt", -3, -7)), (.18, grava(f"impact_soft_heavy_00{2 + i}", -6, 0)), (.19, grave(.30, 90, 36, -4)), (.24, grava("drop_leather", -4, -7)), (.32, grava(f"impact_metal_light_00{i}", -5, -14))) for i in range(2)], -19)
# ---- magias físicas: o marco é o auge do gesto
def trovao(d=.9): x = filtro(ruido(d), 35, 320, 3); x *= np.exp(-np.arange(len(x)) / SR * 4.2) * (1 + .5 * np.sin(2 * np.pi * 17 * np.arange(len(x)) / SR)); return x / np.abs(x).max()
som("sfx_fury", [junta((0, grave(.9, 170, 30, 0, 4.)), (0, trovao() * .9), (0, vento(.75, .05, 200, 1500, 120, -5, .9, 1., 2.4)), (.01, estalos(.75, 90, -7, 900, 10000)), (0, grava("impact_mining_001", -7, -6, corta=.5, some=.2)), cauda=.25)], -13)
som("sfx_stone", [junta((0, grava("impact_plate_heavy_004", -3, 0)), (0, grava("impact_bell_heavy_002", -4, -6)), (.005, grava("metal_pot_2", -5, -9, corta=.7, some=.3)), (0, grave(.30, 140, 48, -5)), *[(.10 + .035 * k, grava(f"impact_metal_light_00{k % 5}", 3 + k, -22 - k)) for k in range(5)], cauda=.25)], -15)
som("sfx_shield_magic", [junta((0, grava("impact_bell_heavy_003", 3, -5)), (0, grava("impact_glass_medium_002", -5, -5)), (.01, sino(.95, (587, 880, 1174, 1760, 2349), -5, 3.6, .25)), (0, grave(.30, 150, 60, -6)), (.03, vento(.70, .16, 700, 3000, 900, -14, 2.)), cauda=.3)], -15)
som("sfx_guard", [junta((0, grava(f"impact_metal_heavy_00{i}", 2, 0)), (0, grava(f"impact_bell_heavy_00{3 + i % 2}", 6, -8, corta=.45, some=.2)), (0, grave(.12, 180, 80, -8))) for i in range(3)], -16)
som("sfx_shatter", [junta((0, grava("impact_glass_heavy_001", -3, 0)), (0, grava("impact_plate_heavy_000", -2, -3)), (0, grave(.25, 130, 45, -5)), *[(.09 + .055 * k + R.uniform(0, .02), grava(f"impact_{'glass' if k % 2 else 'metal'}_light_00{k % 5}", -2 + k % 4, -9 - 1.5 * k)) for k in range(8)], cauda=.2)], -15)
som("sfx_flow", [junta((0, agua(.95, .22, 0, 40)), (.0, vento(.90, .20, 250, 900, 200, -8, .9)), (.42, agua(.55, .16, -4, 18, (350, 1800))))], -17)
som("sfx_flow_push", [junta((0, agua(.60, .09, 0, 30, (300, 2200))), (0, grave(.25, 110, 45, -6)), (.03, grava("impact_soft_heavy_004", -4, -10)))], -16)
som("sfx_aim", [junta((0, vento(.55, .16, 1200, 3300, 1700, 0, 3.2, 1.4, 1.6)), (.05, vento(.60, .24, 500, 1300, 600, -7, 1.2)), (.12, sino(.55, (1568, 2093), -20, 5, .4)))], -20)
# ---- magias dos elementos
som("sfx_spell_fire", [junta((0, vento(.75, .10, 180, 1300, 200, 0, .8, 1.2, 1.7)), (0, grave(.30, 120, 45, -5)), (.02, estalos(.75, 70, -8, 800, 7000, cai=1.1))) for i in range(2)], -16)
som("sfx_spell_water", [junta((0, agua(.65, .10, 0, 34, (350, 2400))), (0, grave(.18, 120, 60, -10))) for i in range(2)], -16)
som("sfx_spell_earth", [junta((0, grava(f"impact_mining_00{i}", -5, 0, corta=.75, some=.25)), (0, grave(.45, 100, 32, -2)), (.05, grava(f"impact_soft_heavy_00{i}", -7, -4))) for i in range(2)], -15)
som("sfx_spell_air", [junta((0, vento(.70, .16, 350, 2300, 400, 0, 1.4, 1.3, 1.6)), (.05, vento(.60, .20, 1800, 4200, 1500, -10, 3.))) for i in range(2)], -18)
som("sfx_spell_magic", [junta((0, sino(.75, (523, 784, 1046, 1568, 2093), -2, 5, .35)), (0, grava(f"impact_glass_medium_00{i}", 2, -8)), (0, vento(.55, .08, 900, 3400, 900, -9, 2.))) for i in range(2)], -17)
som("sfx_wall", [junta((0, trovao(.8) * .7), *[(.16 * k, grava(f"impact_mining_00{k}", -6 - k, -1 - k, corta=.6, some=.2)) for k in range(3)], (.34, grave(.4, 90, 32, 0)), (.34, grava("impact_plank_medium_002", -8, -8)))], -15)
som("sfx_heal", [junta((0, sino(.9, (659, 988, 1318), -3, 4.)), (.10, sino(.8, (784, 1174, 1568), -4, 4.)), (.20, sino(.8, (988, 1480, 1976), -5, 3.6)), (0, vento(.8, .3, 1500, 4000, 2000, -20, 2.)))], -19)
som("sfx_burn", [junta((0, estalos(.50, 45, 0, 700, 8000, cai=1.1)), (0, vento(.50, .10, 250, 900, 250, -5, .9)))], -21)
som("sfx_cast_start", [junta((0, vento(.55, .42, 300, 2600, 1600, -6, 2.4, 1.6, 1.5)), (.0, sino(.60, (392, 587, 784), -4, 2.2, .3) * curva(.60, .40, 1.2, 1.5)))], -22)
som("sfx_interrupt", [junta((0, grava("impact_glass_heavy_004", -4, 0)), (0, grave(.25, 200, 50, -4)), (.03, grava("impact_punch_medium_001", -3, -5)))], -16)
som("sfx_leap", [junta((0, grava("impact_soft_heavy_002", -3, -7, corta=.2)), (0, vento(.40, .12, 300, 1700, 400, 0, 1.1)))], -18)
som("sfx_step", [grava(f"footstep_{i}", -1, 0, corta=.22) for i in range(5)], -26)
som("sfx_step_grass", [grava(f"footstep_grass_00{i}", -1, 0, corta=.30, some=.12) for i in range(5)], -26)

# ---- magias de fogo (2026-12-26): Brasa, Explosão, Vapor, Magma e Chama arcana, um som por momento
R = np.random.default_rng(21)
def sobe(d,f0,f1,db=0.,cai=2.):      # tom que sobe: a panela apitando, a succao
    t=np.arange(int(d*SR))/SR;f=f0*(f1/f0)**(t/d);x=np.sin(2*np.pi*np.cumsum(f)/SR)+.4*np.sin(4*np.pi*np.cumsum(f)/SR);x*=np.clip(t/(d*.6),0,1)**cai;x[-300:]*=np.linspace(1,0,300);return x/np.abs(x).max()*10**(db/20)
def curto(*a,cauda=0.,d=1.62):      # o teste pede menos de 1,7 s
    x=junta(*a,cauda=cauda)[:int(d*SR)];n=int(.45*SR);x[-n:]*=np.linspace(1,0,n)**1.3;return x
def ao_contrario(x):return x[::-1].copy()
som("sfx_snap",[junta((0,grava("impact_wood_light_002",9,0,900,corta=.07,some=.03)),(0,grava("impact_generic_light_001",10,-4,1500,corta=.06,some=.03)),(.004,estalos(.22,26,-6,2500,12000,cai=2.2)),(.01,vento(.24,.05,1800,5200,2600,-12,2.)),cauda=.15) for i in range(2)],-18)
som("sfx_ignite",[junta((0,grave(.55,160,34,0,3.5)),(0,vento(1.15,.09,160,1900+200*i,170,0,.8,1.1,1.8)),(0,grava(f"impact_soft_heavy_00{i}",-6,-4,corta=.3,some=.15)),(.02,estalos(1.1,120,-7,700,8000,cai=1.0)),(0,trovao(.7)*.5),cauda=.2) for i in range(2)],-14)
som("sfx_burst_throw",[junta((0,vento(.36,.07,500,3000,900,0,1.4,1.1)),(0,grave(.18,190,70,-8)),(.01,estalos(.25,18,-14)))],-19)
som("sfx_implode",[junta((0,ao_contrario(vento(.27,.03,300,3400,260,0,1.1,1.,2.))),(0,sobe(.26,140,620,-9,1.6)),(.02,ao_contrario(estalos(.24,40,-12,1500,9000))))],-17,.25)
som("sfx_blast",[curto((0,grave(1.3,190,26,2,3.2)),(0,trovao(1.4)),(0,grava("impact_mining_000",-9,-2,corta=.8,some=.4)),(0,grava("impact_plate_heavy_001",-9,-5,corta=.5,some=.3)),(.0,vento(1.4,.06,140,2200,110,-1,.8,.9,2.2)),(.03,estalos(1.2,140,-8,600,9000)),(.16,grave(.8,70,28,-4,3.)),cauda=.35) for i in range(2)],-12)
som("sfx_drop",[junta((0,agua(.42,.08,0,22,(400,2600))),(.0,vento(.34,.12,500,1700,600,-10,1.6)))],-20)
som("sfx_fire_thread",[junta((0,vento(.34,.06,700,4200,1200,0,1.8,1.)),(0,estalos(.32,34,-9,1200,9000)),(0,grave(.12,240,100,-9)))],-18)
som("sfx_boil",[junta((0,sobe(.20,700,2900,-5,.9)),(0,agua(.24,.12,-3,40,(600,3400))),(0,vento(.22,.19,1500,6500,5000,-3,1.8,1.4)))],-18,.18)
som("sfx_steam",[curto((0,grave(.40,150,42,-3)),(0,vento(1.5,.05,2600,6200,2400,0,.7,.7,1.6)),(0,vento(1.1,.08,500,1500,300,-6,.9)),(0,grava("impact_glass_light_002",-6,-13)),(.02,agua(.7,.06,-9,24)),cauda=.2) for i in range(2)],-16)
som("sfx_magma_arm",[junta((0,vento(.34,.28,120,700,500,0,.8,1.4)),(0,ao_contrario(estalos(.34,46,-7,500,6000))),(.0,grave(.34,48,64,-4,.6)),(.06,grava("impact_mining_002",-10,-9,None,2500,corta=.25,some=.1)))],-19)
som("sfx_magma_throw",[junta((0,grave(.35,170,42,0)),(0,vento(.55,.10,170,1200,200,0,.8,1.1)),(0,grava("impact_punch_heavy_002",-6,-3,corta=.3,some=.12)),(.02,estalos(.45,40,-9,600,6000)))],-16)
som("sfx_magma_hit",[junta((0,grave(.75,120,28,1)),(0,grava("impact_mining_003",-8,0,corta=.8,some=.3)),(0,grava("impact_soft_heavy_003",-9,-2)),(.03,agua(.9,.10,-6,30,(120,520))),(.02,vento(1.1,.10,140,900,130,-3,.8,1.,1.8)),(.05,estalos(1.0,70,-10,500,5000)),cauda=.25) for i in range(2)],-14)
som("sfx_circle",[junta((0,sino(.75,(392,587,880,1174,1760),-3,3.2,.5)*curva(.75,.14,.8,1.6)),(0,vento(.5,.24,900,3600,1500,-12,2.4)),(0,ao_contrario(sino(.30,(1568,2349),-14,4.))))],-20)
som("sfx_lance",[junta((0,vento(.42,.05,900,6200,1500,0,1.5,.9)),(0,sino(.50,(740,1108,1661,2217),-7,7.,.3)),(0,grave(.22,210,60,-4)))],-16)
som("sfx_pierce",[junta((0,grava("impact_glass_heavy_002",-2,-3)),(0,grave(.45,170,40,0)),(0,grava("impact_punch_heavy_003",-3,-3,corta=.3,some=.12)),(.01,sino(.8,(523,831,1245,1865),-6,4.5,.4)),(.02,vento(.7,.06,300,2600,300,-6,1.,1.)),cauda=.25) for i in range(2)],-15)

# ---- magias de água (2026-12-26): Jato d'água, Onda, Bálsamo, Lama e Maré mental
R=np.random.default_rng(33)
def molha(i,d=.9,forte=0.):      # agua batendo e caindo: chiado curto e grave + pingos
    return [(0,grave(.30,150+10*i,44,-2+forte)),(0,vento(.34,.012,900,5200,700,0+forte,1.0,1.4)),(.015,vento(d,.05,1500+200*i,3200,900,-7+forte,.8,1.2,2.2)),(.03,agua(d,.05,-4,44,(260,2400))),(0,grava(f"impact_soft_heavy_00{i}",-3,-6,corta=.3,some=.15))]
som("sfx_water_coil",[junta((0,vento(.32,.24,500,2600,1900,-3,1.6,1.2)),(0,agua(.32,.22,-1,34,(500,3000))),(.02,sobe(.28,180,520,-14,1.4)))],-20)
som("sfx_jet",[curto((0,vento(.62,.02,1100,6800,2600,0,1.3,.7,1.2)),(0,vento(.60,.03,260,900,340,-5,1.,.9)),(0,grave(.22,230,70,-5)),(.02,agua(.5,.06,-8,40,(700,3600))),d=.75)],-17)
som("sfx_splash",[curto(*molha(i),d=1.1) for i in range(1,3)],-16)
som("sfx_water_gather",[junta((0,sobe(.26,90,260,-4,1.2)),(0,agua(.26,.18,0,40,(180,1300))),(0,ao_contrario(vento(.26,.04,400,1800,300,-6,1.1))))],-18,.12)
som("sfx_water_burst",[curto(*molha(i,1.4,1.5),(0,grave(.9,130,30,1,2.6)),(.02,vento(1.3,.05,300,2400,240,-3,.8,1.,1.8)),d=1.5) for i in range(1,3)],-15)
som("sfx_balm_gather",[junta((0,agua(.34,.24,-3,26,(700,2800))),(0,sino(.34,(784,1175),-9,3.)*curva(.34,.22,.8,1.2)),(0,vento(.34,.26,1200,3200,2400,-12,2.0)))],-21)
som("sfx_balm_flow",[curto((0,vento(.62,.20,700,2600,900,-5,1.4,1.1)),(0,agua(.62,.24,-3,46,(600,2600))),(.05,sino(.55,(587,880,1174),-12,2.4)*curva(.55,.2,.8,1.4)),d=.8)],-20)
som("sfx_balm",[curto((0,sino(1.3,(784,1175,1568,2349),0,2.6,.45)),(.07,sino(1.1,(988,1480,1976),-5,2.8,.4)),(.02,agua(.8,.06,-9,26,(900,3400))),(0,vento(.9,.10,1800,5200,2400,-15,1.2)),d=1.5)],-19,.2)
som("sfx_mud_gather",[junta((0,agua(.32,.24,0,24,(110,520))),(0,vento(.32,.24,140,520,380,-5,.9,1.2)))],-20)
som("sfx_mud_slam",[curto((0,grave(.55,120,34,1,3.)),(0,grava("impact_soft_heavy_002",-5,0,corta=.4,some=.2)),(0,grava("impact_mining_001",-10,-9,None,1800,corta=.25,some=.1)),(.02,agua(.45,.05,-3,26,(110,700))),(.01,vento(.4,.02,300,1400,200,-6,.8,1.4)),d=.8)],-16)
som("sfx_mud",[curto((0,grave(.8,92,28,-1,2.4)),(0,agua(1.2,.12,0,38+4*i,(80,460))),(.02,vento(.9,.08,160,900,120,-5,.7,1.1,2.)),(.10,agua(.9,.2,-5,16,(60,240))),d=1.4) for i in range(2)],-17)
som("sfx_tide_gather",[junta((0,ao_contrario(sino(.34,(330,494,740,988),-3,4.))),(0,vento(.34,.27,400,1900,1400,-8,1.6,1.2)))],-20)
som("sfx_tide",[curto((0,vento(.70,.18,260,2100,400,0,.9,1.1,1.4)),(0,agua(.6,.2,-6,40,(300,1700))),(0,sino(.65,(247,370,554,740),-8,2.6,.5)*curva(.65,.18,.8,1.4)),(0,grave(.35,120,50,-6)),d=.85)],-17)
som("sfx_tide_grab",[curto((0,sino(1.0,(311,466,622,932,1244),-2,3.6,.5)),(0,grave(.40,180,46,-1)),(0,grava("impact_glass_heavy_002",-8,-9,corta=.4,some=.2)),(.04,vento(.6,.3,1400,3600,2200,-12,2.2)),d=1.1)],-17)
som("sfx_mana_in",[curto((0,sino(.9,(622,932,1244,1865),-2,3.4,.4)),(0,ao_contrario(vento(.22,.03,900,3600,700,-8,1.4))),(.0,sobe(.20,420,1240,-12,1.)),d=1.0)],-20,.15)

# ---- magias de terra (2026-12-26): Lasca de pedra, Tempestade de areia, Espinhos e Muralha
R=np.random.default_rng(47)
def pedrinhas(d,n,db,f0=300,f1=2600,cai=1.6):      # pedras miudas caindo e rolando: estalos graves e secos
    y=np.zeros(int(d*SR))
    for i in range(n):
        t=d*R.random()**cai*.92;k=int(R.integers(0,5));g=grava(f"impact_mining_00{k}",float(R.uniform(2,11)),0,f0,f1,corta=.09,some=.06)*R.uniform(.25,1)*(1-.6*t/d);i0=int(t*SR);g=g[:len(y)-i0];y[i0:i0+len(g)]+=g
    return y/max(1e-6,np.abs(y).max())*10**(db/20)
som("sfx_stone_lift",[junta((0,grave(.34,46,82,-1,.8)),(0,vento(.34,.20,130,700,420,-6,.8,1.3)),(.02,pedrinhas(.32,12,-5)),(.0,ao_contrario(grava("impact_mining_002",-8,-7,None,1800,corta=.28,some=.1))))],-18)
som("sfx_stone_shot",[junta((0,vento(.22,.02,700,3600,1100,0,1.3,1.)),(0,grava(f"impact_generic_light_00{i}",-4,-6,corta=.08,some=.05)),(0,grave(.10,210,90,-8))) for i in range(1,4)],-20)
som("sfx_stone_hit",[junta((0,grava(f"impact_mining_00{i}",1,0,corta=.30,some=.16)),(0,grava(f"impact_punch_medium_00{i}",-4,-5,corta=.2,some=.1)),(.02,pedrinhas(.42,9,-9))) for i in range(1,4)],-17)
som("sfx_stone_break",[curto((0,grave(.50,130,36,0,3.)),(0,grava("impact_mining_004",-5,0,corta=.6,some=.3)),(0,grava("impact_plate_heavy_002",-10,-9,None,2200,corta=.3,some=.2)),(.03,pedrinhas(.85,24,-4)),(.02,vento(.6,.04,200,1500,260,-9,.8,1.2)),d=1.0)],-15)
som("sfx_stone_pin",[junta((0,grava("impact_mining_001",-3,0,corta=.35,some=.2)),(.03,grava("impact_mining_003",0,-3,corta=.3,some=.2)),(.055,grava("impact_mining_000",2,-5,corta=.3,some=.2)),(0,grave(.24,120,44,-3)))],-17)
som("sfx_sand_gather",[junta((0,vento(.42,.32,900,5200,3800,0,.7,1.1)),(0,vento(.42,.30,260,1100,800,-6,.9,1.2)))],-20)
som("sfx_sand_throw",[junta((0,vento(.46,.08,700,5600,1500,0,.8,1.0)),(0,vento(.40,.06,180,900,300,-5,.9)))],-19)
som("sfx_sand_open",[curto((0,vento(1.4,.18,400,6200,2300,0,.6,.9,1.3)),(0,vento(1.4,.22,120,900,260,-2,.8,.9)),(0,grave(.5,110,40,-3)),(.05,pedrinhas(1.0,16,-13,600,4200)),d=1.5)],-17)
som("sfx_spikes",[junta((0,grava("impact_metal_light_002",6,0,corta=.18,some=.1)),(.02,grava("impact_metal_light_004",9,-4,corta=.2,some=.12)),(0,vento(.14,.02,2400,7600,3000,-8,1.6)),(.0,sino(.4,(1244,1976,2793),-12,7.)))],-19)
som("sfx_wall_slam",[curto((0,grave(.75,105,27,2,2.8)),(0,grava("impact_mining_001",-9,0,corta=.7,some=.3)),(0,grava("impact_soft_heavy_003",-7,-1)),(.03,pedrinhas(.7,18,-7)),d=1.0)],-14)
som("sfx_wall_rise",[curto((0,grave(.62,38,64,1,.7)),(0,vento(.60,.30,90,620,240,-2,.7,1.2)),(0,pedrinhas(.60,26,-4,200,1800,1.0)),(.44,grava(f"impact_mining_00{i}",-6,0,corta=.4,some=.2)),(.44,grave(.30,96,34,0)),d=.95) for i in range(3)],-15)
som("sfx_wall_lock",[junta((0,sino(.7,(311,466,622,932),0,4.,.5)),(0,grava("impact_mining_002",-2,-3,corta=.3,some=.2)),(0,grave(.24,150,52,-3)))],-18,.1)
som("sfx_wall_crack",[junta((0,grava(f"impact_plank_medium_00{i}",-6,-3,300,None,corta=.16,some=.08)),(0,grava(f"impact_mining_00{i}",3,0,corta=.28,some=.16)),(.02,estalos(.30,18,-8,900,6000)),(.05,pedrinhas(.4,8,-10))) for i in range(1,3)],-17)
som("sfx_wall_fall",[curto((0,grave(1.1,90,24,2,2.2)),(0,grava("impact_mining_003",-10,0,corta=.9,some=.4)),(.08,grava("impact_mining_000",-7,-1,corta=.7,some=.3)),(.18,grava("impact_mining_004",-4,-3,corta=.6,some=.3)),(.02,pedrinhas(1.25,44,-2,180,2200,1.3)),(.0,vento(1.3,.10,130,1100,170,-5,.7,1.,1.8)),d=1.5)],-14)
som("sfx_wall_push",[curto((0,grave(.80,42,54,1,.6)),(0,vento(.80,.25,80,520,220,-1,.7,1.)),(0,pedrinhas(.80,40,-3,200,1600,1.0)),d=1.0)],-16)

# ---- magias de ar (2026-12-27): Rajada, batida e Passo do vento
R=np.random.default_rng(61)
def silvo(d,f0,f1,db):      # assobio fino do vento entre folhas
    n=int(d*SR);t=np.arange(n)/SR;f=np.linspace(f0,f1,n)*(1+.03*np.sin(2*np.pi*5.5*t));return np.sin(2*np.pi*np.cumsum(f)/SR)*np.sin(np.pi*t/d)**1.5*10**(db/20)
def folhas(d,n,db):return pedrinhas(d,n,db,2600,9000,1.1)
som("sfx_wind_gather",[junta((0,vento(.40,.33,300,3400,2600,0,.9,1.2)),(0,vento(.40,.34,120,900,700,-5,.9,1.3)),(.05,silvo(.32,620,1280,-17)),(.02,folhas(.34,10,-20)))],-20)
som("sfx_wind_burst",[curto((0,grave(.34,190,44,0,3.2)),(0,vento(.40,.015,2600,5200,420,0,.8,1.1)),(0,grava("impact_soft_heavy_001",-3,-4,corta=.25,some=.14)),(.03,vento(.50,.06,240,1300,200,-5,.8,1.)),d=.7)],-15)
som("sfx_wind_hit",[curto((0,grave(.30,150,48,-1,3.)),(0,grava("impact_punch_medium_001",-3,-3,corta=.22,some=.12)),(0,vento(.75,.10,500,3000,300,0,.8,1.1,1.1)),(.06,silvo(.45,1500,720,-18)),(.04,folhas(.6,16,-17)),d=.95)],-16)
som("sfx_wind_slam",[curto((0,grave(.46,120,34,1,3.)),(0,grava("impact_soft_heavy_003",-5,0,corta=.4,some=.2)),(0,grava("impact_plank_medium_002",-6,-6,corta=.3,some=.18)),(.03,pedrinhas(.5,12,-12)),(.05,folhas(.9,30,-13)),d=1.0)],-15)
som("sfx_wind_leap",[curto((0,grave(.36,140,40,0,3.)),(0,vento(.60,.10,380,5200,2600,0,.7,1.1)),(.04,silvo(.46,700,2300,-15)),(0,vento(.40,.03,160,900,200,-4,.9,1.)),(.05,folhas(.5,14,-18)),d=.8)],-16)
som("sfx_wind_land",[curto((0,grave(.50,110,30,2,2.8)),(0,grava("impact_soft_heavy_002",-6,-1,corta=.35,some=.2)),(0,vento(.95,.05,900,3800,260,0,.7,1.,1.1)),(.05,folhas(.8,20,-17)),d=1.05)],-15)
som("sfx_wind_wave",[curto((0,vento(1.0,.16,200,2400,180,0,.7,1.,1.2)),(0,grave(.6,70,30,-1,1.6)),(.05,silvo(.6,900,420,-19)),d=1.1)],-17)

# ---- Visao arcana (2026-12-27): a luz que corre para a testa e o olho que se abre
R=np.random.default_rng(73)
som("sfx_sight_gather",[junta((0,ao_contrario(sino(.42,(415,622,830,1245,1661),-3,3.4,.5))),(0,vento(.42,.36,500,3600,2400,-9,1.4,1.2)),(.02,sobe(.38,240,620,-12,1.4)))],-21)
som("sfx_sight_open",[curto((0,sino(1.5,(207,311,415,622,830,1245),0,2.2,.6)),(0,grave(.70,96,38,-2,1.8)),(.02,vento(1.1,.16,300,3000,600,-8,1.2,1.,1.3)),(.10,sino(1.2,(1661,2489,3322),-13,3.2,.8)),(0,ao_contrario(sino(.20,(622,932),-8,5.))),d=1.55)],-18,.05)

os.makedirs(OUT, exist_ok=True)
import pyloudnorm
with open(os.path.join(OUT, "marcos.txt"), "w") as m:
    for nome, (tom, lufs, marco) in S.items():
        for i, x in enumerate(tom):
            x = filtro(x, 28); n = max(len(x), int(.45 * SR)); y = np.zeros(n); y[:len(x)] = x                               # a medida de volume precisa de 0,4 s
            med = pyloudnorm.Meter(SR); y *= 10 ** ((lufs - med.integrated_loudness(y)) / 20); g = 1.
            for _ in range(5): z = limita(y * g); g *= 10 ** (np.clip(lufs - med.integrated_loudness(z), -3, 3) / 20); g = min(g, 2.8)   # até 9 dB de ajuda: mais que isso achata a pancada
            y = limita(y * g)[:len(x)]
            k = min(len(y), int(.012 * SR)); y[-k:] *= np.linspace(1, 0, k)
            with wave.open(os.path.join(OUT, nome + ("" if i == 0 else f"_{i + 1}") + ".wav"), "wb") as w: w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((np.clip(y, -1, 1) * 32767).astype("<i2").tobytes())
        m.write(f"{nome} {len(tom)} {marco}\n")
print(len(S), "sons,", sum(len(t[0]) for t in S.values()), "tomadas")
