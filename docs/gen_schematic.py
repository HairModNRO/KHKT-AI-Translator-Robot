"""Sinh so do nguyen ly kieu Proteus (SVG) + trang HTML.
python -I gen_schematic.py <out.html> <out.svg>
"""
import sys, html

sys.stdout.reconfigure(encoding="utf-8")
OUT_HTML, OUT_SVG = sys.argv[1], sys.argv[2]

C = dict(sheet="#FFFFF4", grid="#D3D3BC", frame="#8A8A70", body="#7A1F1F", bodyfill="#FFF7C7",
         wire="#0B7A33", pin="#1D2B8F", ink="#1A1A1A", muted="#6B6B55", red="#D7262B", green="#1E9E3A")
FONT = "'JetBrains Mono', ui-monospace, Consolas, monospace"


def esc(s):
    return html.escape(s, quote=True)


def text(x, y, s, size=11, fill=None, anchor="start", weight="normal"):
    return (f'<text x="{x}" y="{y}" font-size="{size}" fill="{fill or C["ink"]}" '
            f'text-anchor="{anchor}" font-weight="{weight}">{esc(s)}</text>')


def wire(*pts):
    p = " ".join(f"{x},{y}" for x, y in pts)
    return (f'<polyline points="{p}" fill="none" stroke="{C["wire"]}" stroke-width="2" '
            f'stroke-linejoin="round" stroke-linecap="round"/>')


def line(x1, y1, x2, y2, color=None, w=2):
    return f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="{color or C["ink"]}" stroke-width="{w}"/>'


def dot(x, y):
    return f'<circle cx="{x}" cy="{y}" r="3.6" fill="{C["wire"]}"/>'


def gnd(x, y):
    return "".join([
        wire((x, y), (x, y + 12)),
        line(x - 12, y + 12, x + 12, y + 12, w=2.2),
        line(x - 8, y + 17, x + 8, y + 17, w=2.2),
        line(x - 4, y + 22, x + 4, y + 22, w=2.2),
    ])


def power(x, y, label, direction):
    if direction == "up":
        return wire((x, y), (x, y - 28)) + line(x - 10, y - 28, x + 10, y - 28, w=2.4) + \
            text(x, y - 35, label, 11, anchor="middle", weight="bold")
    return wire((x, y), (x + 28, y)) + line(x + 28, y - 10, x + 28, y + 10, w=2.4) + \
        text(x + 35, y + 4, label, 11, weight="bold")


def cap(x, y, polar):
    """Tu dung: ban tren tai y, ban duoi tai y+9. Day noi vao (x,y) va (x,y+9)."""
    s = line(x - 12, y, x + 12, y, w=2.4)
    if polar:
        s += (f'<path d="M{x-12},{y+13} Q{x},{y+5} {x+12},{y+13}" fill="none" '
              f'stroke="{C["ink"]}" stroke-width="2.4"/>')
        s += text(x - 19, y - 2, "+", 13, weight="bold")
    else:
        s += line(x - 12, y + 9, x + 12, y + 9, w=2.4)
    return s


def resistor(x, y1, y2):
    return (f'<rect x="{x-6}" y="{y1}" width="12" height="{y2-y1}" fill="{C["bodyfill"]}" '
            f'stroke="{C["body"]}" stroke-width="2"/>')


def led(x, y, color, arrows_left):
    """LED huong xuong: anode tai (x,y), cathode tai (x,y+17)."""
    s = (f'<polygon points="{x-10},{y} {x+10},{y} {x},{y+17}" fill="{color}" '
         f'stroke="{C["ink"]}" stroke-width="1.6"/>')
    s += line(x - 11, y + 17, x + 11, y + 17, w=2.4)
    d = -1 if arrows_left else 1
    for oy in (3, 10):
        x1, y1 = x + d * 12, y + oy
        x2, y2 = x + d * 23, y + oy - 8
        s += (f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="{C["ink"]}" '
              f'stroke-width="1.4" marker-end="url(#ah)"/>')
    return s


def switch_h(x1, x2, y):
    mx = (x1 + x2) / 2
    s = line(x1 - 2, y - 9, x2 + 2, y - 9, w=2.4)
    s += line(mx, y - 9, mx, y - 18, w=1.8) + line(mx - 6, y - 18, mx + 6, y - 18, w=2)
    for cx in (x1, x2):
        s += f'<circle cx="{cx}" cy="{y}" r="2.8" fill="{C["sheet"]}" stroke="{C["ink"]}" stroke-width="1.6"/>'
    return s


def nc(x, y):
    return line(x - 5, y - 5, x + 5, y + 5, C["red"], 2) + line(x - 5, y + 5, x + 5, y - 5, C["red"], 2)


def body(x0, y0, x1, y1):
    return (f'<rect x="{x0}" y="{y0}" width="{x1-x0}" height="{y1-y0}" fill="{C["bodyfill"]}" '
            f'stroke="{C["body"]}" stroke-width="2.2"/>')


def stub(x1, y1, x2, y2):
    return line(x1, y1, x2, y2, C["body"], 2)


S = []
W, H = 1500, 1000


S.append(f'<rect x="0" y="0" width="{W}" height="{H}" fill="{C["sheet"]}"/>')
S.append(f'<rect x="30" y="30" width="1440" height="940" fill="url(#grid)"/>')
S.append(f'<rect x="10" y="10" width="1480" height="980" fill="none" stroke="{C["frame"]}" stroke-width="1.6"/>')
S.append(f'<rect x="30" y="30" width="1440" height="940" fill="none" stroke="{C["frame"]}" stroke-width="1"/>')
for i in range(7):
    cx = 30 + 1440 / 7 * (i + 0.5)
    S.append(text(round(cx), 24, str(i + 1), 10, C["muted"], "middle"))
    S.append(text(round(cx), 985, str(i + 1), 10, C["muted"], "middle"))
    if i:
        bx = round(30 + 1440 / 7 * i)
        S.append(line(bx, 10, bx, 30, C["frame"], 1) + line(bx, 970, bx, 990, C["frame"], 1))
for i, r in enumerate("ABCDE"):
    cy = 30 + 940 / 5 * (i + 0.5)
    S.append(text(20, round(cy) + 4, r, 10, C["muted"], "middle"))
    S.append(text(1480, round(cy) + 4, r, 10, C["muted"], "middle"))
    if i:
        by = round(30 + 940 / 5 * i)
        S.append(line(10, by, 30, by, C["frame"], 1) + line(1470, by, 1490, by, C["frame"], 1))


EX0, EX1, EY0, EY1 = 640, 880, 118, 696
def py(i): return 150 + 36 * i
LEFT = ["EN", "VP", "VN", "D34", "D35", "D32", "D33", "D25", "D26", "D27", "D14", "D12", "D13", "GND", "VIN"]
RIGHT = ["D23", "D22", "TX0", "RX0", "D21", "D19", "D18", "D5", "TX2", "RX2", "D4", "D2", "D15", "GND", "3V3"]
GPIO = {"VP": "36", "VN": "39", "D34": "34", "D35": "35", "D32": "32", "D33": "33", "D25": "25", "D26": "26",
        "D27": "27", "D14": "14", "D12": "12", "D13": "13", "D23": "23", "D22": "22", "TX0": "1", "RX0": "3",
        "D21": "21", "D19": "19", "D18": "18", "D5": "5", "TX2": "17", "RX2": "16", "D4": "4", "D2": "2", "D15": "15"}
S.append(body(EX0, EY0, EX1, EY1))
for i, n in enumerate(LEFT):
    y = py(i)
    S.append(stub(600, y, EX0, y))
    S.append(text(EX0 + 8, y + 4, n, 11, C["pin"]))
    if n in GPIO:
        S.append(text(620, y - 4, GPIO[n], 9, C["muted"], "middle"))
for i, n in enumerate(RIGHT):
    y = py(i)
    S.append(stub(EX1, y, 920, y))
    S.append(text(EX1 - 8, y + 4, n, 11, C["pin"], "end"))
    if n in GPIO:
        S.append(text(900, y - 4, GPIO[n], 9, C["muted"], "middle"))
S.append(f'<rect x="722" y="124" width="76" height="20" fill="none" stroke="{C["muted"]}" stroke-dasharray="3 3"/>')
S.append(text(760, 138, "ANTEN", 9, C["muted"], "middle"))
S.append(f'<rect x="727" y="670" width="66" height="22" fill="none" stroke="{C["muted"]}" stroke-width="1.4"/>')
S.append(text(760, 685, "USB", 10, C["muted"], "middle", "bold"))
S.append(text(760, 392, "ESP32", 17, C["body"], "middle", "bold"))
S.append(text(760, 410, "DevKit 30P", 11, C["body"], "middle"))
S.append(text(760, 425, "CP2102", 11, C["body"], "middle"))
S.append(text(EX0, 108, "U1", 13, weight="bold"))
S.append(text(EX1, 108, "ESP32-30P", 12, anchor="end"))


MX0, MX1, MY0, MY1 = 320, 440, 312, 416
S.append(body(MX0, MY0, MX1, MY1))
for y, n in ((330, "SCK"), (366, "SD"), (402, "WS")):
    S.append(stub(MX1, y, 480, y))
    S.append(text(MX1 - 7, y + 4, n, 11, C["pin"], "end"))
for y, n in ((330, "VDD"), (366, "L/R"), (402, "GND")):
    S.append(stub(280, y, MX0, y))
    S.append(text(MX0 + 7, y + 4, n, 11, C["pin"]))
S.append(text(380, 356, "Mic", 10, C["body"], "middle"))
S.append(text(380, 369, "I2S", 10, C["body"], "middle"))
S.append(text(MX0, 304, "U2", 13, weight="bold"))
S.append(text(MX1, 304, "INMP441", 12, anchor="end"))

for y in (330, 366, 402):
    S.append(wire((480, y), (600, y)))

S.append(wire((280, 330), (90, 330)))

S.append(wire((230, 330), (230, 318)))
S.append(f'<path d="M230,318 a5,4.5 0 0 0 0,-9 a5,4.5 0 0 0 0,-9 a5,4.5 0 0 0 0,-9 a5,4.5 0 0 0 0,-9" fill="none" stroke="{C["ink"]}" stroke-width="2.2"/>')
S.append(wire((230, 282), (230, 270)) + line(220, 270, 240, 270, w=2.4) + text(230, 263, "+3V3", 11, anchor="middle", weight="bold"))
S.append(text(218, 298, "L1", 11, anchor="end", weight="bold") + text(218, 311, "10µH", 10, anchor="end"))
S.append(dot(230, 330) + dot(180, 330))
S.append(wire((90, 330), (90, 380)) + cap(90, 380, False) + wire((90, 389), (90, 470)))
S.append(wire((180, 330), (180, 380)) + cap(180, 380, True) + wire((180, 389), (180, 470)))
S.append(text(108, 380, "C5", 11, weight="bold") + text(108, 394, "100nF", 10))
S.append(text(198, 380, "C4", 11, weight="bold") + text(198, 394, "10µF", 10) + text(198, 407, "tantalum", 9, C["muted"]))
S.append(wire((280, 366), (255, 366), (255, 470)) + wire((280, 402), (255, 402)) + dot(255, 402))
S.append(wire((90, 470), (255, 470)) + dot(180, 470) + dot(220, 470) + gnd(220, 470))


S.append(wire((600, 438), (545, 438)) + switch_h(505, 545, 438) + wire((505, 438), (470, 438), (470, 500)))
S.append(wire((600, 474), (545, 474)) + switch_h(505, 545, 474) + wire((505, 474), (470, 474)) + dot(470, 474))
S.append(gnd(470, 500))
S.append(text(458, 442, "SW1  Nút A (Việt→Anh)", 11, anchor="end"))
S.append(text(458, 478, "SW2  Nút B (Anh→Việt)", 11, anchor="end"))


S.append(wire((600, 618), (530, 618), (530, 640)) + gnd(530, 640))
S.append(wire((600, 654), (570, 654), (570, 780), (1170, 780), (1170, 440)))
S.append(dot(570, 720) + dot(1170, 520))
S.append(wire((570, 720), (470, 720), (470, 758)) + cap(470, 758, True) + wire((470, 767), (470, 800)) + gnd(470, 800))
S.append(text(488, 760, "C3", 11, weight="bold") + text(488, 774, "470µF", 10) + text(488, 788, "10V", 10))
S.append(text(870, 771, "+5V  ·  VIN (từ USB hoặc LM2596)", 11, C["wire"], "middle", "bold"))


S.append(f'<rect x="700" y="800" width="375" height="158" fill="none" stroke="{C["body"]}" stroke-width="1.4" stroke-dasharray="6 4"/>')
S.append(text(710, 817, "NGUỒN B (chạy thật): adapter 9V + LM2596", 10, C["body"], weight="bold"))
S.append(body(720, 840, 770, 900))
S.append(text(745, 866, "DC", 10, C["body"], "middle", "bold") + text(745, 880, "9V", 10, C["body"], "middle"))
S.append(text(720, 834, "J1", 12, weight="bold"))
for y, n in ((855, "+"), (885, "−")):
    S.append(stub(770, y, 790, y) + text(780, y - 4, n, 10, C["pin"], "middle"))
S.append(body(840, 840, 990, 905))
S.append(text(915, 868, "LM2596", 12, C["body"], "middle", "bold") + text(915, 884, "Buck → 5.0V", 10, C["body"], "middle"))
S.append(text(840, 834, "U4", 12, weight="bold"))
for y, n in ((855, "IN+"), (885, "IN−")):
    S.append(stub(820, y, 840, y) + text(848, y + 4, n, 10, C["pin"]))
for y, n in ((855, "OUT+"), (885, "OUT−")):
    S.append(stub(990, y, 1010, y) + text(982, y + 4, n, 10, C["pin"], "end"))
S.append(wire((790, 855), (820, 855)))
S.append(wire((790, 885), (820, 885)) + dot(805, 885) + gnd(805, 885))
S.append(wire((1010, 855), (1040, 855), (1040, 780)) + dot(1040, 780))
S.append(wire((1010, 885), (1025, 885)) + gnd(1025, 885))
S.append(text(710, 932, "Chỉnh biến trở ra đúng 5.0V TRƯỚC khi nối tải.", 10, C["red"], weight="bold"))
S.append(text(710, 947, "Không cắm USB cùng lúc với nguồn LM2596.", 10, C["red"], weight="bold"))


AX0, AX1, AY0, AY1 = 1060, 1290, 270, 400
S.append(body(AX0, AY0, AX1, AY1))
for y, n in ((294, "DIN"), (330, "LRC"), (366, "BCLK")):
    S.append(stub(1020, y, AX0, y))
    S.append(text(AX0 + 8, y + 4, n, 11, C["pin"]))
    S.append(wire((920, y), (1020, y)))
for x, n in ((1120, "GND"), (1170, "VIN"), (1220, "GAIN"), (1265, "SD")):
    S.append(stub(x, AY1, x, 440))
    S.append(text(x, AY1 - 8, n, 10, C["pin"], "middle"))
for y, n in ((310, "OUT+"), (340, "OUT−")):
    S.append(stub(AX1, y, 1330, y))
    S.append(text(AX1 - 8, y + 4, n, 11, C["pin"], "end"))
S.append(text(1175, 324, "Ampli I2S", 12, C["body"], "middle", "bold"))
S.append(text(1175, 340, "Class-D 3W", 10, C["body"], "middle"))
S.append(text(AX0, 262, "U3", 13, weight="bold"))
S.append(text(AX1, 262, "MAX98357A", 12, anchor="end"))
S.append(gnd(1120, 440))
S.append(nc(1220, 440) + nc(1265, 440))
S.append(text(1242, 464, "để trống", 10, C["red"], "middle"))

S.append(wire((1170, 520), (1340, 520)) + dot(1250, 520))
S.append(wire((1250, 520), (1250, 556)) + cap(1250, 556, True) + wire((1250, 565), (1250, 600)) + gnd(1250, 600))
S.append(wire((1340, 520), (1340, 556)) + cap(1340, 556, False) + wire((1340, 565), (1340, 600)) + gnd(1340, 600))
S.append(text(1268, 552, "C1", 11, weight="bold") + text(1268, 566, "1000µF", 10) + text(1268, 580, "16V", 10))
S.append(text(1358, 552, "C2", 11, weight="bold") + text(1358, 566, "100nF", 10))

S.append(wire((1330, 310), (1340, 310)) + wire((1330, 340), (1340, 340)))
S.append(f'<rect x="1340" y="300" width="16" height="50" fill="{C["bodyfill"]}" stroke="{C["body"]}" stroke-width="2"/>')
S.append(f'<polygon points="1356,300 1384,276 1384,374 1356,350" fill="{C["bodyfill"]}" stroke="{C["body"]}" stroke-width="2"/>')
S.append(text(1394, 318, "LS1", 13, weight="bold") + text(1394, 334, "4Ω 3W", 10))


S.append(wire((920, 438), (1060, 438), (1060, 488)) + resistor(1060, 488, 528) + wire((1060, 528), (1060, 548)))
S.append(led(1060, 548, C["green"], arrows_left=False) + wire((1060, 565), (1060, 590)) + gnd(1060, 590))
S.append(wire((920, 474), (980, 474), (980, 488)) + resistor(980, 488, 528) + wire((980, 528), (980, 548)))
S.append(led(980, 548, C["red"], arrows_left=True) + wire((980, 565), (980, 590)) + gnd(980, 590))
S.append(text(1072, 506, "R1", 11, weight="bold") + text(1072, 520, "330Ω", 10))
S.append(text(992, 506, "R2", 11, weight="bold") + text(992, 520, "330Ω", 10))
S.append(text(1090, 556, "LED1 xanh", 11, weight="bold") + text(1090, 570, "(WiFi)", 10))
S.append(text(992, 556, "LED2 đỏ", 11, weight="bold") + text(992, 570, "(thu âm)", 10))
S.append(wire((920, 654), (972, 654)) + power(972, 654, "+3V3", "right"))


notes = [
    ("GHI CHÚ", True),
    ("1. Mọi ký hiệu GND nối chung với nhau = thanh (−) breadboard.", False),
    ("2. +3V3: dây riêng từ chân 3V3 của U1 tới VDD của U2. Không nối 5V vào mic.", False),
    ("3. +5V: từ cổng USB của U1 (PC hoặc sạc 5V/2A) HOẶC từ LM2596 (khung nét đứt). Chỉ dùng 1 nguồn.", False),
    ("4. C1, C2 cắm sát U3 · C3 sát U1 · C4, C5 sát U2.", False),
    ("5. L1 lọc nhiễu nguồn mic. Khi test trên breadboard có thể thay L1 bằng 1 dây nối.", False),
]
for k, (s, b) in enumerate(notes):
    S.append(text(50, 862 + k * 19, s, 11, weight="bold" if b else "normal"))
TB = [
    f'<rect x="1090" y="860" width="380" height="110" fill="{C["sheet"]}" stroke="{C["frame"]}" stroke-width="1.4"/>',
    line(1090, 892, 1470, 892, C["frame"], 1), line(1090, 920, 1470, 920, C["frame"], 1),
    line(1090, 945, 1470, 945, C["frame"], 1), line(1340, 920, 1340, 970, C["frame"], 1),
    text(1100, 882, "ROBOT PHIÊN DỊCH VIỆT ↔ ANH", 13, weight="bold"),
    text(1100, 911, "Sơ đồ nguyên lý · nguồn USB 5V hoặc LM2596", 11),
    text(1100, 937, "Bo: ESP32 DevKit 30P (CP2102)", 10), text(1350, 937, "Rev: A", 10),
    text(1100, 962, "Ngày: 21/11/2026", 10), text(1350, 962, "Tờ: 1/1", 10),
]
S.extend(TB)

DEFS = (f'<defs><pattern id="grid" width="20" height="20" patternUnits="userSpaceOnUse">'
        f'<circle cx="1" cy="1" r="0.9" fill="{C["grid"]}"/></pattern>'
        f'<marker id="ah" viewBox="0 0 6 6" refX="5" refY="3" markerWidth="5" markerHeight="5" orient="auto">'
        f'<path d="M0,0 L6,3 L0,6 z" fill="{C["ink"]}"/></marker></defs>')
ARIA = ("Sơ đồ nguyên lý: ESP32 30 chân ở giữa; mic INMP441 bên trái nối SCK-D32, SD-D33, WS-D25, VDD lên 3V3; "
        "nút A ở D26, nút B ở D27 xuống GND; ampli MAX98357A bên phải nối DIN-D21, LRC-D19, BCLK-D18, VIN lên 5V từ "
        "chân VIN; LED xanh ở TX2 (GPIO17), LED đỏ ở RX2 (GPIO16) qua trở 330 ohm; tụ 1000µF sát ampli, 470µF sát ESP32; nguồn B: adapter 9V qua LM2596 ra 5V.")


def svg(extra_attrs):
    return (f'<svg viewBox="0 0 {W} {H}" role="img" aria-label="{esc(ARIA)}" font-family="{esc(FONT)}" '
            f'{extra_attrs}>{DEFS}{"".join(S)}</svg>')


with open(OUT_SVG, "w", encoding="utf-8") as f:
    f.write('<?xml version="1.0" encoding="UTF-8"?>\n')
    f.write(svg(f'xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}"'))


def mini(content, w=64, h=44):
    return (f'<svg viewBox="0 0 {w} {h}" width="{w}" height="{h}" aria-hidden="true" font-family="{esc(FONT)}">'
            f'<defs><marker id="ah2" viewBox="0 0 6 6" refX="5" refY="3" markerWidth="5" markerHeight="5" orient="auto">'
            f'<path d="M0,0 L6,3 L0,6 z" fill="{C["ink"]}"/></marker></defs>{content}</svg>')


LEGEND = [
    (mini(gnd(32, 8)), "GND", "Mọi ký hiệu này nối chung với nhau. Trên breadboard là thanh (−)."),
    (mini(power(32, 40, "+3V3", "up")), "+3V3 / +5V", "Các điểm cùng tên là cùng một dây. +3V3 lấy từ chân 3V3; +5V lấy từ chân VIN."),
    (mini(wire((8, 22), (56, 22)) + wire((32, 22), (32, 40)) + dot(32, 22)), "Chấm tròn", "Chỗ các dây nối vào nhau."),
    (mini(stub(10, 22, 32, 22) + nc(32, 22)), "Dấu X đỏ", "Chân để trống, không nối gì."),
    (mini(wire((32, 0), (32, 14)) + cap(32, 14, True) + wire((32, 23), (32, 44))), "Tụ hóa C1, C3",
     "Phía dấu + là chân dài. Vạch trắng trên thân là chân (−), cắm vào GND."),
    (mini(wire((32, 0), (32, 14)) + cap(32, 14, True) + wire((32, 23), (32, 44))), "Tụ tantalum C4",
     "Cùng ký hiệu, nhưng trên thân tụ vạch lại là chân (+)."),
    (mini(wire((32, 0), (32, 12)) + led(32, 12, C["red"], True).replace("url(#ah)", "url(#ah2)") + wire((32, 29), (32, 44))),
     "LED", "Đầu tam giác (chân dài) nối về phía trở. Đầu vạch ngang (chân ngắn) nối GND."),
    (mini(wire((4, 30), (14, 30)) + switch_h(14, 50, 30) + wire((50, 30), (60, 30))), "Nút nhấn",
     "Dùng 2 chân chéo nhau của nút 4 chân."),
]
BOM = [
    ("U1", "ESP32 DevKit 30P (CP2102)", "Bo điều khiển"),
    ("U2", "INMP441", "Mic I2S, cổng I2S0"),
    ("U3", "MAX98357A", "Ampli I2S, cổng I2S1"),
    ("LS1", "Loa 4Ω 3W", "Nối OUT+ / OUT−"),
    ("SW1, SW2", "Nút nhấn 12×12", "Nút A (Việt→Anh), nút B (Anh→Việt)"),
    ("LED1, LED2", "LED 3mm xanh, đỏ", "WiFi / đang thu âm"),
    ("R1, R2", "330Ω", "Hạn dòng LED"),
    ("C1", "1000µF/16V, tụ hóa", "Sát ampli, bắt buộc"),
    ("C2, C5", "100nF (104), tụ gốm", "Lọc nhiễu cao tần"),
    ("C3", "470µF/10V, tụ hóa", "Sát chân VIN của ESP32"),
    ("C4", "10µF, tantalum", "Sát mic"),
    ("L1", "Cuộn cảm 10µH", "Lọc nguồn mic. Khi test có thể thay bằng dây nối"),
    ("J1", "Jack DC + adapter 9V", "Nguồn B, khi chạy thật"),
    ("U4", "Mạch hạ áp LM2596 (cần mua)", "Chỉnh ra 5.0V trước khi nối; không dùng cùng lúc với USB"),
]

legend_html = "".join(
    f'<li><span class="sym">{s}</span><span><strong>{esc(t)}</strong>{esc(d)}</span></li>' for s, t, d in LEGEND)
bom_html = "".join(f"<tr><td>{esc(a)}</td><td>{esc(b)}</td><td>{esc(c)}</td></tr>" for a, b, c in BOM)

PAGE = f"""<title>Sơ đồ robot phiên dịch</title>
<link rel="preconnect" href="https://fonts.googleapis.com">
<link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Be+Vietnam+Pro:wght@400;600;700&family=JetBrains+Mono:wght@400;700&display=swap">
<style>
/* Layout: một tờ bản vẽ kiểu Proteus đặt trên mặt bàn xám; chú giải và danh sách linh kiện bên dưới. */
:root {{
  --desk: #E3E5DD;
  --paper: #FFFFF4;
  --ink: #1A1A1A;
  --muted: #55584A;
  --maroon: #7A1F1F;
  --wire: #0B7A33;
  --rule: #C9CBB8;
  --font-ui: 'Be Vietnam Pro', system-ui, 'Segoe UI', sans-serif;
  --font-mono: 'JetBrains Mono', ui-monospace, Consolas, monospace;
  color-scheme: light;
}}
body {{ background: var(--desk); color: var(--ink); font-family: var(--font-ui); font-size: 15px; line-height: 1.55; }}
.wrap {{ max-width: 1540px; margin: 0 auto; padding-block: 28px 48px;
  padding-left: max(16px, env(safe-area-inset-left, 0px)); padding-right: max(16px, env(safe-area-inset-right, 0px));
  display: grid; gap: 28px; }}
header {{ display: grid; gap: 6px; max-width: 900px; }}
.eyebrow {{ margin: 0; font-family: var(--font-mono); font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--maroon); }}
h1 {{ margin: 0; font-size: clamp(24px, 3.2vw, 34px); line-height: 1.2; text-wrap: balance; }}
.lede {{ margin: 0; color: var(--muted); max-width: 70ch; }}
figure {{ margin: 0; display: grid; gap: 10px; min-width: 0; }}
.scroll {{ overflow-x: auto; background: var(--paper); border: 1px solid var(--rule); box-shadow: 0 1px 0 var(--rule), 0 10px 30px rgba(60,62,40,.12); }}
.scroll svg {{ display: block; width: 100%; min-width: 980px; height: auto; }}
figcaption {{ color: var(--muted); font-size: 13px; max-width: 90ch; }}
.cols {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr)); gap: 28px; align-items: start; }}
section {{ min-width: 0; display: grid; gap: 12px; }}
h2 {{ margin: 0; font-size: 18px; }}
.legend {{ list-style: none; margin: 0; padding: 0; display: grid; gap: 10px; }}
.legend li {{ display: grid; grid-template-columns: 72px 1fr; gap: 12px; align-items: center;
  background: var(--paper); border: 1px solid var(--rule); padding: 8px 12px 8px 4px; }}
.legend .sym {{ display: flex; justify-content: center; }}
.legend strong {{ display: block; font-size: 14px; }}
.legend li span:last-child {{ font-size: 14px; color: var(--muted); }}
.legend li span:last-child strong {{ color: var(--ink); }}
.tbl {{ overflow-x: auto; }}
table {{ width: 100%; border-collapse: collapse; background: var(--paper); border: 1px solid var(--rule); font-size: 14px; }}
th, td {{ text-align: left; padding: 8px 12px; border-bottom: 1px solid var(--rule); vertical-align: top; }}
th {{ font-family: var(--font-mono); font-size: 11px; letter-spacing: .06em; text-transform: uppercase; color: var(--muted); font-weight: 700; }}
td:first-child {{ font-family: var(--font-mono); font-weight: 700; color: var(--maroon); white-space: nowrap; }}
tr:last-child td {{ border-bottom: 0; }}
@page {{ size: A4 landscape; margin: 10mm; }}
@media print {{
  body {{ background: #fff; -webkit-print-color-adjust: exact; print-color-adjust: exact; }}
  .wrap {{ max-width: none; padding: 0; gap: 10px; }}
  header {{ gap: 2px; }}
  h1 {{ font-size: 22px; }}
  .lede, figcaption {{ display: none; }}
  .scroll {{ overflow: visible; box-shadow: none; }}
  .scroll svg {{ min-width: 0; width: auto; max-width: 100%; height: 158mm; margin: 0 auto; }}
  h2 {{ font-size: 15px; }}
  section {{ gap: 8px; }}
  .legend {{ gap: 6px; }}
  .legend li {{ padding: 3px 10px 3px 4px; }}
  .legend li span:last-child, table {{ font-size: 12px; }}
  th, td {{ padding: 5px 10px; }}
  .cols {{ break-before: page; grid-template-columns: 1fr 1fr; }}
  .legend li, tr {{ break-inside: avoid; }}
}}
</style>
<div class="wrap">
  <header>
    <p class="eyebrow">ESP32 30P · CP2102 · nguồn qua USB</p>
    <h1>Sơ đồ nguyên lý robot phiên dịch</h1>
    <p class="lede">Vẽ theo kiểu Proteus. Mic ở bên trái ESP32, ampli và loa ở bên phải, nguồn 5V đi dọc phía dưới.
    Đi dây theo nhãn in trên bo (D32, D33…), không theo vị trí chân.</p>
  </header>
  <figure>
    <div class="scroll">{svg('')}</div>
    <figcaption>Dây màu xanh lá là dây nối. Màn hình nhỏ thì kéo ngang khung bản vẽ để xem hết.
    Chân GND bên phải của ESP32 để trống vì đã nối chung với chân GND bên trái.
    Khi chạy thật có 2 cách cấp nguồn: cắm sạc 5V/2A vào cổng USB của ESP32, hoặc dùng adapter 9V qua mạch LM2596
    (khung nét đứt). Chỉ dùng một trong hai.</figcaption>
  </figure>
  <div class="cols">
    <section>
      <h2>Cách đọc ký hiệu</h2>
      <ul class="legend">{legend_html}</ul>
    </section>
    <section>
      <h2>Danh sách linh kiện</h2>
      <div class="tbl"><table>
        <thead><tr><th>Ký hiệu</th><th>Linh kiện</th><th>Ghi chú</th></tr></thead>
        <tbody>{bom_html}</tbody>
      </table></div>
    </section>
  </div>
</div>
"""
with open(OUT_HTML, "w", encoding="utf-8") as f:
    f.write(PAGE)
print("OK", OUT_HTML, OUT_SVG)
