"""Tao file tests/T5_record_playback/connected_vi.h: cau "Da ket noi thanh cong" (Gemini TTS) -> PCM 16 kHz.

Chay: python server/tools/make_connected_clip.py   (doc key tu server/secrets/gemini.txt)
"""
import base64, json, struct, sys, urllib.request
from pathlib import Path
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
TEXT = sys.argv[1] if len(sys.argv) > 1 else "Đã kết nối thành công"
MODEL, VOICE = "gemini-3.8-flash-lite-tts", "Kore"
OUT = ROOT / "tests/T5_record_playback/connected_vi.h"

key = (ROOT / "server/secrets/gemini.txt").read_text().split()[0]
body = {"contents": [{"parts": [{"text": TEXT}]}],
        "generationConfig": {"responseModalities": ["AUDIO"],
                             "speechConfig": {"voiceConfig": {"prebuiltVoiceConfig": {"voiceName": VOICE}}}}}
req = urllib.request.Request(
    f"https://generativelanguage.googleapis.com/v1beta/models/{MODEL}:generateContent",
    data=json.dumps(body).encode(), headers={"Content-Type": "application/json", "x-goog-api-key": key})
part = json.load(urllib.request.urlopen(req, timeout=60))["candidates"][0]["content"]["parts"][0]["inlineData"]
b = base64.b64decode(part["data"])

rate, pcm = 24000, None
if b[:4] == b"RIFF":
    p = 12
    while p + 8 <= len(b):
        cid, size = b[p:p + 4], struct.unpack("<I", b[p + 4:p + 8])[0]
        if cid == b"fmt ": rate = struct.unpack("<I", b[p + 12:p + 16])[0]
        if cid == b"data": pcm = np.frombuffer(b[p + 8:p + 8 + size], "<i2"); break
        p += 8 + size + (size & 1)
else:
    pcm = np.frombuffer(b, "<i2")
x = pcm.astype(np.float64) / 32768


fs = 16000
if rate != fs:
    half, step, fc = 16, rate / fs, 0.45 * min(rate, fs) / rate
    t = np.arange(int(len(x) * fs / rate)) * step
    y = np.zeros(len(t))
    for k in range(-half + 1, half + 1):
        i = np.floor(t).astype(int) + k
        ok = (i >= 0) & (i < len(x))
        d = t[ok] - i[ok]
        w = 0.42 + 0.5 * np.cos(np.pi * d / half) + 0.08 * np.cos(2 * np.pi * d / half)
        y[ok] += x[i[ok]] * 2 * fc * np.sinc(2 * fc * d) * w
    x = y


w0 = 2 * np.pi * 200 / fs
al, c = np.sin(w0) / (2 * 0.7071), np.cos(w0)
b0, b1, b2, a0, a1, a2 = (1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al
y, x1, x2, y1, y2 = np.zeros(len(x)), 0.0, 0.0, 0.0, 0.0
for n, v in enumerate(x):
    o = (b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0
    x2, x1, y2, y1 = x1, v, y1, o
    y[n] = o
x = y


loud = np.nonzero(np.abs(x) > 0.01)[0]
pad = int(0.03 * fs)
x = x[max(0, loud[0] - pad):min(len(x), loud[-1] + pad)]
x *= 10 ** (-1 / 20) / np.max(np.abs(x))
f = int(0.005 * fs)
x[:f] *= np.linspace(0, 1, f)
x[-f:] *= np.linspace(1, 0, f)
s = np.clip(np.round(x * 32767), -32768, 32767).astype(np.int16)

lines = [", ".join(str(v) for v in s[i:i + 16]) for i in range(0, len(s), 16)]
OUT.write_text(
    "// Tu dong tao boi server/tools/make_connected_clip.py - khong sua tay.\n"
    f"// \"{TEXT}\" ({MODEL}, giong {VOICE}), PCM 16 kHz mono, {len(s) * 1000 // fs} ms.\n"
    "#pragma once\n#include <stdint.h>\n"
    f"const int16_t CONNECTED_PCM[{len(s)}] = {{\n" + ",\n".join(lines) + "\n};\n"
    "const size_t CONNECTED_LEN = sizeof(CONNECTED_PCM) / sizeof(CONNECTED_PCM[0]);\n",
    encoding="utf-8")
print(f"{OUT}: {len(s)} mau = {len(s) * 1000 // fs} ms, tu {rate} Hz")
