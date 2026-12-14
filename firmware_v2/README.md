# Firmware v2 – Robot phiên dịch (ESP32-S3)

- Thư viện dùng chung: `libraries/robotv2` (âm thanh, mạng, nút, màn hình, pin, cài WiFi BLE).
- Firmware chính: `robot_v2/` (cần `secrets.h`, `connected_vi.h` chép từ `robot/tests/T5_record_playback`; `secrets.h`
  không đưa vào git).
- Bài test: `tests/T0_board … T7_thu_phat`. Cách thử và kết quả: `TEST_LOG.md`.

## Build bằng arduino-cli (cách dùng cho bản thi)

```powershell
Set-Location C:\Users\ACER\Desktop\HAIRMOD_DETAI\robot\firmware_v2
. .\tools\rv.ps1; $port = "COMx"
Build-Sketch robot_v2 "$root\robot_v2"; Flash-Sketch robot_v2 "$root\robot_v2"; Read-Serial 30
```

`tools/rv.ps1` thêm cờ `-DWEBSOCKETS_TCP_TIMEOUT=2000`; build bằng Arduino IDE thì không có cờ này, robot có thể đứng
tới 5 giây mỗi lần thử nối server khi mạng chặn. Bản build nằm ở `.build\robot_v2`, log ở `.build\robot_v2.log`.

## Build bằng Arduino IDE

1. Chép thư mục `libraries/robotv2` vào `Documents/Arduino/libraries/`.
2. Cài thư viện WebSockets, ArduinoJson, LovyanGFX; core esp32 3.3.13 (không dùng 4.x).
3. Board "ESP32S3 Dev Module": Flash 16MB, PSRAM "OPI PSRAM", Partition "16M Flash (3MB APP/9.9MB FATFS)",
   USB CDC On Boot "Disabled".
4. Cắm cổng USB-C ghi UART/COM.

## Thao tác

- Giữ nút để nói, thả ra để dịch (tối đa 30 giây).
- Chạm 1 lần: nhắc "Giữ nút để nói".
- Chỉ dùng mic cài áo K35 (không lắp INMP441; `HAS_BUILTIN_MIC = false` trong `robot_v2.ino`). Chạm nhanh 2 lần chỉ báo
  "Chỉ có mic cài áo". Sạc đầy bộ phát và bộ thu K35 trước khi thi.
- Chạm nhanh 5 lần: cài WiFi qua Bluetooth (app iPhone).
- Bật máy mà 30 giây chưa vào được WiFi (tới chỗ thi, WiFi lạ): robot tự vào "Cài WiFi" 5 phút, hết giờ thì khởi động
  lại. Cài WiFi mới bằng app iPhone, hoặc bật lại WiFi cũ rồi chờ robot khởi động lại.
- Server VPS không trả lời: sau ~10 giây robot tự thử app iPhone (chỉ khi robot đang vào hotspot của iPhone đó).

## Số liệu (mặc định, chờ thử trên bo)

- Màn hình: **đã chốt ST7789, đảo màu 1, RGB** (mặc định `RV_LCD_*` trong `libraries/robotv2/src/rv_display.h`), SPI 20 MHz.
- Mic cài áo: `K35_GAIN` trong `rv_audio.h`, khe trái/phải (`audioSetMicSlot`) (chốt sau T6).
- Âm lượng khi thi: chỉnh trong app (chốt sau T4 và N2).
