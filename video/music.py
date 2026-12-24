"""合成配乐和音效（原创，无版权素材）。120 BPM，时间点与 promo.html 对应。用法：python3 music.py out.wav"""
import sys, wave
import numpy as np

SR, DUR = 48000, 42
rng = np.random.default_rng(3)
mix = np.zeros((SR * DUR + SR, 2))

def add(t, s, vol=1.0, pan=0.0):
    i = int(t * SR); s = s[:len(mix) - i]
    mix[i:i + len(s), 0] += s * vol * np.cos((pan + 1) * np.pi / 4) * 1.414
    mix[i:i + len(s), 1] += s * vol * np.sin((pan + 1) * np.pi / 4) * 1.414

def T(d): return np.arange(int(d * SR)) / SR
def hz(m): return 440 * 2 ** ((m - 69) / 12)
def lowpass(x, k): # 一阶低通
    n = int(6 / k); h = k * (1 - k) ** np.arange(n); return np.convolve(x, h)[:len(x)]

def kick():
    t = T(.32); return np.sin(2 * np.pi * (48 * t + 7.5 * (1 - np.exp(-t * 32)))) * np.exp(-t * 11)
def hat(d=.05):
    t = T(d); n = rng.normal(size=len(t)); return np.diff(n, prepend=0) * np.exp(-t * 90) * .5
def clap():
    t = T(.2); n = rng.normal(size=len(t)); n = n - lowpass(n, .12)
    return n * (np.exp(-t * 26) + .6 * np.exp(-((t - .012) * 300) ** 2)) * .4
def pluck(m, d=.7):
    t = T(d); f = hz(m)
    return (np.sin(2 * np.pi * f * t) + .5 * np.sin(4 * np.pi * f * t) * np.exp(-t * 9) + .22 * np.sin(2 * np.pi * f * 4 * t) * np.exp(-t * 24)) * np.exp(-t * 5.5) * np.minimum(1, t * 400)
def bass(m, d):
    t = T(d); f = hz(m); s = np.sin(2 * np.pi * f * t) + .35 * np.sin(4 * np.pi * f * t) + .15 * np.sin(6 * np.pi * f * t)
    return s * np.minimum(1, t * 120) * np.minimum(1, (d - t) * 40) * np.exp(-t * 1.5)
def pad(ms, d):
    t = T(d); s = sum(np.sin(2 * np.pi * hz(m) * (1 + e) * t + i) for i, m in enumerate(ms) for e in (-.0018, .0018))
    return s * np.minimum(1, t * 2) * np.minimum(1, (d - t) * 3) / len(ms)
def click():  # 鼠标微动声
    t = T(.03); return (rng.normal(size=len(t)) * np.exp(-t * 500) + .6 * np.sin(2 * np.pi * 2600 * t) * np.exp(-t * 260))
def swoosh(d=.4):
    t = T(d); n = rng.normal(size=len(t)); u = t / d; return (lowpass(n, .12) - lowpass(n, .02)) * np.sin(np.pi * u) ** 2 * 1.6
def tick(m): t = T(.09); return np.sin(2 * np.pi * hz(m) * t) * np.exp(-t * 55)

# 和弦：Bm7 G Dmaj A，每小节 2 秒
CH = [(47, [62, 66, 69, 73]), (43, [59, 62, 67, 71]), (50, [62, 66, 69, 74]), (45, [61, 64, 69, 73])]
ARP = [0, 2, 1, 3, 2, 1, 3, 2]
for bar in range(21):
    t0 = bar * 2; root, ch = CH[bar % 4]
    full, light = 6 <= bar < 18, 3 <= bar < 6 or bar >= 18
    add(t0, pad(ch, 2.05), .05 if bar < 3 else .07)
    if bar >= 1 and bar < 20:
        for i in range(8):
            if bar < 3 and i % 2: continue
            add(t0 + i * .25, pluck(ch[ARP[i]] + (12 if full and i in (3, 6) else 0)), .12 if full else .10, (-.35, .35)[i % 2])
    if full or light:
        for b in range(4):
            if bar < 20: add(t0 + b * .5, kick(), .55 if full else .42)
            if full: add(t0 + b * .5 + .25, hat(), .10, .2)
        if full:
            add(t0 + .5, clap(), .22); add(t0 + 1.5, clap(), .22)
    if bar >= 3 and bar < 20:
        for b, d in ((0, .45), (.75, .22), (1, .45), (1.5, .4)): add(t0 + b, bass(root - 12, d), .26 if full else .2)
add(40, pluck(74, 1.8), .16); add(40, pluck(66, 1.8), .14, -.3); add(40, pluck(62, 1.8), .14, .3); add(40, bass(38, 1.6), .25)

# 音效
for a in (.5, 1.02, 1.36, 1.66): add(a, swoosh(.38 if a == .5 else .2), .35 if a == .5 else .18, .2)
add(2, click(), .5, .25)
add(5.4, swoosh(.65), .55)
for i, t in enumerate((7, 7.5, 8, 8.5, 9, 9.5, 10, 10.5, 11)): add(t, tick(86 + (i * 5) % 12), .16)
for a in (12, 16, 20, 27, 33): add(a - .18, swoosh(.36), .35)
for a in (20.95 + 1.7, 21.2 + .7, 21.45 + 1.45): add(a, click(), .3)
for i in range(9): add(33.9 + i * .14, tick(74 + [0, 2, 4, 7, 9, 12, 14, 16, 19][i]), .14)
add(36.85, swoosh(.65), .55); add(38.6, click(), .5)

m = mix[:SR * DUR]
fade = np.ones(len(m)); n = int(1.2 * SR); fade[-n:] = np.linspace(1, 0, n) ** 1.5
m = np.tanh(m * 1.25 * fade[:, None]); m *= .89 / np.abs(m).max()
with wave.open(sys.argv[1], "wb") as f:
    f.setnchannels(2); f.setsampwidth(2); f.setframerate(SR); f.writeframes((m * 32767).astype("<i2").tobytes())
