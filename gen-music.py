# Synthesizes the bundled Wrapped background tracks (original, instrumental). Run: python gen-music.py
# Needs numpy and ffmpeg on PATH. Output: bundled-music\*.mp3 (embedded into MultiRbx.exe by build.ps1).
import numpy as np, subprocess, wave, os, sys
SR = 44100
rng = np.random.default_rng(7)
out_dir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "bundled-music")
os.makedirs(out_dir, exist_ok=True)

def hz(m): return 440.0 * 2 ** ((m - 69) / 12)

def lowpass(x, a):                       # one-pole low-pass, a in (0,1)
    y = np.empty_like(x); acc = 0.0
    for i in range(len(x)):
        acc += a * (x[i] - acc); y[i] = acc
    return y

def saw(f, n, ph=0.0): return 2 * ((np.arange(n) * f / SR + ph) % 1.0) - 1

def env(n, a, d):                        # fast attack, exponential decay
    t = np.arange(n) / SR
    return np.minimum(t / a, 1.0) * np.exp(-t / d)

def kick(n=int(0.35 * SR)):
    t = np.arange(n) / SR
    f = 45 + 110 * np.exp(-t * 28)
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 9) * 1.1

def hat(n=int(0.06 * SR)):
    return rng.standard_normal(n) * np.exp(-np.arange(n) / SR * 90) * 0.25

def clap(n=int(0.2 * SR)):
    t = np.arange(n) / SR
    return lowpass(rng.standard_normal(n), 0.5) * np.exp(-t * 22) * 0.6

def pluck(f, n):
    t = np.arange(n) / SR
    w = np.sin(2*np.pi*f*t) + 0.4*np.sin(4*np.pi*f*t) + 0.2*np.sin(6*np.pi*f*t)
    return w * env(n, 0.004, 0.22) * 0.5

def place(buf, snd, pos, gain=1.0):
    pos = int(pos)
    if pos >= len(buf): return
    e = min(len(buf), pos + len(snd))
    buf[pos:e] += snd[:e - pos] * gain

def track(name, bpm, root, prog, bars, arp_pat, swing=0.0):
    beat = 60.0 / bpm * SR
    n = int((bars * 4 + 2) * beat)
    L = np.zeros(n); R = np.zeros(n)
    for bar in range(bars):
        deg = prog[bar % len(prog)]            # (chord intervals from root, bass offset)
        chord, boff = deg
        t0 = bar * 4 * beat
        # pad: 3 detuned saws per note, low-passed
        plen = int(4 * beat)
        for k, iv in enumerate(chord):
            f = hz(root + 12 + iv)
            for det, side in ((0.996, 0), (1.004, 1)):
                s = lowpass(saw(f * det, plen), 0.035) * env(plen, 0.35, 3.0) * 0.12
                (L if side == 0 else R)[int(t0):int(t0) + plen] += s[:min(plen, n - int(t0))]
        # bass: every beat, 8th offbeat pump
        for b in range(8):
            f = hz(root - 12 + boff)
            m = int(0.5 * beat)
            s = (np.sin(2*np.pi*f*np.arange(m)/SR) + 0.3*np.sin(4*np.pi*f*np.arange(m)/SR)) * env(m, 0.005, 0.25) * 0.5
            place(L, s, t0 + b * 0.5 * beat); place(R, s, t0 + b * 0.5 * beat)
        # drums (skip first bar for a soft intro)
        if bar >= 1:
            for b in range(4):
                place(L, kick(), t0 + b * beat, 0.9); place(R, kick(), t0 + b * beat, 0.9)
                if b in (1, 3):
                    c = clap(); place(L, c, t0 + b * beat); place(R, c, t0 + b * beat)
            for b in range(8):
                h = hat(); g = 0.8 if b % 2 else 0.5
                off = swing * beat if b % 2 else 0
                place(L, h, t0 + b * 0.5 * beat + off, g); place(R, h, t0 + b * 0.5 * beat + off, g * 0.8)
        # arpeggio / melody
        if bar >= 2:
            for i, step in enumerate(arp_pat):
                if step is None: continue
                iv = chord[step % len(chord)] + 12 * (step // len(chord))
                f = hz(root + 24 + iv); m = int(0.9 * beat)
                p = pluck(f, m)
                pos = t0 + i * 0.5 * beat
                place(L, p, pos, 0.55); place(R, p, pos + 0.012 * SR, 0.55)   # slight stereo offset
    # echo
    d = int(0.75 * beat)
    for ch in (L, R):
        ch[d:] += ch[:-d] * 0.28
        ch[2 * d:] += ch[:-2 * d] * 0.12
    # fade in / out, sidechain-ish duck is skipped for simplicity
    fi, fo = int(1.5 * SR), int(3.0 * SR)
    fade = np.ones(n); fade[:fi] = np.linspace(0, 1, fi); fade[-fo:] = np.linspace(1, 0, fo)
    st = np.stack([L * fade, R * fade], 1)
    st /= max(1e-9, np.abs(st).max()); st *= 0.89
    wav = os.path.join(out_dir, name + ".wav")
    with wave.open(wav, "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((st * 32767).astype("<i2").tobytes())
    mp3 = os.path.join(out_dir, name + ".mp3")
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", wav, "-codec:a", "libmp3lame", "-b:a", "160k", mp3], check=True)
    os.remove(wav)
    print(name, round(n / SR), "s")

maj7 = [0, 4, 7, 11]; min7 = [0, 3, 7, 10]; maj = [0, 4, 7]; min_ = [0, 3, 7]
# Track 1: bright, 116 bpm, F major-ish   (I  V  vi  IV)
track("MultiRbx - Highlights", 116, 53,
      [(maj7, 0), ([7, 11, 14, 17], 7), (min7, 9), ([5, 9, 12, 16], 5)], 24,
      [0, 2, 1, 2, 3, 2, 1, 2])
# Track 2: warm, 100 bpm, A minor      (vi  IV  I  V)
track("MultiRbx - Replay", 100, 57,
      [(min7, 0), ([8, 12, 15, 19], 8), ([3, 7, 10, 14], 3), ([10, 14, 17, 20], 10)], 22,
      [0, None, 2, 1, 3, None, 2, 1], swing=0.06)
# Track 3: driving, 124 bpm, D major   (I  vi  IV  V)
track("MultiRbx - Season Finale", 124, 50,
      [(maj, 0), (min7, 9), ([5, 9, 12], 5), ([7, 11, 14], 7)], 28,
      [0, 1, 2, 1, 0, 1, 2, 3])
