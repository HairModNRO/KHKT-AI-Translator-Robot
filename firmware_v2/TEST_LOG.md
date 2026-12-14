# Nhật ký thử firmware v2

## Cách chạy

Cần: `uv` (đọc Serial), MinGW `g++` (tự kiểm trên PC).

```powershell
Set-Location C:\Users\ACER\Desktop\HAIRMOD_DETAI\robot\firmware_v2
. .\tools\rv.ps1
Show-Ports; $port = "COM5"      # thay bằng cổng USB-C ghi UART/COM
Build-Sketch T0 "$root\tests\T0_board"; Flash-Sketch T0 "$root\tests\T0_board"; Read-Serial 6
Read-Serial 600 .build\buoc2.log  # đọc 600 giây, lưu kèm giờ vào file
.\tools\hosttest\run.ps1         # tự kiểm nút + pin trên PC
```

Mỗi dòng Serial có số giây ở đầu. Làm T0 → T7 trước (chốt màn hình, loa, mic), rồi mới tới nghiệm thu robot_v2.
`CHO THU` = cần bo/người thật, chưa chạy.

## Kết quả

| Ngày | Bài | Kết quả | Ghi chú |
|---|---|---|---|
| 2026-12-11 | Môi trường build | DAT | arduino-cli 1.6.0; core esp32:esp32 3.3.13; WebSockets 2.7.2, ArduinoJson 7.4.3, LovyanGFX 1.3.1; FQBN khớp 4 tuỳ chọn. WiFi.h lấy đúng thư viện của core, không dùng `WiFi-master` |
| 2026-12-12 | Tự kiểm trên PC (`tools\hosttest\run.ps1`) | DAT | nút chạm 15/15 ca (có kiểm thời điểm), % pin 18/18 mốc + tăng dần; chạy cả x87 lẫn `-msse2 -mfpmath=sse` |
| 2026-12-12 | Biên dịch T0–T7 (`tools\rv.ps1`) | DAT | flash/RAM: T0 281577/22220 · T1 653115/30672 · T2 667755/31480 · T3 381415/29120 · T4 426139/68588 · T5 422939/37116 · T6 423031/37116 · T7 711579/39572 |
| 2026-12-12 | Biên dịch biến thể màn hình | DAT | `T1_il0` (`-DRV_LCD_ILI9341=1 -DRV_LCD_INVERT=0`) 653151 · `T1_bgr` (`-DRV_LCD_BGR=1`) 653115 |
| 2026-12-12 | Biên dịch robot_v2 (sau sửa review Phase 2) | DAT | 1726079 / 62080 byte, chế độ chỉ K35 (có FONT_VN_18/34, CONNECTED_PCM, touchTask — kiểm bằng nm); T2 667903 / 31480; T7 711727 / 39580; host test DAT |
| 2026-12-12 | Rà `rv_net.cpp` so với v1 (Task 9 Step 1) | DAT | khớp v1: `/ws/robot?id=`, `X-Robot-Key`, nhịp tim 15000/5000/2, thử lại 2 s, đổi VPS ↔ iPhone 10 s, iPhone ở gateway:14445, các trường `hello`; khác v1 chỉ ở chỗ đã ghi trong plan |
| 2026-12-12 | T0_board | DAT | COM6 (chip USB của bo là FT232R, không phải CH343); ESP32-S3 rev 2, 2 nhân, flash 16 MB, PSRAM 8 MB, ghi/đọc 1 MB đúng |
| 2026-12-12 | T1_lcd | DAT | **chip ST7789, đảo màu 1, RGB** (mặc định, không phải sửa). Bản ILI9341 bị lật gương + tráo đỏ/xanh. SPI 20 MHz do dây nối dài. Ghi chú cũ: | 5 dải đúng màu, chữ đủ dấu; sai thì thử `T1_il0` / `T1_bgr` / tổ hợp khác, chốt `RV_LCD_*` trong `rv_display.h`; xem các màn trạng thái theo dòng `man …` trên Serial |
| 2026-12-12 | T2_touch | DAT | tự kiểm trên bo 16/16; thử tay: giữ để nói ĐẠT, chạm 5 lần → WifiSetup ĐẠT. Nhịp chạm thật của người dùng 0,35–0,72 s → nới ngưỡng chạm/giữ 300→600 ms, khoảng cách 400→600 ms. Ghi chú cũ: | `T2 tu kiem DAT` + thử tay giữ / chạm 1 / 2 / 5 lần (kể cả qua vỏ) |
| 2026-12-13 | T3_pin | BO QUA | J12 đã tháo (nối ngược + lắp pin theo dấu nối tiếp → chảy dây pin). Robot không hiện % pin. Ghi chú cũ: | `T3 tu kiem DAT`; điện áp lệch ≤ 0,05 V so với đồng hồ ở B+ (lệch hơn thì sửa `DIVIDER`) |
| 2026-12-13 | T4_loa | DAT | **chạy bằng pin: rõ, đẹp; chỉ cắm USB: rè** (bo ESP không đưa USB ra chân 5V, đo 2.1 V) → loa/PCM1808 luôn cần bật pin. Bài T4 giờ nhận âm lượng qua Serial (số 0–100, '?' hỏi). Ghi chú cũ: đổi bài thành chạm nút để đọc 'Đã kết nối' ở 30/60/100%. Lần đầu nhiễu hoàn toàn: **đường đồng LRC (J1_7 → J8 lỗ 1) bị đứt**, nối dây → nghe rõ, chạy bằng điện USB. Ghi chú cũ: | 440 Hz rõ (app đo tần số ±3 Hz), SD ~3,3 V khi kêu / ~0 V khi im; ghi âm lượng sạch cao nhất |
| — | T5_mic_may | BO QUA | không lắp INMP441 (user chốt 2026-12-12 chỉ dùng K35) |
| — | T6_mic_k35 | CHO THU | **mic duy nhất – làm sớm nhất sau T4**; chọn kênh có tiếng + hệ số → chốt `K35_GAIN` (đang 8.0) và khe trong `rv_audio.cpp` nếu là khe phải |
| — | T7_thu_phat | CHO THU | chạm nhanh 2 lần chọn "Mic cài áo" trước; ghi ≈ giữ − 0,3 s; nghe lại rõ; dòng `T7 song cong … DAT` |
| — | robot_v2 N1–N10 (mục dưới) | CHO THU | ghi kết quả từng bước vào bảng này: ngày, ĐẠT/LỖI, số câu đúng, âm lượng |

## Nghiệm thu robot_v2

Nạp: `Build-Sketch robot_v2 "$root\robot_v2"; Flash-Sketch robot_v2 "$root\robot_v2"`. Mỗi bước đọc Serial bằng
`Read-Serial <giây> .build\N<số>.log`, rồi lọc: `Select-String "\[MIC\]|\[WS\]|\[LOA\]|\[LOI|=====" .build\N2.log`.
Log không bao giờ in mật khẩu WiFi hay `ROBOT_KEY`.

**N1 – Bật máy** (`Read-Serial 40`). ĐẠT khi trong 15 giây có đủ `[WIFI] da noi, IP …`, `[WS] da noi VPS`,
`[CONFIG] am luong N%`, rồi nghe "Đã kết nối"; màn hình Khởi động → Vào WiFi… → Kết nối lại… → Đang nói → Sẵn sàng.
Hỏng thì xem: có `[WS] VPS tu choi: … HTTP 401` (hoặc 403) → sai `ROBOT_KEY`; chỉ lặp `[WS] dang noi …` và
`[WS] 10 s chua noi duoc VPS` → sai host/cổng hoặc mạng chặn.

**N2 – 10 câu qua mic cài áo K35** (sạc đầy bộ phát + bộ thu, bộ thu cắm jack) (`Read-Serial 600`). Chuẩn bị 10 câu (5 Việt → Anh, 5 Anh → Việt), người khác nghe loa chấm.
ĐẠT khi ≥ 9/10 câu dịch đúng; loa không rè; mỗi câu màn hình Đang nghe (thanh mức chạy) → Đang dịch (ba chấm) → Đang
nói → Sẵn sàng; mỗi câu có `[MIC] da gui … ms (mic cai ao) | dinh -30…-10 dBFS | tran 0 | rot 0`, `[STATE] translating`,
`[LOA] phat xong`; không có `[LOA] hut tieng`, `[LOA] 3 giay khong co du lieu`, `[LOI SERVER]`. Ghi âm lượng từ dòng
`[CONFIG] am luong N%`.

**N3 – Chỉ mic K35**. Bật máy → Serial `[MIC] mic cai ao`, dòng dưới "Mic cài áo". Chạm nhanh 2 lần → thông báo "Chỉ có mic
cài áo", mic không đổi. Tắt bộ phát K35 rồi giữ nút nói → "Không nghe rõ, nói lại" (không treo); bật lại bộ phát → dịch được.

**N4 – Mất server**. Trên VPS: `Stop-Service RobotServer`. ĐẠT khi: `[WS] mat ket noi`, màn "Kết nối lại…", dòng phụ
VPS ↔ iPhone đổi mỗi ~10 giây (`[WS] 10 s chua noi duoc …`); `Start-Service RobotServer` → trong ≤ 30 giây tự nối,
nghe "Đã kết nối" (`[CONFIG] am luong 100%` lại là bình thường – server khởi động lại thì âm lượng về 100).
Nhánh iPhone chỉ chạy khi robot đang vào WiFi hotspot của chính iPhone đó (robot tìm app ở gateway): bật app chế độ
offline → `[WS] da noi iPhone`, dịch được 1 câu.

**N5 – Mất mạng giữa chừng** (3 lần, mỗi lần `Stop-Service` rồi `Start-Service`):
(a) đang giữ nút nói → `[MIC] dung: mat ket noi`; (b) lúc "Đang dịch"; (c) lúc loa đang đọc → loa đọc nốt phần đã
nhận rồi im, tối đa 3 giây sau `[LOA] 3 giay khong co du lieu, dung phat`. ĐẠT khi cả 3 lần robot không kẹt, nối
lại xong nói được câu mới ngay.

**N6 – Ca chạm đặc biệt**. ĐẠT khi đúng hết:
- Giữ nút lúc robot đang đọc → thông báo "Chưa sẵn sàng, chờ chút", Serial `[MIC] chua nhan (luc cham: … loa 1 …)`, không có `[MIC] bat dau`.
- Giữ nút, im lặng 3 giây, thả → "Không nghe rõ, nói lại" (`[LOI SERVER] … no_speech`).
- Giữ nút nói liên tục quá 30 giây → tự dừng ở ~30 giây (`[MIC] da gui ~29700 ms` hoặc `[MIC] dung: server tu ket
  thuc cau`), câu vẫn được dịch, không khởi động lại.
- Chạm nhanh 2 lần lúc robot đang đọc → "Chỉ có mic cài áo", loa không rít, không treo.
- Chạm 1 lần → "Giữ nút để nói".
- Rút nguồn server rồi chạm nhanh 5 lần lúc "Kết nối lại…" → vào "Cài WiFi" (không bị hiểu thành đổi mic).

**N7 – Cài WiFi BLE** (`Read-Serial 300`). Chạm nhanh 5 lần → `[WIFI] vao cai WiFi: cham 5 lan`, màn "Cài WiFi",
thanh trên `Robot-xx`, Serial `[BLE] dang phat ten Robot-xx`. Trên iPhone mở app, chọn robot; iPhone hiện hộp thoại
ghép đôi → bấm Ghép đôi. ĐẠT khi có `[BLE] dien thoai da noi` → `[BLE] quet duoc N mang` → `[BLE] trang thai testing` →
`[BLE] trang thai ok`, robot khởi động lại và N1 đạt với WiFi mới. Nối được mà không có `quet duoc` → vào Cài đặt › Bluetooth trên
iPhone, "Quên thiết bị này" rồi thử lại. Thử thêm sai mật khẩu → "WiFi lỗi, thử lại", robot ở lại màn Cài WiFi.

**N8 – Bật khi chưa có WiFi** (tắt router/hotspot). ĐẠT khi sau 30 giây `[WIFI] vao cai WiFi: 30 s chua noi duoc WiFi`,
màn "Cài WiFi"; không cài gì thì sau 5 phút `[BLE] het 5 phut, khoi dong lai`.

**N9 – Pin**. Chạy bằng pin, để Sẵn sàng, loa im, ≥ 30 giây sau khi bật; đọc dòng `[RAM] … | pin X V Y%` (mỗi 60 giây)
và đo B+ bằng đồng hồ. Làm 2 lần: ngay sau sạc đầy và khi pin 3,7–3,9 V. Bảng V → %: 3,30→0 · 3,50→5 · 3,60→10 ·
3,65→20 · 3,70→30 · 3,75→40 · 3,80→50 · 3,90→65 · 4,00→80 · 4,10→90 · 4,20→100. ĐẠT khi % trên màn hình lệch ≤ 10 so
với % tra bảng từ số đồng hồ; dưới 3,50 V dòng dưới đổi qua lại "Pin yếu – cần sạc".

**N10 – Chạy 30 phút** (`Read-Serial 1900 .build\N10.log`, nói mỗi 1–2 phút). ĐẠT khi
`Select-String "=====" .build\N10.log` ra đúng 1 dòng (hoặc 0 nếu bo không tự reset khi mở cổng); dòng `[RAM]` đầu và
cuối: `thap nhat` chênh < 10000 byte; không có `[LOA] hut tieng`.

Sau T1/T4/T6/N2: điền số thật vào mục "Số liệu" của `README.md`.
