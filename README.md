# KHKT AI Translator Robot

**Source Project Robot phiên dịch rảnh tay 2 chiều Anh - Việt của Nguyễn Hữu Hải - 12A3 - THPT A Duy Tiên**

## Giới thiệu

Robot nghe người nói tiếng Việt hoặc tiếng Anh, tự nhận ra ngôn ngữ, dịch sang tiếng còn lại và đọc to bản dịch qua
loa. Người dùng chỉ cần giữ nút khi nói và thả ra khi nói xong, không cần chọn chiều dịch hay cầm điện thoại.

Hệ thống gồm ba phần:

- **Robot (ESP32)**: thu âm bằng micro I2S, nén âm thanh, gửi lên máy chủ qua WiFi (WebSocket) và phát bản dịch ra loa.
  WiFi và địa chỉ máy chủ cài được từ điện thoại qua Bluetooth, không cần nạp lại code.
- **Máy chủ trung gian (C# .NET 10)**: chạy trên VPS Windows dạng service. Nhận âm thanh, nhận dạng giọng nói, dịch,
  tổng hợp giọng đọc rồi gửi âm thanh về robot. Máy chủ nhớ ngữ cảnh 20 câu gần nhất, lưu lịch sử hội thoại, gửi thông
  báo đẩy qua Firebase và có chế độ chạy khi mất Internet.
- **Ứng dụng iPhone (Flutter)**: xem robot và hội thoại trực tiếp, nghe lại lịch sử, chỉnh âm lượng và chiều dịch,
  gõ câu cho robot đọc, nhận thông báo, cài WiFi cho robot qua Bluetooth.

```
Micro INMP441 ─I2S─> ESP32 ──WiFi/WebSocket──> Máy chủ C# (VPS) ──> OpenRouter / Gemini (nghe + dịch + đọc)
Loa <─ MAX98357A <─I2S─ ESP32 <──────────────── âm thanh bản dịch   ├─> Firebase Cloud Messaging ──> iPhone
                         ^                                           └─> Sidecar offline (Whisper, NLLB, Piper)
                         └──── Bluetooth (cài WiFi) ──── App iPhone ──HTTP/WebSocket──> Máy chủ C#
```

### Phần cứng

| Linh kiện | Vai trò | Chân ESP32 |
|---|---|---|
| ESP32 DevKit V1 (30 chân, CP2102) | Vi điều khiển, WiFi | |
| Micro INMP441 | Thu âm I2S 16 kHz | SCK 32, WS 25, SD 33 |
| Ampli MAX98357A + loa 4 Ω 3 W | Phát âm thanh I2S | BCLK 18, LRC 19, DIN 21 |
| 2 nút nhấn | Giữ để nói | GPIO 26, 27 |
| LED đỏ / xanh | Đang thu / sẵn sàng, đang dịch | GPIO 16, 17 |

Sơ đồ đấu nối chi tiết: `docs/so-do-ket-noi.md`, sơ đồ nguyên lý: `docs/so-do-nguyen-ly.pdf`.

### Đèn báo

- Xanh sáng: sẵn sàng hoặc đang phát bản dịch. Xanh nháy: đang dịch.
- Đỏ sáng: đang thu âm.
- Cả hai nháy: mất kết nối với máy chủ.
- Đỏ và xanh nháy luân phiên: đang ở chế độ cài WiFi qua Bluetooth (giữ nút nói 3 giây lúc cắm điện để vào).

## Chức năng từng module

### Firmware ESP32 (`tests/`)

| Thư mục | Chức năng |
|---|---|
| `T0_board` | Kiểm tra bo mạch, in thông tin chip |
| `T1_led_button` | Kiểm tra nút nhấn và đèn LED |
| `T3_mic` | Kiểm tra micro INMP441, đo mức âm |
| `T4_speaker` | Kiểm tra ampli và loa bằng âm sin |
| `T5_loop_3s` | Thu 3 giây rồi phát lại để thử micro và loa cùng lúc |
| `T5_record_playback` | **Firmware chính của robot**: kết nối WiFi và máy chủ, giữ nút để thu âm, nén IMA ADPCM, gửi lên máy chủ, nhận và phát bản dịch qua bộ đệm loa (tự chọn theo RAM còn trống), điều khiển đèn, mã `boot` mỗi lần khởi động; đọc WiFi và địa chỉ máy chủ đã lưu trong bộ nhớ |
| `T5_record_playback/ble_setup.cpp` | Chế độ cài WiFi qua Bluetooth: giữ nút nói 3 giây lúc cắm điện hoặc 30 giây không vào được WiFi; robot phát tên `Robot-01`, quét WiFi xung quanh, nhận cấu hình từ app, thử kết nối rồi lưu |
| `T5_record_playback/robot_config.h` | Đọc, kiểm tra và lưu cấu hình WiFi + máy chủ (JSON, bộ nhớ NVS) |
| `T7_test_cau_hinh` | Sketch tự kiểm tra phần cấu hình, chạy trên bo và in PASS/FAIL |

### Máy chủ C# (`server/src/TranslatorProxy/`)

| Module | Chức năng |
|---|---|
| `Program.cs` | Khởi tạo máy chủ, đọc cấu hình, chọn nhà cung cấp dịch vụ (Gemini / Azure / Google / Offline) |
| `Robots/` | Quản lý kết nối WebSocket của từng robot (`RobotSession`), xác thực khoá robot, trạng thái, âm lượng, chiều dịch, gửi âm thanh về đúng nhịp |
| `Protocol/` | Định dạng tin nhắn giữa robot và máy chủ (`hello`, `start`, `end`, `config`, `tts_start`, `tts_end`…) |
| `Audio/` | Xử lý âm thanh: PCM, WAV, nén/giải nén IMA ADPCM, đổi tần số lấy mẫu, kéo giãn tốc độ đọc, lọc nhiễu, chuẩn hoá âm lượng cho loa, lưu file âm thanh để phân tích |
| `Pipeline/SpeechPreprocessor.cs` | Làm sạch âm thanh micro: sửa đoạn bị xén, lọc tần thấp, phát hiện im lặng, cắt khoảng lặng, chuẩn hoá âm lượng |
| `Pipeline/TranslationPipeline.cs` | Chuỗi xử lý một câu: làm sạch → nhận dạng → dịch → đọc |
| `Pipeline/OpenRouter/` | Gọi Gemini qua OpenRouter (nhà cung cấp chính): nghe + dịch trong một lần gọi, đọc giọng, tự gửi lại khi mạng chậm |
| `Pipeline/Fallback.cs` | Tự chuyển sang nhà cung cấp dự phòng (Gemini trực tiếp) khi nhà cung cấp chính lỗi |
| `Pipeline/Gemini/` | Gọi Gemini trực tiếp: một lần gọi vừa chép lời vừa dịch (trả JSON), và tổng hợp giọng đọc |
| `Pipeline/Azure/`, `Pipeline/Google/` | Các nhà cung cấp thay thế (Azure Speech, Google Cloud) |
| `Pipeline/Offline/` | Chế độ mất mạng: tra kho câu có sẵn, gọi sidecar offline, tự chuyển giữa online và offline |
| `History/` | Ngữ cảnh 20 câu gần nhất cho mỗi robot, lưu lịch sử vào SQLite, cache giọng đọc, học các cặp câu đã dịch |
| `Dashboard/` | API cho ứng dụng điện thoại: xác thực khoá app (`X-App-Key`), sự kiện trực tiếp qua `/ws/app`, lịch sử hội thoại và nghe lại giọng đọc, đổi âm lượng / chiều dịch, gửi câu cho robot đọc |
| `Notify/` | Thông báo đẩy qua Firebase Cloud Messaging: mỗi câu dịch, robot mất kết nối quá 20 giây và kết nối lại |

### Ứng dụng iPhone (`app/`, Flutter)

| File | Chức năng |
|---|---|
| `lib/api/` | Kết nối máy chủ: địa chỉ, khoá app, gọi API, đọc dữ liệu trả về |
| `lib/storage/connection_store.dart` | Lưu địa chỉ máy chủ và khoá app an toàn trong Keychain |
| `lib/live/live_events.dart` | Nhận sự kiện trực tiếp qua WebSocket, tự nối lại khi rớt mạng |
| `lib/screens/connect_screen.dart` | Màn hình kết nối: nhập địa chỉ máy chủ và khoá app |
| `lib/screens/live_screen.dart` | Trạng thái robot và hội thoại hiện ngay khi robot dịch |
| `lib/screens/history_screen.dart`, `lib/audio/history_player.dart` | Lịch sử hội thoại: tìm kiếm, tải thêm, bấm để nghe lại |
| `lib/screens/control_screen.dart` | Điều khiển robot: âm lượng, chiều dịch, gõ câu cho robot đọc, bật/tắt thông báo từng câu |
| `lib/push/` | Nhận thông báo đẩy: xin quyền, đăng ký kênh thông báo của robot |
| `lib/ble/`, `lib/screens/wifi_setup_screen.dart` | Cài WiFi cho robot qua Bluetooth: tìm `Robot-01`, chọn mạng, gửi mật khẩu (mã hoá), xem kết quả |

### Sidecar offline (`server/offline/`, Python)

| File | Chức năng |
|---|---|
| `sidecar.py` | Dịch vụ HTTP nội bộ cổng 8100: `/stt`, `/translate`, `/tts` |
| `engines.py` | Nạp mô hình: Whisper (nhận dạng), NLLB-200 (dịch), Piper (đọc tiếng Việt và tiếng Anh) |
| `phrasebook.py`, `schema.sql` | Chuẩn hoá câu và cấu trúc kho câu SQLite |
| `build_phrasebook.py` | Dựng kho 250.000 cặp câu Việt–Anh từ Tatoeba, OpenSubtitles và bộ câu tự soạn (`phrases_custom/`) |
| `setup_models.py` | Tải và chuyển đổi mô hình về máy |

### Công cụ (`server/tools/`)

- `FakeRobot`: giả lập robot gửi file WAV lên máy chủ để thử mà không cần phần cứng.
- `make_connected_clip.py`: tạo câu "Đã kết nối thành công" nạp sẵn vào firmware.
- `vps/install-service.ps1`, `vps/update.ps1`: cài và cập nhật máy chủ thành Windows Service trên VPS, tự quay về bản cũ nếu bản mới lỗi.

## Cách chạy

### 1. Máy chủ

Cần .NET SDK 10. Tạo trong `server/secrets/` các file chứa API key (mỗi file 1 dòng): `openrouter.txt` (OpenRouter)
và `gemini.txt` (Gemini, dùng làm dự phòng), rồi:

```
cd server
dotnet run --project src/TranslatorProxy --no-launch-profile -- --OpenRouter:Enabled=true --Gemini:Enabled=true --History:Enabled=true
```

Máy chủ nghe ở cổng 8000. Chạy trên VPS Windows (dạng service, khởi động cùng máy): xem `docs/vps-deploy.md`.
Đặt `SERVER_HOST` / `SERVER_PORT` trong `secrets.h` của robot là IP và cổng của VPS.

Chạy kiểm thử: `dotnet test tests/TranslatorProxy.Tests`.

### 2. Firmware

Chép `tests/T5_record_playback/secrets.h.example` thành `secrets.h`, điền tên WiFi, mật khẩu, IP máy chủ và khoá
robot (đây là giá trị mặc định; WiFi và máy chủ đổi được sau bằng app qua Bluetooth). Mở `T5_record_playback.ino`
bằng Arduino IDE: board ESP32 Dev Module, **Partition Scheme: Huge APP (3MB No OTA)**, thư viện WebSockets của
Links2004 và ArduinoJson 7, rồi nạp vào bo.

### 3. Ứng dụng iPhone

Cần Mac có Xcode và Flutter 3.44 trở lên. Chép `GoogleService-Info.plist` của project Firebase vào `app/ios/Runner/`
(xem `docs/push-setup.md`), rồi chạy `cd app && flutter run`, chọn Team ký ứng dụng trong Xcode. Mở app, nhập địa chỉ
máy chủ (ví dụ `http://<IP>:<cổng>`) và khoá app trong `server/secrets/app.txt`.

### 4. Chế độ offline (tuỳ chọn)

Xem `server/offline/README.md`, sau đó chạy máy chủ thêm `--Offline:Enabled=true`.
