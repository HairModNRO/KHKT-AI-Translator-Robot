# Ứng dụng iPhone cho robot phiên dịch

App Flutter đi kèm robot: theo dõi robot, xem lại hội thoại, điều khiển và cài WiFi cho robot.

## Màn hình

| Màn | Làm gì |
|---|---|
| Kết nối | Nhập địa chỉ máy chủ và khoá app (lưu trong Keychain). Nút "Cài WiFi qua Bluetooth" |
| Trực tiếp | Trạng thái robot, hội thoại hiện ngay khi robot dịch xong, tự nối lại khi rớt mạng |
| Lịch sử | Tìm kiếm, tải thêm câu cũ, bấm để nghe lại giọng đọc |
| Điều khiển | Âm lượng, chiều dịch, gõ câu cho robot đọc, bật/tắt thông báo từng câu, cài WiFi cho robot |
| Cài WiFi cho robot | Tìm `Robot-01` qua Bluetooth, chọn mạng, nhập mật khẩu, robot thử kết nối rồi lưu |

## Thông báo đẩy

Máy chủ gửi qua Firebase Cloud Messaging tới hai kênh: `robot-01-cau` (mỗi câu dịch) và `robot-01-ketnoi`
(robot mất kết nối quá 20 giây, kết nối lại). Máy chủ bật Firebase khi có file `server/secrets/firebase.json`.

## Chạy trên iPhone

Cần Mac có Xcode và Flutter 3.44 trở lên, iPhone thật (máy ảo không có Bluetooth và không nhận thông báo đẩy).

```bash
cd app
flutter pub get
cp <đường dẫn>/GoogleService-Info.plist ios/Runner/
open ios/Runner.xcworkspace
flutter run --release
```

Trong Xcode chọn Team ở Runner → Signing & Capabilities. File `GoogleService-Info.plist` lấy từ Firebase Console,
không đưa lên git.

## Kiểm thử

```bash
flutter analyze
flutter test
```
