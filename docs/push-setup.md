# Bật thông báo đẩy (Firebase)

Làm một lần. Cần tài khoản Google (Firebase) và tài khoản Apple Developer trả phí (Push capability không chạy với Personal Team miễn phí).

## 1. Tạo project Firebase
1. Vào https://console.firebase.google.com → **Add project** (tắt Google Analytics cũng được).
2. **Add app → iOS**: Bundle ID đúng như trong Xcode (mặc định `com.hairmod.translator`).
3. Tải `GoogleService-Info.plist`. File này không đưa lên git: chép tay sang Mac vào `app/ios/Runner/` trước khi build; thiếu file thì Xcode báo "Build input file cannot be found".
4. `GoogleService-Info.plist` và `firebase.json` (mục 3) phải lấy từ cùng một project Firebase.

## 2. Khoá APNs của Apple
1. https://developer.apple.com/account → **Certificates, IDs & Profiles → Keys → +**, đặt tên, tích **Apple Push Notifications service (APNs)** → tải file `.p8` (chỉ tải được 1 lần), ghi lại **Key ID** và **Team ID**.
2. Firebase → ⚙ **Project settings → Cloud Messaging → Apple app configuration → APNs Authentication Key → Upload**: chọn file `.p8`, nhập Key ID và Team ID.

## 3. Khoá cho server trên VPS
1. Firebase → ⚙ **Project settings → Service accounts → Generate new private key** → tải file JSON.
2. Chép vào VPS thành `C:\robot\server\secrets\firebase.json` (không gửi qua chat).
3. VPS kéo repo GitHub public, nên phải đẩy code lên GitHub trước (xem `vps-deploy.md` mục 1). Đóng cửa sổ Services, rồi PowerShell (Run as administrator) trên VPS: `cd C:\robot; git pull --ff-only` rồi `powershell -ExecutionPolicy Bypass -File C:\robot\server\tools\vps\install-service.ps1`.
4. Kiểm tra `Get-Service RobotServer` phải là Running. Nếu Stopped: xem Event Viewer → Windows Logs → Application, sửa hoặc xoá `firebase.json`, rồi chạy lại `install-service.ps1`.

## 4. Build app lên iPhone
1. Mac cần Flutter ≥ 3.44 (`flutter upgrade`) và Xcode mới. Lần build đầu tải Firebase iOS SDK nên chậm. `cd app && flutter pub get`, `open ios/Runner.xcworkspace`.
2. Runner → **Signing & Capabilities**: chọn Team; kiểm tra có **Push Notifications** và **Background Modes → Remote notifications** (đã cấu hình sẵn, nếu thiếu thì bấm **+ Capability** thêm vào).
3. `flutter run --release` lên iPhone thật (máy ảo không nhận thông báo đẩy).
4. Mở app → **Cho phép** thông báo. Nói thử một câu với robot → iPhone hiện thông báo. Tắt "Thông báo từng câu" ở tab Điều khiển nếu chỉ muốn báo rớt kết nối.
5. Kiểm tra nhanh: Firebase Console → Messaging → chiến dịch/tin thử mới gửi tới topic `robot-01-ketnoi` phải hiện trên iPhone.
