# Sơ đồ kết nối — Robot phiên dịch (ESP32 30P CP2102)

> Đi dây theo **nhãn in trên bo / đế** (D32, D33…), không theo vị trí chân. Trên đế ra chân, mỗi GPIO có
> 3 chân **G / V / S**: dây tín hiệu luôn cắm vào **S**. Chân **V** không dùng.
> **Rút USB trước khi cắm / rút dây.**

## 1. Toàn bộ chân dùng trên ESP32

Nhìn từ mặt trên, anten ở trên, cổng USB ở dưới. `●` = chân có dùng, `○` = để trống.

```
                          ┌───────────────────────┐
                          │       ESP32 30P       │
                          │     (anten ở trên)    │
                     EN ○─┤                       ├─○ D23
                     VP ○─┤                       ├─○ D22
                     VN ○─┤                       ├─○ TX0
                    D34 ○─┤                       ├─○ RX0
                    D35 ○─┤                       ├─● D21 ──── MAX98357A DIN
   Mic SCK ──────── D32 ●─┤                       ├─● D19 ──── MAX98357A LRC
   Mic SD  ──────── D33 ●─┤                       ├─● D18 ──── MAX98357A BCLK
   Mic WS  ──────── D25 ●─┤                       ├─○ D5
   Nút A   ──────── D26 ●─┤                       ├─● TX2 (GPIO17) ── 330Ω ── LED xanh
   Nút B   ──────── D27 ●─┤                       ├─● RX2 (GPIO16) ── 330Ω ── LED đỏ
                    D14 ○─┤                       ├─○ D4
                    D12 ○─┤                       ├─○ D2
                    D13 ○─┤                       ├─○ D15
   Thanh (−) GND ── GND ●─┤                       ├─● GND ── Thanh (−) GND
   Thanh (+) 5V ─── VIN ●─┤         [USB]         ├─● 3V3 ── Mic VDD (dây riêng)
                          └───────────────────────┘
```

## 2. Thanh nguồn trên breadboard

| Thanh | Nối từ | Những gì cắm vào |
|---|---|---|
| **(−) xanh = GND chung** | GND của ESP32 | Mic GND, mic L/R, ampli GND, 1 chân của mỗi nút, chân ngắn của 2 LED, chân (−) của tụ 1000µF |
| **(+) đỏ = 5V** | VIN của ESP32 | **Chỉ** ampli VIN và chân (+) của tụ 1000µF |
| *(không dùng thanh)* | 3V3 của ESP32 | **Một dây riêng** thẳng tới mic VDD |

⚠️ Thanh nguồn của breadboard 830 lỗ hay bị **đứt ở giữa** (đường kẻ màu bị ngắt): nếu linh kiện nằm ở
hai nửa, nối thêm 1 dây để nối liền hai nửa thanh.

## 2b. Tụ điện

| Tụ | Vị trí | Mức độ | Cực tính |
|---|---|---|---|
| **1000µF/16V** (tụ hóa) | Giữa thanh (+) 5V và thanh (−), **sát ampli** | **Bắt buộc** | Vạch = **âm (−)** → GND |
| **104 (100nF)** (tụ gốm) | Song song với tụ 1000µF, sát ampli | Nên có | Không phân cực |
| **470µF/10V** (tụ hóa) | Giữa thanh (+) 5V và thanh (−), **sát chân VIN của ESP32** | Nên có (chống sụt áp khi WiFi + loa chạy cùng lúc) | Vạch = **âm (−)** → GND |
| **10µF tantalum** | Giữa mic VDD và mic GND, **sát mic** | Nên có (bớt nhiễu mic) | Vạch = **DƯƠNG (+)** → VDD ⚠️ ngược tụ hóa |
| **104 (100nF)** (tụ gốm) | Song song với tụ tantalum, sát mic | Nên có | Không phân cực |
| Cuộn **10µH** | Nối tiếp trên dây 3V3 → mic VDD | Để đợt hàn mạch | Không phân cực |

**Đường 5V (ampli + ESP32):**
```
 Thanh (+) 5V ══════╤═════════════════════════╤══════════╤═══════════
                    │                         │          │
   ESP32 VIN ───────┤                         │          ├───── Ampli VIN
                 (+)│                      (+)│          │
              470µF/10V                1000µF/16V       104
             (vạch −)│                (vạch −)│          │
 Thanh (−) GND ═════╧═════════════════════════╧══════════╧═══════════
              sát ESP32                     sát ampli ───┘
```

**Đường 3V3 (mic):**
```
 ESP32 3V3 ─────────────────┬──────────┬─────── Mic VDD
                         (+)│ (vạch +) │
                     tantalum 10µF    104
                         (−)│          │
 GND ───────────────────────┴──────────┴─────── Mic GND
                               sát mic
```

Mẹo cắm: thanh (+) và thanh (−) của breadboard nằm cạnh nhau, nên tụ 1000µF, 470µF và tụ 104 cắm
**vắt thẳng giữa hai thanh**, ngay cạnh vị trí ampli / ESP32. Tụ của mic cắm vào **đúng hàng lỗ** của chân
VDD và GND mic.

⚠️ Tụ hóa hay tantalum cắm ngược có thể **phồng / nổ**. Kiểm tra cực tính trước khi cắm USB.

## 3. Từng module

### Mic INMP441 (I2S0)
```
INMP441                  ESP32
  VDD ─────────────────  3V3      ⚠️ tối đa 3.6V, KHÔNG nối VIN / 5V
  GND ─────────────────  GND
  L/R ─────────────────  GND      (mic xuất ở kênh trái)
  SCK ─────────────────  D32
  WS  ─────────────────  D25
  SD  ─────────────────  D33
```

### Ampli MAX98357A + loa (I2S1)
```
MAX98357A                ESP32
  VIN ───────┬─────────  VIN (≈5V từ USB)
             │
          (+)│
          ═══╪═══  tụ 1000µF/16V, cắm sát ampli
          (−)│     (chân có VẠCH = âm)
             │
  GND ───────┴─────────  GND
  BCLK ────────────────  D18
  LRC  ────────────────  D19
  DIN  ────────────────  D21
  GAIN     (để trống → 9 dB)
  SD       (để trống → tự bật)
  [+]  ────────────────  Loa dây đỏ
  [−]  ────────────────  Loa dây đen
```

### 2 nút nhấn (pull-up nội, không cần trở)
```
D26 ──── [ Nút A: Việt→Anh ] ──── GND
D27 ──── [ Nút B: Anh→Việt ] ──── GND
         (dùng 2 chân CHÉO nhau của nút 4 chân)
```

### 2 LED báo trạng thái
```
D16 (RX2) ──[330Ω]──►(+ chân dài) LED ĐỎ  (− chân ngắn)──── GND    = đang thu âm
D17 (TX2) ──[330Ω]──►(+ chân dài) LED XANH(− chân ngắn)──── GND    = WiFi / đang phát
```

## 4. Bảng tổng hợp dây

| # | Từ | Tới | Ghi chú |
|---|---|---|---|
| 1 | ESP32 GND | Thanh (−) | GND chung |
| 2 | ESP32 VIN | Thanh (+) | 5V, chỉ cho ampli |
| 3 | ESP32 3V3 | Mic VDD | Dây riêng |
| 4 | Thanh (−) | Mic GND | |
| 5 | Thanh (−) | Mic L/R | |
| 6 | D32 | Mic SCK | |
| 7 | D25 | Mic WS | |
| 8 | D33 | Mic SD | |
| 9 | Thanh (+) | Ampli VIN | + tụ 1000µF (+) |
| 10 | Thanh (−) | Ampli GND | + tụ 1000µF (−) |
| 11 | D18 | Ampli BCLK | |
| 12 | D19 | Ampli LRC | |
| 13 | D21 | Ampli DIN | |
| 14 | Ampli +/− | Loa | 2 dây |
| 15 | D26 | Nút A | Chân chéo còn lại → thanh (−) |
| 16 | D27 | Nút B | Chân chéo còn lại → thanh (−) |
| 17 | D16 | Trở 330Ω → LED đỏ (+) | LED (−) → thanh (−) |
| 18 | D17 | Trở 330Ω → LED xanh (+) | LED (−) → thanh (−) |

## 5. Kiểm tra trước khi cắm USB

1. Không có dây nào nối **3V3 với VIN/5V**, hoặc **5V/3V3 với GND**: đo thông mạch khi chưa cắm USB, phải **không kêu**.
2. Mic VDD chỉ nối với **3V3**.
3. Tụ 1000µF: chân có vạch vào **GND**.
4. Cắm USB, đo VIN–GND ≈ 4.5–5V và 3V3–GND ≈ 3.3V.

## 6. Khi chạy thật (không cắm USB) — để đợt hàn mạch

Adapter 9V → mạch buck chỉnh ra **5.0V** (LM2596 / MP1584) → thanh (+) 5V (ampli VIN + ESP32 VIN).
Không cấp nguồn ngoài vào VIN khi đang cắm USB.
