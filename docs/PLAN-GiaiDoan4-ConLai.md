# Kế hoạch các hạng mục còn lại của Giai đoạn 4 (4.1, 4.3, 4.4, 4.5)

> **Trạng thái:** rà soát 06/12/2026 (D057). 4.1 xong; 4.3 xong (D058); 4.4 đã khảo sát, giữ local (D059); 4.5 mở lại — sườn Flutter (D060).
> Phạm vi giữ theo D051: chạy local, một chi nhánh, không song ngữ, không dùng dịch vụ trả phí.

## 1. Kết quả rà soát nhanh

| Hạng mục | Kết luận | Lý do chính |
|---|---|---|
| 4.1 REST API + OpenAPI | **Làm ngay** | Service đã gom đủ luật (maker-checker, hạn mức, kỳ ghi sổ, khóa kiểm kê); API chỉ là lớp vào mới. Nền cho 4.5. |
| 4.3 Docker Compose | **Làm, tùy chọn** | Image SQL Server Developer/Express miễn phí. Rủi ro: container SQL cần ~2 GB RAM, máy dev đang thiếu bộ nhớ → không bắt buộc để chạy demo. |
| 4.4 Cloud | **Chỉ khảo sát, không triển khai nếu có điều kiện trả phí** | Kiểm tra điều khoản gói miễn phí tại thời điểm làm; cần thẻ/tài khoản trả phí hay giới hạn hết hạn → giữ local. |
| 4.5 Mobile MAUI | ~~Cắt — người dùng chốt 06/12~~ → **mở lại 06/12 (D060): sườn Flutter Android + iOS trong `mobile/`** | Web đã cài được dạng PWA; MAUI cần thêm workload Android/iOS và một codebase UI thứ hai. |

## 2. 4.1 REST API — thiết kế

### 2.1 Nguyên tắc
- **Không viết lại nghiệp vụ.** Mọi thao tác thay đổi dữ liệu gọi đúng service mà web đang dùng (`WorkflowService`, `InventoryService`, `PurchaseOrderService`, `StocktakeService`), nên maker ≠ checker, hạn mức duyệt, kỳ ghi sổ, khóa kiểm kê và audit giống hệt giao diện web.
- **Vai trò giống web:** mỗi endpoint mang cùng `[Authorize(Roles = ...)]` như action MVC tương ứng.
- **DTO riêng** (record), không trả entity EF: tránh vòng tham chiếu, không lộ cột nội bộ, không overposting.

### 2.2 Xác thực
- **Bearer token của ASP.NET Core Identity** (`AddBearerToken`, có sẵn trong framework): không phải tự quản khóa ký JWT; token được mã hóa bằng Data Protection. Access token 60 phút, refresh token 7 ngày.
- `POST /api/v1/auth/token` (tên đăng nhập + mật khẩu): kiểm tra `IsActive`, khóa tài khoản sau nhiều lần sai (cùng cấu hình Identity), rate limit theo IP. `POST /api/v1/auth/refresh`: kiểm tra security stamp và `IsActive` trước khi cấp lại. `GET /api/v1/auth/me`.
- **API chỉ nhận bearer, không nhận cookie** → không có rủi ro CSRF qua cookie đăng nhập web; trang web vẫn dùng cookie như cũ.
- Mỗi request API kiểm tra lại `IsActive` (tắt tài khoản thì token cũ hết tác dụng ngay, không chờ hết hạn).

### 2.3 Lỗi và phân trang
- Lỗi trả **ProblemDetails** (RFC 9457): 400 dữ liệu sai, 401 chưa xác thực, 403 sai vai trò, 404 không thấy, **422** vi phạm luật nghiệp vụ (`BusinessRuleException`, giữ nguyên thông điệp tiếng Việt), 409 xung đột ghi đồng thời. Filter lỗi của MVC (redirect về trang trước) bỏ qua controller API.
- Danh sách trả `{ items, page, pageSize, totalCount }`, `pageSize` tối đa 100.

### 2.4 Endpoint v1 (phạm vi)
- **Danh mục (đọc):** vật tư, kho, khách hàng, nhà cung cấp.
- **Tồn kho (đọc):** tồn theo vật tư × kho.
- **Chứng từ kho:** danh sách/chi tiết; trình, duyệt, ghi sổ, hủy.
- **Hộp duyệt:** `GET /api/v1/approvals` — chứng từ đang chờ duyệt mà người gọi có vai trò duyệt (phiếu kho, phiếu cấp phát, lệnh sản xuất, đơn mua, phiếu kiểm kê); duyệt qua endpoint của từng loại.
- **Đơn mua:** danh sách/chi tiết (tiến độ nhận); trình, duyệt, hủy.
- **Kiểm kê, cấp phát vật tư, lệnh sản xuất:** duyệt.
- **Dashboard:** KPI tồn kho (dùng `ReportingService`).
- **Thông báo:** danh sách, đánh dấu đã đọc.
- **Ngoài phạm vi v1 (ghi giới hạn):** tạo/sửa chứng từ qua API (logic tạo phiếu kho đang nằm trong controller MVC — cần tách service trước), bán hàng/hóa đơn, nhập Excel, in ấn.

### 2.5 OpenAPI
- `Microsoft.AspNetCore.OpenApi` sinh `/openapi/v1.json` (chỉ route `/api/`), Swagger UI tại `/swagger`, có khai báo bearer. Bật theo cấu hình `Api:EnableSwagger` (mặc định bật ở Development).

### 2.6 Definition of Done 4.1
- Test C#: lấy token/refresh, sai mật khẩu, tài khoản bị tắt, 401 không token, **cookie web không gọi được API**, 403 sai vai trò, maker ≠ checker qua API, ProblemDetails 422/404, phân trang, hộp duyệt theo vai trò, OpenAPI có đủ đường dẫn và bearer.
- README (mục API + ví dụ curl), ROADMAP, vault D057.

## 3. 4.3 Docker Compose (sau 4.1)
- `docker-compose.yml`: `db` (image SQL Server miễn phí, mật khẩu SA từ `.env` không commit, volume dữ liệu) + `web` (build từ Dockerfile nhiều tầng, chạy migration/seed khi khởi động) + bước tạo 17 view.
- Data Protection keys để trên volume (token API và cookie không mất khi container khởi động lại).
- Không thay thế cách chạy local hiện tại (`tools/run-demo.ps1`).

## 4. 4.4 Cloud — kết quả khảo sát (06/12/2026, D059)

Tiêu chí (D051): **miễn phí hoàn toàn**, không cần thẻ thanh toán, không có cách vô tình phát sinh phí, chạy được .NET 10 + SQL Server. Dữ liệu demo nhỏ (~10 MB dữ liệu, file 72 MB).

| Phương án | Miễn phí gì | Vướng | Kết luận |
|---|---|---|---|
| Azure App Service **F1** + Azure SQL Database **free offer** | F1: $0, 60 phút CPU/ngày, 1 GB RAM, ngủ khi rảnh, dừng khi hết quota. SQL: 100.000 vCore-giây + 32 GB/tháng/DB, trọn đời subscription, tự tạm dừng khi hết hạn mức | **Bắt buộc thẻ tín dụng/ghi nợ** khi đăng ký; nếu chọn "tiếp tục dùng" khi hết hạn mức thì tính phí; job nền (cảnh báo tồn, gửi HĐĐT) giữ kết nối nên DB khó tự dừng → hết 100.000 vCore-giây (~28 giờ/tháng) sớm | **Không dùng** (cần thẻ, có rủi ro phí) |
| Oracle Cloud Always Free | 2 VM AMD 1 GB RAM; Ampere A1 Arm (hạn mức đã bị giảm năm 2026) | Cần thẻ khi đăng ký; SQL Server for Linux cần ≥ 2 GB RAM và chỉ có bản x64 (VM AMD quá nhỏ, Arm không chạy được) | **Không dùng** |
| **MonsterASP.NET Free** | 1 website (.NET 10 hỗ trợ), 256 MB RAM, 5 GB đĩa, 1 DB SQL Server 1 GB, **không cần thẻ** | Subdomain `*.runasp.net`, HTTPS phải xin qua ticket, giới hạn lưu lượng, "không bảo đảm", trung tâm dữ liệu EU, lưu trữ dịch vụ nếu 6 tháng không dùng; 256 MB RAM sát với ứng dụng (seed lịch sử 24 tháng lúc khởi động) | **Ứng viên duy nhất** cho bản demo công khai — cần chủ dự án tự tạo tài khoản; chưa triển khai |
| MyASP.NET / SharkASP.NET | Dùng thử 60 ngày | Hết hạn → không phải miễn phí lâu dài | Không dùng |

**Quyết định:** giữ local (D051). Nếu muốn demo công khai: MonsterASP.NET Free với chế độ None hoặc Mock, tắt job nền không cần thiết, seed một lần rồi tắt `Database:MigrateOnStartup`, đổi mật khẩu tài khoản demo trước khi công khai. Nguồn khảo sát ghi trong vault D059.

## 5. 4.5 Mobile
- **Đã chốt (06/12): không làm MAUI.** PWA hiện có + API 4.1 đủ cho xem dashboard và duyệt chứng từ.
