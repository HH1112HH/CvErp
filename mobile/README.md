# CV ERP mobile (4.5 — sườn)

App Flutter cho **Android và iOS**, gọi [REST API v1](../README.md#rest-api-v1--openapi-41) của CV ERP.
Phạm vi sườn: đăng nhập, Tổng quan kho, Hộp duyệt chứng từ, Thông báo. Mọi luật nghiệp vụ (maker ≠ checker,
hạn mức duyệt, kỳ khóa sổ) do máy chủ kiểm tra; app chỉ hiển thị kết quả.

## Cấu trúc

```
lib/
  main.dart                     # khởi động, chuyển màn đăng nhập ↔ trang chính
  src/api/models.dart           # DTO API v1 (bất biến, parse an toàn)
  src/api/api_client.dart       # CvErpApi: bearer, tự refresh 1 lần khi 401/sắp hết hạn, ProblemDetails → ApiException
  src/storage/session_store.dart# Keychain/Keystore (flutter_secure_storage); không lưu mật khẩu
  src/session.dart              # SessionController (đăng nhập/khôi phục/đăng xuất/hết phiên)
  src/format.dart               # tiền/số lượng/ngày kiểu Việt Nam
  src/ui/                       # login, home (NavigationBar), dashboard, approvals, notifications
test/                           # 43 test unit + widget (MockClient, không cần máy chủ)
tool/test-ubuntu.sh             # chạy kiểm thử trên Ubuntu/WSL
```

## Kiểm thử trên Ubuntu

```bash
bash mobile/tool/test-ubuntu.sh        # flutter pub get + analyze + test
bash mobile/tool/test-ubuntu.sh --apk  # thêm APK debug (cần Android SDK + JDK 17)
```

Cần Flutter 3.38.x (`sudo snap install flutter --classic` hoặc clone nhánh `3.38.7`). Test unit/widget không phụ thuộc
nền tảng nên kiểm được logic dùng chung của cả Android và iOS.

## iOS

Apple chỉ cho build iOS bằng Xcode trên **macOS** — Ubuntu/Windows không build được. Workflow GitHub Actions
[`Mobile`](../.github/workflows/mobile.yml) chạy trên runner macOS (miễn phí cho repo công khai) mỗi khi `mobile/**` đổi:

| Job | Làm gì | Artifact |
|---|---|---|
| Test + Android APK (Ubuntu) | analyze, test, `flutter build apk --debug` | `cverp-android-debug-apk` |
| Build iOS (macOS) | test, `flutter build ios --simulator`, `flutter build ios --release --no-codesign` | `cverp-ios-simulator-app` |

- Bản `Runner.app` simulator chạy được trên iOS Simulator của một máy Mac (`xcrun simctl install booted Runner.app`).
- Cài lên iPhone thật cần ký bằng tài khoản Apple Developer (trả phí) → ngoài phạm vi D051.

## Chạy thử với máy chủ

1. Chạy CV ERP (Docker Compose 4.3 → cổng 5090, hoặc `tools\run-demo.ps1`), máy chủ phải nghe trên IP LAN, không chỉ `localhost`.
2. Địa chỉ máy chủ trong màn đăng nhập:
   - Android emulator: `http://10.0.2.2:5090` (mặc định)
   - iOS simulator: `http://localhost:5090`
   - Điện thoại thật: `http://<IP máy chủ trong LAN>:5090`
3. HTTP chỉ được phép ở bản debug/profile Android và tới địa chỉ LAN trên iOS (`NSAllowsLocalNetworking`); bản release cần HTTPS (Giai đoạn 5.4).

```bash
cd mobile && flutter run              # chọn thiết bị/emulator
```

> Windows: nếu Flutter SDK nằm ở thư mục có dấu cách (vd. `D:\mobile app\flutter`), `flutter test` lỗi khi build native asset
> (`'D:\mobile' is not recognized`). Tạo junction không dấu cách (`mklink /J D:\flutter-sdk "D:\mobile app\flutter"`) và dùng
> `D:\flutter-sdk\bin\flutter`.

## Chưa có (để sau)

Lập chứng từ từ điện thoại, quét mã vạch bằng camera, thông báo đẩy (FCM/APNs), chế độ offline, test `integration_test`
trên emulator/simulator, bản ký phát hành (Play Store/App Store).
