# Chạy server trên VPS (Windows Service)

VPS `15.235.204.230`, cổng `14445` (nhà cung cấp chỉ mở 80, 22, 14445; cổng 80 là Apache XAMPP).
Repo clone ở `C:\robot` (đường dẫn không có dấu cách). Khoá ở `C:\robot\server\secrets\`
(`robot-key.txt`, `app.txt`, `openrouter.txt`, `gemini.txt`, và `firebase.json` tuỳ chọn cho thông báo đẩy) — tự chép, không gửi qua chat.
Robot phải trỏ `15.235.204.230:14445` (SERVER_HOST/cổng trong `secrets.h` của firmware).

## 1. Đưa code lên GitHub (trên laptop)

VPS kéo bản public. Sau khi gộp code: `python -X utf8 docs/superpowers/publish/make_public.py HEAD "<mô tả>"`,
rồi push `.tmp/public` như các lần trước.

## 2. Tạo khoá app (PowerShell trên VPS)

```powershell
$b = New-Object byte[] 12
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
$k = [Convert]::ToBase64String($b).Replace('+', '-').Replace('/', '_')
Set-Content -Path C:\robot\server\secrets\app.txt -Value $k -Encoding ascii -NoNewline
$k
```

Ghi khoá (16 ký tự) sang iPhone bằng tay, nhập ở màn hình "Kết nối robot" của app.

## 3. Cài service lần đầu (PowerShell "Run as administrator")

1. Đóng cửa sổ đang chạy `dotnet run` (nếu không, cổng 14445 bị chiếm) và đóng cửa sổ Services trước khi chạy.
2. `cd C:\robot; git pull --ff-only`
3. `powershell -ExecutionPolicy Bypass -File C:\robot\server\tools\vps\install-service.ps1`

Kết quả cuối: `Running  RobotServer  Robot phien dich server`.

Script kiểm tra đủ 4 file khoá, kiểm tra `robot-key.txt` và `app.txt` không rỗng, publish TRƯỚC vào thư mục tạm `bin\publish-new`, rồi mới dừng service và đổi tên thành `C:\robot\server\bin\publish` (để `../../secrets` trỏ đúng
`C:\robot\server\secrets`), tạo service tự chạy khi VPS khởi động với
`--Urls=http://0.0.0.0:14445 --OpenRouter:Enabled=true --Gemini:Enabled=true --History:Enabled=true` (+ `--Firebase:Enabled=true` nếu có `secrets\firebase.json`),
khoá robot đọc từ `secrets\robot-key.txt` khi server khởi động (không nằm trong dòng lệnh service),
tự khởi động lại khi lỗi (5 s, 5 s, 30 s) và mở Windows Firewall TCP 14445.
Khi chạy dạng service mà `secrets\robot-key.txt` thiếu hoặc rỗng, server từ chối khởi động (không dùng khoá mặc định).

Nếu có `secrets\firebase.json`, service được cài thêm `--Firebase:Enabled=true`. Sau lần đầu chép `firebase.json` vào VPS, chạy lại `install-service.ps1` (update.ps1 giữ nguyên dòng lệnh cũ).

## 4. Kiểm tra (từ laptop)

```powershell
curl.exe http://15.235.204.230:14445/health
curl.exe -H "X-App-Key: <khoá app>" http://15.235.204.230:14445/api/robots/robot-01
curl.exe -s -o NUL -w "%{http_code}" http://15.235.204.230:14445/api/robots/robot-01
```

Mong đợi: `{"ok":true}`, JSON có `"online"`, rồi `401`.

## 5. Cập nhật

`powershell -ExecutionPolicy Bypass -File C:\robot\server\tools\vps\update.ps1` (git pull, publish vào thư mục tạm, dừng service, đổi thư mục, chạy lại).
Đổi `robot-key.txt` / `app.txt` / `openrouter.txt` / `gemini.txt` / `firebase.json` → `Restart-Service RobotServer`.

## 6. Xem log

Service chỉ ghi cảnh báo vào Event Viewer (Windows Logs → Application). Cần log đầy đủ:

```powershell
Stop-Service RobotServer
cd C:\robot\server\bin\publish
.\TranslatorProxy.exe --Urls=http://0.0.0.0:14445 --OpenRouter:Enabled=true --Gemini:Enabled=true --History:Enabled=true --Firebase:Enabled=true
```

Bỏ `--Firebase:Enabled=true` nếu không có `firebase.json`. Ctrl+C rồi `Start-Service RobotServer`.

## 7. Gỡ

`Stop-Service RobotServer; sc.exe delete RobotServer` (đóng cửa sổ Services trước, nếu không service chỉ bị "marked for deletion").

## Đánh đổi đã biết

- HTTP thường: khoá app và nội dung hội thoại đi không mã hoá qua mạng di động. HTTPS khi có tên miền.
- Khoá robot đọc từ `secrets\robot-key.txt` (file, không nằm trong dòng lệnh service); file này, nếu có, ghi đè khoá `robot-01` trong appsettings/config.
- Âm lượng/hướng dịch lưu trong RAM: khởi động lại service → về mặc định (100, auto).
