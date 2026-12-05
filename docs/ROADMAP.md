# Lộ trình phát triển — CvErp

Tài liệu này liệt kê các hạng mục phát triển tiếp theo của CvErp sau bản demo hiện tại. Thứ tự ưu tiên dựa trên hai tiêu chí: **giá trị nghiệp vụ** và **khả năng tạo bằng chứng kỹ thuật** (test, CI, số liệu, ảnh demo).

## Nguyên tắc

1. Mỗi hạng mục phải hoàn chỉnh một luồng end-to-end, không làm nửa vời.
2. Chuỗi giá trị hiện có **DB → SQL view → Power BI** phải luôn chạy được sau mỗi thay đổi.
3. Ưu tiên việc trả lời được câu hỏi của nhà tuyển dụng: *hệ thống có đúng nghiệp vụ, có kiểm thử, có khai thác được dữ liệu không?*

## Giai đoạn 1 — Củng cố nền (1–2 tuần)

- [x] Đồng bộ README với seed sợi hiện tại.
- [x] Integration tests: ghi sổ kho, chặn xuất vượt tồn, điều chuyển, luồng lệnh sản xuất, chặn hoàn thành hai lần, hủy chứng từ, BOM snapshot, phân quyền.
- [x] CI GitHub Actions: build + test + chạy 17 view + validate PBIP.
- [x] Script chạy demo một lệnh (SQL + migrate + seed + view + app).
- [x] Script backup/reset database demo.

**Hoàn thành khi:** clone repo mới chạy được trong 5 phút, badge CI xanh, test tự động chạy lại được.

## Giai đoạn 2 — Nghiệp vụ sâu (1–2 tháng)

> **Thứ tự thực hiện (chốt 02/12): 2.7 → 2.5 → 2.6 → 2.8 → 2.9.** Toàn bộ Giai đoạn 2, **3.0 — dữ liệu lịch sử 24 tháng**, **3.1 — dự báo SARIMA**, **3.2 — ABC-XYZ & reorder point/EOQ**, **3.3 — SPC chất lượng theo lô**, **3.4 — OEE thiết bị** và **khung 3.5 — trợ lý hỏi dữ liệu** (chưa nạp API LLM) đã hoàn thành. Đợt bổ sung trước thử nghiệm: **3.6 — đơn mua hàng** và **3.7 — kiểm kê theo lô** (kế hoạch tại [`PLAN-MuaHang-KiemKe.md`](PLAN-MuaHang-KiemKe.md), đã hoàn thành).

- [x] 2.1 Cảnh báo tồn kho tự động: `IHostedService` quét định kỳ, cảnh báo theo tổng tồn toàn hệ thống, lưu thông báo in-app + chuông đọc lại; đồng bộ quy tắc với `vw_InventoryOnHand`.
- [x] 2.2 Barcode/QR vật tư: dùng `Item.Code` làm payload `CVERP:ITEM:<Code>`, in nhãn QR A4, quét bằng súng USB hoặc camera để thêm dòng trong phiếu nhập/xuất/điều chuyển và cấp phát.
- [x] 2.3 Nhập liệu Excel hàng loạt: nhập danh mục vật tư (tùy chọn cập nhật mã đã có) và tạo phiếu nhập Nháp từ file `.xlsx`; kiểm tra toàn bộ dòng, báo lỗi theo số dòng Excel.
- [x] 2.4 Giá vốn bình quân di động theo kho thay cho đơn giá chuẩn khi xuất kho/điều chuyển/cấp phát; `StandardCost` còn là giá tham chiếu/BOM.
- [x] **2.7 (làm trước) Tách bắt buộc người tạo và người duyệt; phê duyệt theo hạn mức giá trị:** kiểm tra người duyệt khác cả người trình lẫn người tạo, hạn mức theo vai trò tính trên giá trị server định giá theo giá vốn bình quân (ghi sổ chặn nếu giá trị định giá lại vượt hạn mức người đã duyệt — D043) (bảng `ApprovalLimits`, Admin = 0 = không giới hạn), bọc Submit/Approve trong transaction và chống double-click bằng RowVersion; trang quản trị hạn mức tại `/Users/ApprovalLimits`.
- [x] **2.5 Quản lý lô/serial và hạn sử dụng:** `Item.IsLotTracked`, bảng `ItemLots`, `LotId` trên dòng chứng từ và sổ cái; xuất gợi ý FEFO; lô quá hạn **cảnh báo nhưng vẫn cho xuất**; **giá vốn giữ bình quân theo kho** (D028) — lô chỉ phục vụ truy xuất nguồn gốc và hạn dùng; thêm view `vw_LotExpiry`, cột lô trong Excel, 14 test mới (tổng 62). **Rà soát sau (D034):** thành phẩm cũng quản lý lô — mỗi lệnh hoàn thành sinh 1 lô thành phẩm mang số lệnh; chỉ tạo lô đầu ra khi thành phẩm bật quản lý lô; chống race tạo lô trùng; phiếu xuất dầu seed gán lô quá hạn để ghi sổ được; +6 test (tổng 77).
- [x] **2.6 Giá thành đầy đủ:** NVL + nhân công + khấu hao + chi phí sản xuất chung; bảng `ProductionCosts`/`ProductionCostRates`, ghi nhận chi phí trên trang lệnh, chốt tổng giá thành và đơn giá khi hoàn thành; view `vw_ProductionCost`; 9 test mới (tổng 71).
- [x] **2.8 Khung chứng từ in ký & lưu trữ đối chiếu:** hồ sơ công ty theo khoảng hiệu lực (`CompanyProfiles`) + phòng ban/chức danh theo thời gian (`Departments`, `UserDepartments`); thư viện mẫu in 7 section JSON (`DocumentTemplates`) sửa/clone/đặt mặc định; in A4 theo mẫu, có watermark nháp/đã hủy và nhiều liên; phiếu xuất kho kiêm vận chuyển nội bộ 03XKNB0/002 với 5 khối chữ ký + ô đóng dấu; đính kèm scan PDF/JPG/PNG ≤ 10 MB ngoài `wwwroot`, cảnh báo khi duyệt thiếu scan nhưng vẫn cho duyệt (D031); trang `/Archive` lọc loại/năm/trạng thái/có-scan/từ khóa + CSV; view `vw_DocumentArchive`; 14 test mới (tổng 91); ảnh demo 37–44.
- [x] **2.9 Bán hàng & hóa đơn:** 5 bảng mới (`Customers`, `SalesOrders`/`SalesOrderLines`, `Invoices`/`InvoiceLines`); vai trò `Sales`; đơn bán `Nháp → Đã xác nhận (sinh phiếu xuất Nháp FEFO) → Đã xuất hóa đơn`; chặn phát hành hóa đơn khi phiếu xuất chưa ghi sổ; số hóa đơn 7 chữ số liên tục theo series + năm trong transaction, không dùng lại số đã hủy; hủy hóa đơn giữ số và phát hành hóa đơn thay thế (`ReplacesInvoiceId`); snapshot bên mua/bên bán/hàng hóa tại thời điểm phát hành; in A4 mẫu 01GTKT0/001 / 02GTTT0/001 đủ thuế suất, tiền bằng chữ theo NĐ 123/2020; archive bổ sung đơn bán + hóa đơn; view `vw_SalesRevenue`; 13 test mới (tổng 104); ảnh demo 45–52; D036. E-invoice qua nhà cung cấp để Giai đoạn 4. Rà soát D037: upload scan cho đơn bán/hóa đơn, archive đếm đúng scan, watermark **ĐÃ HỦY** thay vì “BẢN NHÁP” trên hóa đơn hủy (3 test mới, tổng 107).

## Giai đoạn 3 — Dữ liệu & AI (2–3 tháng)

- [x] **3.0 (tiền đề cho 3.1) Sinh dữ liệu lịch sử 24 tháng:** chuỗi nhập NVL → cấp phát → nhập thành phẩm → xuất bán FEFO → hóa đơn cho 24 tháng, sản lượng theo mùa vụ (cao điểm tháng 3–4 và 9–11); backfill idempotent trong một transaction cho database cũ, bổ sung cả doanh số; giá vốn xuất bán lấy theo giá thành thực tế của lô; view thứ 11 `vw_SalesDemandMonthly`; trang `/Reports/History` + CSV; 7 test mới (tổng 114); CI kiểm tra độ phủ ≥ 24 tháng; D038.
- [x] 3.1 Dự báo sản lượng bằng Python (SARIMA/Prophet), đánh giá MAE/MAPE, ghi kết quả vào bảng để Power BI đọc: `analytics/forecast.py` đọc 24 tháng từ `vw_OutputMonthly`, tách yếu tố Tết theo ngày Tết thực tế (tháng 1 hoặc 2), backtest holdout 6 tháng, fit **SARIMA(0,1,1)(0,1,1,12)+Tết** và dự báo 6 tháng kèm khoảng tin cậy 80%; ghi `ForecastRuns`/`ForecastResults`; view thứ 12 `vw_ForecastMonthly`; trang `/Reports/Forecast` + CSV; MAPE demo ~2,8%, MAE ~3.198 kg; 2 test C# + 5 test Python; **đánh giá mở rộng D048:** baseline seasonal-naive cùng holdout, WAPE gộp 2,79% vs naive 7,18%, MASE 0,28, rolling-origin 4 cửa sổ WAPE 3,56% (2,79–4,72%), độ phủ khoảng 80% 73,3%, Ljung-Box phần dư; bảng `ForecastAccuracies` + cột gộp trên `ForecastRuns`, trang/CSV hiển thị, CI kiểm tra WAPE ≤ naive; CI cài Python và chạy dự báo thật trên `CvErp_Test`; ảnh 57–58; D039, D040.
- [x] 3.2 Phân tích ABC-XYZ tồn kho, đề xuất reorder point/EOQ — dùng sổ cái và lịch sử 24 tháng: thêm **LeadTimeDays/OrderingCost/HoldingCostRatePct** trên vật tư; ABC theo giá trị sử dụng bình quân năm trên 24 tháng (A ≤ 80%, B ≤ 95%, C còn lại), XYZ theo CV nhu cầu 24 tháng (X ≤ 25%, Y ≤ 50%, Z > 50%); nhu cầu chỉ lấy xuất bán + cấp phát sản xuất, loại điều chuyển/điều chỉnh; **ROP** = nhu cầu/ngày × lead time + safety stock (z theo ABC, không thấp hơn `MinStock`), **EOQ** = √(2DS/H); view thứ 13 `vw_InventoryAbcXyz`; trang `/Reports/InventoryPolicy` + CSV (Pareto, ma trận 3×3, bảng đề xuất, coverage 24 tháng thật); cảnh báo `ReorderPoint`; demo 20 mã = 6 A / 3 B / 11 C, 2 mã cần đặt (COT-BR, OIL-SP), giá trị đề xuất ~1,24 tỷ đ; **161 test C#** sau D044-D046 (gồm 8 test hardening D042: transfer, view thiếu, CV biên, edge case, safety stock σ>0, forecast rỗng, ROP alert, parity Tết); CI kiểm tra ROP ≥ safety stock và phân lớp hợp lệ; ảnh 59–60; D041, D042. **Hardening D045 (#10):** Pareto ABC xếp **riêng NVL và thành phẩm** (giá trị xuất bán thành phẩm đã chứa NVL, gộp chung là đếm hai lần và đẩy NVL xuống nhóm thấp); EOQ của thành phẩm hiển thị là **cỡ lô sản xuất**, thành phẩm dưới ROP báo «Cần sản xuất». Demo vẫn 6 A / 3 B / 11 C và 2 mã cần bổ sung, nhưng COT-BR lên AX, RECY-F lên BX, TCCD-30 xuống BX, RECY-30 xuống CX; giá trị đề xuất ~1,24 tỷ đ.
- [x] 3.3 SPC chất lượng: **p-chart theo lô** với `DefectQuantity` hiện có (mỗi lệnh hoàn thành = 1 lô, n = tốt + lỗi tính bằng kg); chưa làm ca/máy vì schema chưa có bảng máy, ca, lý do lỗi hay kiểm tra QC — nếu mở rộng ca/máy phải tách hạng mục schema + seeder riêng. **Giới hạn Laney p′** (D047) thay cho p-chart nhị thức: cỡ lô hàng chục nghìn kg làm σ_p chỉ ~0,05% và p-chart cổ điển báo 21–23/24 lô ngoài kiểm soát (σz demo 16,6–27,3); UCL/LCL = p̄ ± 3·σ_p·σ_z riêng từng sản phẩm, cần ≥ 20 lô trong 24 tháng + tháng hiện tại; view thứ 14 `vw_QualityLotSpc`; trang `/Reports/Quality` + CSV; cảnh báo `Quality` cho lô 30 ngày gần nhất vượt UCL; seeder thêm 2 lô bất thường (RECY-30 9 tháng trước, CVCM-30 tháng hiện tại) không làm đổi dữ liệu seed khác; 7 test C# (tổng 168); CI kiểm tra giới hạn hợp lệ và có tín hiệu.
- [x] 3.4 OEE thiết bị (D049, đã cam kết schema + seeder thay vì cắt): bảng `Machines` (công suất định mức kg/giờ), `MachineShiftLogs` (máy × ngày × ca, kế hoạch 450 phút, sản lượng, phế phẩm, bản chụp định mức) và `MachineStops` (6 nguyên nhân dừng); OEE = A × P × Q gộp theo tổng; form nhập nhật ký ca có kiểm tra (trùng ca, kỳ ghi sổ, dừng > kế hoạch, phế phẩm > sản lượng, performance > 110%) và danh mục máy; view thứ 15 `vw_MachineOeeMonthly`; trang `/Reports/Oee` (KPI + 3 nhóm tổn thất, xu hướng, theo máy, Pareto dừng máy, theo ca) + CSV; seed 3 tổ máy sợi con ~4.150 ca suy ra từ sản lượng lệnh sản xuất (khớp tổng sản lượng; phế phẩm xấp xỉ tỷ lệ lỗi tháng), RNG riêng; OEE demo ~81%; 7 test C# (tổng 176); CI kiểm tra 3 máy, view nhất quán, OEE 60–95%.
- [x] 3.5 Trợ lý hỏi dữ liệu nội bộ — **khung text-to-SQL** (D050, DoD tại [`PLAN-3.5-TroLyHoiDuLieu.md`](PLAN-3.5-TroLyHoiDuLieu.md)). Đã có: cổng an toàn SQL bằng parser T-SQL ScriptDom (một SELECT; danh sách trắng view, hàm và schema `dbo`; phạm vi CTE theo thứ tự); phân quyền view theo vai trò; thực thi chỉ đọc (transaction rollback, timeout, 200 dòng, cắt ô, giới hạn đồng thời, 20 câu/phút); login SQL chỉ đọc tùy chọn; audit; bộ 10 câu hỏi mẫu offline (cũng là bộ đánh giá) và trang `/Chat`; 42 test C#.
  - [ ] Cắm provider LLM khi có API key: cài `IChatSqlGenerator`, key lấy từ biến môi trường, bắt buộc login chỉ đọc, đánh giá theo mục 6 của PLAN. RAG trên tài liệu để sau.
- [x] **3.6 Đơn mua hàng (PO)** (D053, 05/12) — kế hoạch tại [`PLAN-MuaHang-KiemKe.md`](PLAN-MuaHang-KiemKe.md), rà soát D055. Bảng `PurchaseOrders`/`PurchaseOrderLines`, số `PO-{năm}`; Nháp → Trình → Duyệt (maker ≠ checker ≠ creator, hạn mức theo max(giá mua, giá vốn BQ)) → nhận một phần nhiều lần qua phiếu nhập khóa theo đơn (vẫn duyệt, ghi sổ mới cộng `ReceivedQuantity`), không nhận vượt (dung sai 0, kiểm lúc lập/duyệt/ghi sổ dưới khóa đơn) → Đủ/Đóng/Hủy; hàng đang đặt vào vị thế tồn của `vw_InventoryAbcXyz` và cảnh báo ROP; nút "Tạo đơn mua" từ ROP; `Item.DefaultSupplierId`; view 16 `vw_PurchaseOrderStatus`; 14 test; ảnh 67–69.
- [x] **3.7 Kiểm kê kho theo lô** (D054, 05/12) — bảng `Stocktakes`/`StocktakeLines` (unique (phiếu, vật tư, lô) không lọc NULL; mỗi kho một phiếu mở), số `KK-{năm}`; nạp tồn sổ theo lô tại cuối ngày kiểm kê (chỉ dòng ≠ 0), đếm → trình (đồng bộ lô mới) → duyệt (maker-checker, hạn mức Σ |chênh lệch| × giá vốn BQ) → ghi sổ (tính lại tồn sổ và giá vốn, phần giảm đủ tồn mọi ngày từ mốc, `AdjustmentIn/Out` kèm lô ngày kiểm kê); khóa ghi sổ chứng từ ngày ≤ mốc của kho khi phiếu chờ duyệt/đã duyệt; view 17 `vw_StocktakeSummary`; 11 test; ảnh 70–71.

> **Definition of Done 3.6–3.7:** luồng end-to-end trên UI (tạo → duyệt → nhận/ghi sổ), test C# xanh, CI smoke kiểm view 16–17, ảnh demo, README/ROADMAP/vault đồng bộ; **không seed PO/kiểm kê vào lịch sử** để giữ nguyên số liệu ABC-XYZ/dự báo.

> **Definition of Done Giai đoạn 3:** pipeline dữ liệu thật (không notebook rời), kết quả hiển thị trên **web report** (`/Reports/History`, `/Reports/Forecast`, `/Reports/InventoryPolicy`) và có test/CI; PBIP mở rộng view 11–13 là hạng mục riêng, chưa tính vào DoD này.

> Không dùng built-in Forecast của Power BI: PBIR không serialize được cấu hình forecast. Mô hình dự báo riêng chạy ngoài và ghi kết quả vào database là hướng thay thế.

## Giai đoạn 4 — Sản phẩm hóa

> **Phạm vi chốt 05/12 (D051):**
> - Chạy **local**. Chỉ đưa lên cloud khi có phương án **miễn phí hoàn toàn**; nếu tốn phí thì giữ local.
> - **Một chi nhánh.**
> - **Không làm song ngữ.**
>
> Thứ tự đề xuất: 4.1 → 4.2 → 4.3 → 4.4 → 4.5.

- [x] 4.1 REST API v1 + Swagger/OpenAPI, chạy local (D057, 06/12) — kế hoạch và rà soát 4.1/4.3/4.4/4.5 tại [`PLAN-GiaiDoan4-ConLai.md`](PLAN-GiaiDoan4-ConLai.md). Bearer token Identity (60 phút + refresh 7 ngày, không nhận cookie web, thu hồi ngay khi tắt tài khoản/đổi security stamp, rate limit lấy token); endpoint đọc danh mục/tồn/chứng từ/đơn mua, hộp duyệt 5 loại chứng từ, trình/duyệt/ghi sổ/hủy gọi đúng service của web (maker ≠ checker, hạn mức, kỳ ghi sổ); ProblemDetails (422 lỗi nghiệp vụ, 500 không lộ stack trace); đổi vai trò/khóa tài khoản đổi security stamp; `/openapi/v1.json` + `/swagger`; 13 test. Chưa có tạo/sửa chứng từ qua API.
- [x] 4.2 Hóa đơn điện tử (NĐ 123/2020 sửa đổi bởi NĐ 70/2025, TT 78/2021) cho mô-đun bán hàng 2.9 — **khung adapter + nhà cung cấp giả lập** (D056, 05/12), kế hoạch tại [`PLAN-4.2-HoaDonDienTu.md`](PLAN-4.2-HoaDonDienTu.md), rà soát D055:
  - `EInvoice:Provider` = `None` (mặc định, giữ nguyên in giấy mô phỏng 2.9) hoặc `Mock`; tên khác báo "chưa được cài đặt". Chưa có tài khoản sandbox Misa/Viettel/VNPT, không gọi dịch vụ trả phí.
  - Phát hành chỉ xếp hàng (`TransactionId` idempotency, ký hiệu TT 78 `C26TAA`, số 8 chữ số); job nền + nút "Gửi ngay" gửi ngoài transaction, **tra trạng thái trước khi gửi lại**, backoff 1 → 5 → 15 phút, quá `MaxAttempts` → "Gửi lỗi" + chuông; hạn ký 01 ngày làm việc.
  - Không hủy HĐĐT: hóa đơn thay thế (mỗi gốc một lần) và điều chỉnh tăng/giảm (tổng không âm) cho hóa đơn đã cấp mã; bị từ chối → mở lại đơn bán để lập hóa đơn mới. `vw_SalesRevenue`/`vw_SalesDemandMonthly` trừ điều chỉnh giảm, bỏ hóa đơn bị từ chối/đã bị thay thế. Trang `/EInvoices`; 13 test.
- [x] 4.3 Docker Compose (D058, 06/12, tùy chọn): `Dockerfile` nhiều tầng (runtime ASP.NET 10, user `app` không root) + `docker-compose.yml` gồm SQL Server 2022 **Express** (miễn phí, giới hạn 2 GB, healthcheck) và web; mật khẩu SA chỉ từ `.env` (gitignore, `.env.example` mẫu); web tự migrate + seed (`Database:MigrateOnStartup`) và tự áp script 17 view (`ReportingViewsInstaller`, không cần sqlcmd); khóa Data Protection + đính kèm trên volume (token/cookie sống qua khởi động lại). Đã chạy thử end-to-end: web sẵn sàng ~36 giây, 17 view, API/Swagger hoạt động. Cách chạy local cũ giữ nguyên. 3 test.
- [x] 4.4 Triển khai cloud — **đã khảo sát, giữ local** (D059, 06/12; chi tiết tại [`PLAN-GiaiDoan4-ConLai.md`](PLAN-GiaiDoan4-ConLai.md) mục 4): Azure F1 + Azure SQL free offer và Oracle Always Free đều bắt buộc thẻ thanh toán (Azure còn rủi ro phí khi hết hạn mức; Oracle không chạy được SQL Server); ứng viên duy nhất không cần thẻ là MonsterASP.NET Free (.NET 10, 256 MB RAM, SQL Server 1 GB, subdomain, không bảo đảm) — chỉ triển khai khi chủ dự án tự tạo tài khoản và muốn demo công khai.
- [x] 4.5 App mobile Android + iOS — **sườn** (D060, 06/12; mở lại theo yêu cầu người dùng, trước đó cắt ở D057): Flutter 3.38 thay MAUI (máy đã có Flutter + Android SDK, không cần cài workload MAUI), thư mục [`mobile/`](../mobile/). Đăng nhập bearer (refresh tự động, token trong Keychain/Keystore), Tổng quan kho, Hộp duyệt 5 loại chứng từ, Thông báo; 43 test unit/widget (đã qua review: không kẹt màn chờ khi lỗi Keychain/TLS, refresh lỗi tạm thời không đăng xuất, đăng xuất giữa lúc refresh không hồi sinh phiên, không theo redirect khi mang token). Kiểm thử trên Ubuntu bằng `mobile/tool/test-ubuntu.sh`; iOS build trên runner macOS của GitHub Actions (workflow `Mobile`, artifact simulator) vì Ubuntu/Windows không build được iOS. Phần còn lại (lập chứng từ, quét mã vạch camera, push, offline, bản ký phát hành) chuyển sang Giai đoạn 5.

Không làm hoặc hoãn ở Giai đoạn 4 (D051):
- Song ngữ vi/en.
- Đa tiền tệ (đụng giá vốn/giá thành).
- Multi-tenant / nhiều chi nhánh (giữ một chi nhánh).

## Giai đoạn 5 — Kiểm thử tải, kiểm thử toàn diện và sẵn sàng vận hành

Kế hoạch chi tiết: [`PLAN-GiaiDoan5-VanHanh.md`](PLAN-GiaiDoan5-VanHanh.md) (D060). Chỉ công cụ miễn phí, chạy local.

- [ ] 5.1 Bộ sinh dữ liệu khối lượng (`CvErp_Load`: 2.000 mã hàng, ~1 triệu dòng sổ cái, 5 năm) + đo nền các trang/API chính.
- [ ] 5.2 Kiểm thử tải bằng k6: smoke (CI), load 50 VU, stress tới điểm gãy, spike, soak 4–8 giờ, đồng thời nghiệp vụ (duyệt/ghi sổ/cấp số/xuất lô), báo cáo nặng, rate limit đăng nhập, tải từ app mobile; ngưỡng p95 + tỷ lệ lỗi trong script, báo cáo trong `docs/perf/`.
- [ ] 5.3 Kiểm thử khác: Playwright E2E (6 vai trò, 3 trình duyệt), OWASP ZAP (web + OpenAPI), khôi phục sau sự cố, diễn tập sao lưu/khôi phục (RPO ≤ 15 phút, RTO ≤ 1 giờ), nâng cấp migration, tương thích, axe-core, `integration_test` mobile trên emulator/simulator, UAT với người dùng thật.
- [ ] 5.4 Sẵn sàng vận hành: tắt seed demo + tạo admin đầu tiên lúc cài, HTTPS/HSTS, tắt Swagger, `/health`, log xoay vòng + cảnh báo, runbook, tài liệu người dùng.
- [ ] 5.5 Mobile tiếp theo: lập chứng từ kho, quét mã vạch bằng camera, thông báo đẩy, offline đọc; bản ký phát hành chỉ khi có tài khoản Apple/Google (trả phí → cần người dùng quyết).
- [ ] 5.6 Thí điểm một kho trong 2 tuần.

## Đã cân nhắc và không làm

- Built-in Forecast của Power BI (lý do kỹ thuật ở trên).
- Notebook dự báo rời, không gắn pipeline dữ liệu.
- Mở rộng CRUD lan man ngoài phạm vi kho và sản xuất.
