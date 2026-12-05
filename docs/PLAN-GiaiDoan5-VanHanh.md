# Giai đoạn 5 — Kiểm thử tải, kiểm thử toàn diện và sẵn sàng vận hành

> **Trạng thái:** kế hoạch (06/12/2026, D060). Chưa triển khai.
> **Mục tiêu:** trả lời bằng số đo câu hỏi "ứng dụng dùng thật được chưa" cho một nhà máy một chi nhánh (khoảng 30–50 người dùng
> đồng thời, vài trăm chứng từ/ngày), và đóng các lỗ hổng vận hành trước khi thí điểm.
> **Ràng buộc (D051):** chỉ dùng công cụ miễn phí/mã nguồn mở, chạy local (máy dev hoặc một máy chủ LAN); không dịch vụ trả phí.

## 0. Nguyên tắc

- **Đo trên môi trường giống thật:** build Release, `ASPNETCORE_ENVIRONMENT=Production`, SQL Server Express/Developer trên máy riêng
  hoặc Docker Compose (4.3), không bật Swagger, không debugger. Máy chạy công cụ tải tách khỏi máy chủ ứng dụng nếu có thể.
- **Dữ liệu đủ lớn:** không đo trên seed demo 20 mã hàng. Dùng bộ sinh dữ liệu khối lượng (mục 2) trên database riêng `CvErp_Load`,
  không đụng `CvErp` demo và `CvErp_Test`.
- **Mỗi kịch bản có ngưỡng đạt/không đạt** ghi trong script; kết quả (p50/p95/p99, throughput, tỷ lệ lỗi, CPU/RAM/SQL) lưu thành
  báo cáo trong `docs/perf/` để so sánh giữa các lần đo. Không tối ưu khi chưa có số đo.

## 1. Công cụ (miễn phí)

| Nhu cầu | Công cụ | Ghi chú |
|---|---|---|
| Kiểm thử tải HTTP (API + trang web) | **k6** (Grafana, AGPL, một file chạy) | Script JavaScript trong `tests/load/`; ngưỡng (`thresholds`) làm tiêu chí đạt/trượt |
| Quan sát máy chủ | `dotnet-counters`, Performance Monitor / `docker stats` | CPU, GC, thread pool, số kết nối |
| Quan sát SQL Server | Query Store, `sys.dm_exec_query_stats`, `sys.dm_os_wait_stats`, Extended Events | Truy vấn chậm, chờ khóa, deadlock |
| E2E giao diện | **Playwright** (mã nguồn mở) | Luồng chính trên Chrome/Edge/Firefox/WebKit, headless trong CI |
| Bảo mật động | **OWASP ZAP** baseline/API scan | Quét `/` và `/openapi/v1.json` |
| Phụ thuộc có lỗ hổng | `dotnet list package --vulnerable` (đã có trong CI, D058) + `flutter pub outdated` cho app mobile | |
| Khả năng tiếp cận | axe-core / Lighthouse | Trang chính và trang form |
| Mobile | `flutter test`, `integration_test`; iOS build + simulator trên runner macOS miễn phí của GitHub Actions (repo công khai) | Ubuntu/Windows không build được iOS |

Không dùng NBomber bản thương mại, LoadRunner, BlazeMeter hay dịch vụ tải đám mây trả phí.

## 2. Dữ liệu khối lượng (5.1)

- Lệnh `tools/seed-volume.ps1` (hoặc cờ seeder `--volume`) sinh trên `CvErp_Load`: **2.000 mã hàng**, 10 kho, 5 năm lịch sử,
  khoảng **1 triệu dòng sổ cái kho**, 50.000 chứng từ kho, 20.000 đơn bán/hóa đơn, 5.000 lệnh sản xuất, 3.000 đơn mua,
  200 người dùng phân đủ vai trò. Hạt giống ngẫu nhiên cố định để lặp lại được.
- Kiểm tra trên khối dữ liệu này: 17 view báo cáo, tồn kho/thẻ kho, ABC-XYZ/ROP, dự báo SARIMA, xuất CSV, hộp duyệt API.
- Ước lượng giới hạn SQL Server Express (10 GB/database, ~1,4 GB buffer pool, 4 lõi): tốc độ tăng dung lượng/năm và thời điểm
  phải lên bản cao hơn hoặc lưu trữ dữ liệu cũ.

## 3. Các kiểu kiểm thử tải (5.2)

Người dùng ảo (VU) mô phỏng theo vai trò: 60 % xem (tồn kho, danh sách, dashboard, thẻ kho), 25 % lập/sửa chứng từ,
10 % duyệt/ghi sổ, 5 % báo cáo nặng (view, CSV). API đăng nhập bằng bearer, trang web bằng cookie + antiforgery.

| Kiểu | Cấu hình | Ngưỡng đạt (đề xuất) | Mục đích |
|---|---|---|---|
| **Smoke** | 1–2 VU, 1 phút | 0 lỗi | Script và môi trường đúng; chạy trong CI mỗi lần push |
| **Load (tải thường)** | tăng dần lên 50 VU, giữ 15 phút | p95 đọc < 500 ms, p95 ghi < 1 s, lỗi < 0,5 % | Năng lực ở mức dùng hằng ngày |
| **Stress** | tăng 50 → 300 VU từng nấc | Tìm điểm gãy; quá tải phải trả lỗi có kiểm soát (429/503), không hỏng dữ liệu | Trần năng lực và cách suy giảm |
| **Spike** | 5 → 200 VU trong 10 s, giữ 2 phút, hạ | Hồi về p95 bình thường trong < 1 phút sau đỉnh | Đầu ca, cuối tháng chốt sổ |
| **Soak (bền)** | 30 VU trong 4–8 giờ | Bộ nhớ ổn định, không rò kết nối SQL, p95 không trôi | Rò rỉ bộ nhớ, job nền, log phình |
| **Đồng thời nghiệp vụ** | Nhiều VU cùng duyệt/ghi sổ một chứng từ, cùng xuất một lô, cùng cấp số chứng từ, cùng kiểm kê một kho | Đúng một bên thành công; tồn không âm; số chứng từ không trùng/hụt; không deadlock kéo dài | Khóa dòng, RowVersion, MERGE HOLDLOCK cấp số |
| **Khối lượng báo cáo** | Báo cáo nặng + CSV 5.000 dòng khi đang có tải ghi | p95 báo cáo < 3 s, không chặn giao dịch ghi | Tách đọc/ghi, chỉ mục |
| **Đăng nhập & rate limit** | Dò mật khẩu qua `/api/v1/auth/token`, 100 lần/phút | 429 sau 10 lần/phút/IP; khóa tài khoản sau 5 lần sai | Chống dò mật khẩu dưới tải |
| **Mobile/API** | 200 thiết bị giả lập gọi dashboard + hộp duyệt mỗi 30 s | p95 < 300 ms; dashboard không quét toàn bộ sổ cái mỗi lần | Chuẩn bị cho app 4.5 |

Kết quả mỗi lần đo: bảng chỉ số + 3 truy vấn chậm nhất (Query Store) + đề xuất sửa (chỉ mục, cache dashboard, phân trang).

## 4. Các kiểu kiểm thử khác (5.3)

- **E2E giao diện (Playwright):** đăng nhập 6 vai trò, nhập → duyệt → ghi sổ, lệnh sản xuất đầy đủ, bán hàng → hóa đơn, kiểm kê,
  đơn mua nhận nhiều lần, trang offline PWA; Chrome + Firefox + WebKit.
- **Bảo mật:** OWASP ZAP baseline + API scan theo OpenAPI; IDOR (đổi id chứng từ giữa vai trò), CSRF trên form web, header bảo mật
  (CSP, HSTS khi có HTTPS), cookie `Secure/HttpOnly/SameSite`, upload tệp, SQL của trợ lý dữ liệu.
- **Khôi phục sau sự cố:** dừng SQL giữa lúc ghi sổ (giao dịch rollback sạch), khởi động lại web khi job nền đang gửi HĐĐT,
  đầy đĩa log, mất mạng giữa ứng dụng và SQL.
- **Sao lưu / khôi phục:** backup full hằng ngày + log mỗi 15 phút (bản Express không có Agent → Task Scheduler + `sqlcmd`),
  diễn tập khôi phục sang máy khác, RPO ≤ 15 phút, RTO ≤ 1 giờ; sao lưu cả khóa Data Protection và thư mục đính kèm.
- **Nâng cấp:** chạy migration từ bản trước lên bản mới trên bản sao dữ liệu khối lượng; đo thời gian khóa bảng.
- **Tương thích:** Chrome/Edge/Firefox mới nhất, màn hình 1366 px và di động, cài PWA; app mobile Android 8+ và iOS 15+.
- **Khả năng tiếp cận:** axe-core không còn lỗi mức "serious" trên các trang chính.
- **Mobile:** unit/widget test (`flutter test`) trên Ubuntu/Windows; `integration_test` trên Android emulator và iOS simulator (runner macOS);
  mất mạng, token hết hạn giữa chừng, duyệt chứng từ đã bị người khác duyệt (409/422).
- **UAT:** 3–5 người dùng thật (thủ kho, sản xuất, kinh doanh, quản lý) theo kịch bản một tuần trên bản sao dữ liệu.

## 5. Sẵn sàng vận hành (5.4)

- Tắt seed dữ liệu demo ở Production; **tạo admin đầu tiên** bằng lệnh cài đặt (mật khẩu nhập lúc cài), bỏ nút điền tài khoản demo.
- HTTPS (chứng chỉ nội bộ hoặc Let's Encrypt nếu có tên miền), HSTS, tắt Swagger, chuỗi kết nối và khóa trong biến môi trường.
- Health check `/health` (web + SQL), log có cấu trúc ra file xoay vòng, cảnh báo khi lỗi 5xx tăng hoặc job nền dừng.
- Cache ngắn hạn cho dashboard/hộp duyệt nếu số đo mục 3 cho thấy cần.
- Runbook: cài đặt, nâng cấp, sao lưu/khôi phục, đổi mật khẩu, xử lý sự cố; tài liệu người dùng theo vai trò.

## 6. Thứ tự làm và Definition of Done

1. 5.1 Bộ sinh dữ liệu khối lượng + đo nền (baseline) các trang/API chính.
2. 5.2 Script k6 (smoke chạy trong CI; load/stress/spike/soak/đồng thời chạy tay, có báo cáo).
3. 5.3 Playwright E2E + ZAP + diễn tập sao lưu/khôi phục + test mobile.
4. 5.4 Hardening Production + runbook.
5. Thí điểm một kho trong 2 tuần.

**DoD Giai đoạn 5:** đạt ngưỡng tải thường ở 50 VU trên dữ liệu khối lượng; biết điểm gãy và cách suy giảm; soak 8 giờ không rò
bộ nhớ; kiểm thử đồng thời không sai số liệu; ZAP không còn cảnh báo High; diễn tập khôi phục đạt RPO/RTO; E2E xanh trong CI;
README có mục "Hiệu năng đã đo" với số liệu thật và giới hạn khuyến nghị (số người dùng, dung lượng).
