import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

VI_UPPER = 'ÀÁÂÃÈÉÊÌÍÒÓÔÕÙÚÝĂĐĨŨƠƯ'
CHARS = sorted(set(
    [chr(c) for c in range(0x20, 0x7F)]
    + list(VI_UPPER + VI_UPPER.lower())
    + [chr(c) for c in range(0x1EA0, 0x1EFA)]
    + ['–', '…', '·']
))
VLW_VERSION = 11


def glyph(font, ch):
    x0, y0, x1, y1 = font.getbbox(ch, anchor='ls')
    advance = round(font.getlength(ch))
    if x1 <= x0 or y1 <= y0:
        return ord(ch), 0, 0, advance, 0, 0, b''
    w, h = x1 - x0, y1 - y0
    img = Image.new('L', (w, h), 0)
    ImageDraw.Draw(img).text((-x0, -y0), ch, font=font, fill=255, anchor='ls')
    return ord(ch), h, w, advance, -y0, x0, img.tobytes()


def vlw(ttf, size):
    font = ImageFont.truetype(ttf, size)
    ascent, descent = font.getmetrics()
    glyphs = [glyph(font, ch) for ch in CHARS]
    out = bytearray(struct.pack('>6i', len(glyphs), VLW_VERSION, size, 0, ascent, descent))
    for code, h, w, advance, dy, dx, _ in glyphs:
        out += struct.pack('>7i', code, h, w, advance, dy, dx, 0)
    for *_, bitmap in glyphs:
        out += bitmap
    return bytes(out)


def header(name, data):
    rows = ',\n'.join(','.join(map(str, data[i:i + 32])) for i in range(0, len(data), 32))
    return f'#pragma once\n#include <Arduino.h>\n\nconst uint8_t {name}[] PROGMEM = {{\n{rows}\n}};\n'


ttf, size, name, out = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4]
Path(out).write_text(header(name, vlw(ttf, size)), encoding='ascii')
print(f'{out}: {len(CHARS)} glyphs')
