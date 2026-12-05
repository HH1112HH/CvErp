# KẾ HOẠCH — Mua hàng (PO) + Kiểm kê kho (3.6–3.7)

*Lập ngày 05/12/2026, sau khi chốt phạm vi với chủ dự án. Quyết định phạm vi: D052. Khi hoàn thành, ghi D053 (mua hàng) và D054 (kiểm kê).*

> **Tiến độ:** 3.6 (D053) và 3.7 (D054) đã hoàn thành ngày 05/12/2026.

## 0. Bối cảnh & mục tiêu

- Ứng dụng đã xong GĐ1, GĐ2 (2.1–2.9), GĐ3 (3.0–3.5, gồm SPC và OEE), 15 view, 66 ảnh demo.
- Hai khoảng trống lớn nhất trước khi **thử nghiệm thật**:
  1. **Không có đơn mua hàng** — nhập kho rời rạc, đề xuất ROP/EOQ của 3.2 không nối được sang bước đặt hàng.
  2. **Không có kiểm kê** — enum có `AdjustmentIn/Out` nhưng UI không tạo được phiếu điều chỉnh tồn.
- Mục tiêu: khép kín luồng **ROP → đơn mua → nhận hàng (nhiều lần) → nhập kho** và luồng **kiểm kê theo lô → duyệt → ghi sổ điều chỉnh**.

### Phạm vi đã chốt (D052)

| Quyết định | Lựa chọn |
|---|---|
| Kiểm kê | **Theo lô** (mỗi dòng = vật tư × lô; vật tư không quản lý lô thì 1 dòng không lô) |
| Nhận hàng PO | **Nhận một phần, nhiều lần** đến khi đủ; còn dư có thể Đóng thủ công |
| Hạn mức duyệt PO | Giá trị xét hạn mức = Σ SL × **max(giá mua trên đơn, giá vốn BQ / giá chuẩn)** (D055 — chặn lách bằng đơn giá thấp), dùng lại `ApprovalLimitPolicy` |
| Seed demo | Seed **PO Approved chưa nhận** cho COT-BR/OIL-SP (D055: chấp nhận hai mã này rời danh sách "cần đặt" vì đã có hàng đang đặt; chụp lại ảnh 59–60); **không seed vào quá khứ** nên dự báo/ABC giữ nguyên |
| Nhận vượt | **Không cho vượt** (dung sai = 0, D055); giao dư thì chỉ nhập đủ số còn lại, phần dư lập PO mới |
| Duyệt phiếu nhập từ PO | **Vẫn duyệt lại** như phiếu nhập thường (D055) |

### Điều chỉnh sau rà soát logic (D055, 05/12) — ưu tiên hơn nội dung gốc bên dưới

**3.6 Đơn mua hàng**
1. **Hàng đang đặt (on-order):** `vw_InventoryAbcXyz` thêm `OnOrderQuantity` = Σ (đặt − đã nhận) của dòng PO ở trạng thái `Approved/PartiallyReceived`. ROP, lượng đề xuất, `PolicyStatus` và cảnh báo ROP (`NotificationService`) so với **vị thế tồn = tồn + on-order**. Mục đích: tạo PO xong thì không đề xuất/cảnh báo đặt trùng.
2. **Hạn mức:** giá trị duyệt PO = Σ SL × max(giá PO, giá vốn BQ kho nhận, hết tồn thì giá chuẩn). Đơn giá 1 đ không lách được.
3. **Phiếu nhập sinh từ PO:**
   - Khóa kho = kho PO, vật tư = dòng PO, **đơn giá = giá PO** (không sửa); không thêm dòng ngoài PO.
   - Lô mới gán `ItemLot.SupplierId` = NCC của PO.
   - Vẫn phải Trình → Duyệt như phiếu nhập thường.
4. **Còn lại được nhận** = đặt − đã nhận (đã ghi sổ) − **số trên phiếu nhập liên kết chưa ghi sổ/chưa hủy**. Chặn vượt lúc tạo/sửa phiếu, lúc duyệt và kiểm tra lại lúc ghi sổ (transaction Serializable + `RowVersion` của PO). Dung sai = 0.
5. **Đóng/Hủy PO** bị chặn khi còn phiếu nhập liên kết chưa ghi sổ (phải hủy phiếu đó trước). Ghi sổ phiếu nhập bị chặn nếu PO không còn ở `Approved/PartiallyReceived`.

**3.7 Kiểm kê theo lô**
1. **Mốc chốt = ngày kiểm kê:**
   - Tồn sổ tính đến hết `StocktakeDate`. Lúc tạo phiếu chỉ là ảnh chụp tham khảo; **lúc ghi sổ tính lại** tồn sổ tại mốc đó. Chênh lệch = đếm − tồn sổ tại mốc; bút toán điều chỉnh ghi ngày `StocktakeDate`.
   - Khi phiếu đang `Submitted/Approved`, chặn ghi sổ chứng từ khác của kho đó có ngày ≤ `StocktakeDate`.
2. **Định giá lúc ghi sổ** bằng `InventoryCostingService.GetIssueUnitCostsAsync` (BQ hiện tại, hết tồn thì giá chuẩn) — giống phiếu xuất (D028/D043). Không dùng đơn giá chốt lúc duyệt. Nếu giá trị tăng thì `ApprovalLimitPolicy.EnsureApproverStillCoversAsync`.
3. **Giảm tồn** kiểm tra bằng `EnsureStockAvailableAsync` + `EnsureLotStockAvailableAsync` tại `StocktakeDate`, tức đủ tồn mọi ngày từ mốc đến nay (D044), không chỉ tồn hiện tại.
4. **Ràng buộc và dữ liệu:**
   - Unique `(StocktakeId, ItemId, LotId)` phải `.HasFilter(null)`: EF Core mặc định lọc `LotId IS NOT NULL`, làm vật tư không lô trùng được dòng.
   - Bút toán gắn `ReferenceType.Adjustment` + số `KK-...` để thẻ kho hiển thị nguồn.
5. **Phạm vi hiển thị và quyền:**
   - Chỉ nạp lô có tồn ≠ 0 tại mốc (DB demo: 38/320 lô); vẫn hiện dòng "(không lô)" nếu vật tư theo lô còn tồn không lô.
   - Bỏ vai trò `Accountant` (không tồn tại; quyền xem thuộc Manager/Admin).

**Quy trình:** push lên origin chỉ khi chủ dự án đồng ý (không tự push ở Bước 0).

### Nguyên tắc giữ nguyên

- Mỗi luồng end-to-end: DB → service → UI → test → CI → ảnh demo → README/ROADMAP/vault.
- Không phá chuỗi DB → SQL view → Power BI.
- Maker ≠ checker ≠ creator; chống double-click bằng `RowVersion`; áp `PostingPeriodPolicy`.
- Mọi ghi sổ đi qua service trong transaction, không ghi thẳng từ controller.

---

## Bước 0 — Chốt nền trước khi bắt đầu (bắt buộc)

> Hiện `master` đang **ahead origin 2 commit** (`6900ef6` SPC, `fc663c6` D048+OEE) và **WIP 3.5 Chat chưa commit**.

- [ ] Kiểm tra WIP 3.5: build solution, chạy `ChatTests`, chạy toàn bộ test C# + Python.
- [ ] Commit WIP 3.5 (chat framework D050) với message rõ ràng.
- [ ] Push lên `origin/master` — **chỉ khi chủ dự án đồng ý**.
- [ ] Theo dõi CI xanh (dự kiến 218 test C# + 10 Python, 15 view).
- [ ] Chạy `tools\reset-db.ps1 -Force` để DB demo chuẩn 15 view + seed mới.
- [ ] Tick checklist §9 (SPC) và bổ sung mục OEE/3.5 vào `CV_ERP_VAULT/05_Checklist.md`.
- [ ] Đồng bộ `CV_ERP_VAULT/00_INDEX.md`, `02_Du_an_CvErp.md`, `06_Phong_van.md` với trạng thái 3.3–3.5.
- [ ] Xác nhận `README.md` không còn số liệu cũ; screenshot 61–66 đã có trong repo.

**DoD Bước 0:** `git status` sạch, `origin/master` = local, CI xanh cho HEAD, DB demo 15 view.

---

## Bước 1 — 3.6 Đơn mua hàng (D053 khi xong)

### 1.1 Schema

Bảng mới (migration `AddPurchaseOrders`):

**`PurchaseOrders`**
| Cột | Ghi chú |
|---|---|
| `Id` | PK |
| `Number` | `PO-{năm}-{seq}`, duy nhất, cấp qua `NumberSequenceService` (prefix `PO`, reset theo năm) |
| `SupplierId` | FK `Suppliers`, bắt buộc, phải `IsActive` |
| `WarehouseId` | FK `Warehouses`, kho nhận |
| `OrderDate` | `DateOnly`, mặc định hôm nay, **không tương lai** |
| `ExpectedDate` | `DateOnly?`, `>= OrderDate` |
| `Status` | enum mới `PurchaseOrderStatus`: `Draft/Submitted/Approved/PartiallyReceived/Received/Closed/Cancelled` |
| `Notes` | `string?` |
| `TotalAmount` | tổng `Quantity × UnitCost` (server tính) |
| `CreatedById`, `SubmittedById`, `ApprovedById` | audit maker-checker |
| `CreatedAt`, `SubmittedAt`, `ApprovedAt`, `ClosedAt` | audit |
| `RowVersion` | chống double-click |

**`PurchaseOrderLines`**
| Cột | Ghi chú |
|---|---|
| `Id`, `PurchaseOrderId` | FK cascade |
| `ItemId` | FK `Items`, bắt buộc, active |
| `Quantity` | `decimal(18,3)`, `> 0` |
| `UnitCost` | `decimal(18,2)`, `>= 0` |
| `ReceivedQuantity` | mặc định 0, cộng dồn khi phiếu nhập **ghi sổ** |
| `LineTotal` | server tính |

**Sửa bảng cũ:**
- `StockDocumentLine` thêm `PurchaseOrderLineId` (nullable FK) để nối phiếu nhập ↔ dòng PO.
- `Item` thêm `DefaultSupplierId` (nullable FK) để prefill khi tạo PO từ ROP.

### 1.2 Nghiệp vụ

- **Tạo/sửa Nháp:** chọn NCC, kho, ngày đặt, ngày dự kiến, các dòng vật tư; tối thiểu 1 dòng; không trùng vật tư trong cùng đơn.
- **Trình duyệt:** `Draft → Submitted`; chặn sửa sau khi trình.
- **Duyệt:** `Submitted → Approved`; maker ≠ checker ≠ creator (`WorkflowService.EnsureDifferentApprover` pattern); so hạn mức với `TotalAmount` (giá mua trên đơn) qua `ApprovalLimitPolicy`.
- **Nhận hàng:** từ PO `Approved/PartiallyReceived` mở form nhận → chọn số lượng từng dòng (mặc định = còn lại) → tạo `StockDocument` loại `Receipt` (Nháp) prefill, có `PurchaseOrderLineId` từng dòng.
  - Khi phiếu nhập **ghi sổ** (`InventoryService.PostStockDocumentAsync`): cộng `ReceivedQuantity`, kiểm tra không vượt `Quantity`, cập nhật trạng thái PO (`PartiallyReceived` / `Received`). Làm trong cùng transaction.
  - Chặn tạo phiếu nhận vượt số còn lại; kiểm tra lại lúc ghi sổ.
- **Đóng:** `Approved/PartiallyReceived → Closed` khi không nhận phần còn lại; ghi `ClosedAt`.
- **Hủy:** chỉ `Draft/Submitted/Approved` và `ReceivedQuantity = 0`; đã nhận một phần thì chỉ được Đóng.
- **Phân quyền:** `Purchasing` tạo/trình; `Manager`/`Administrator` duyệt; `Warehouse` nhận hàng. `Administrator` xem/sửa toàn bộ.

### 1.3 UI

- `/PurchaseOrders`: danh sách + lọc NCC/trạng thái/từ khóa + CSV.
- `/PurchaseOrders/Create`, `/Edit`, `/Details` (dòng, trạng thái, lịch sử nhận, nút Trình/Duyệt/Nhận/Đóng/Hủy).
- `/PurchaseOrders/Receive/{id}`: form chọn số lượng nhận từng dòng → tạo phiếu nhập.
- Trang `/Reports/InventoryPolicy`: thêm nút **"Tạo đơn mua"** trên dòng đề xuất (prefill `ItemId`, `SuggestedOrderQty`, `DefaultSupplierId`).
- Menu Kho: thêm mục **Đơn mua hàng**.

### 1.4 View 16 — `vw_PurchaseOrderStatus`

- Header PO + tên NCC/kho + `TotalAmount` + `ReceivedQuantity`/`OrderedQuantity` + `ReceivedPct` + `IsOverdue` (quá `ExpectedDate` mà chưa nhận đủ) + trạng thái.
- Dùng cho Power BI sau này (chưa thêm vào PBIP trong đợt này).
- Script thêm vào `database/views/00_create_views.sql`; `run-views.ps1` tự chạy.

### 1.5 Test (`tests/CvErp.Web.Tests/PurchaseOrderTests.cs`, ~12–14)

- [ ] Cấp số `PO-{năm}-{seq}` liên tục, reset theo năm.
- [ ] Validate: thiếu dòng, số lượng ≤ 0, NCC/vật tư inactive, ngày tương lai, `ExpectedDate < OrderDate`.
- [ ] Trình → duyệt: maker ≠ checker ≠ creator; không tự duyệt.
- [ ] Hạn mức: giá trị = Σ SL × max(giá PO, BQ/giá chuẩn) — đơn giá 1 đồng không lách được; PO đã trình không sửa được giá.
- [ ] Còn lại được nhận trừ cả phiếu nhập nháp liên kết; hai phiếu nháp cùng nhận hết phần còn lại thì phiếu thứ hai bị chặn ngay lúc tạo.
- [ ] Phiếu nhập từ PO khóa kho/vật tư/đơn giá; đóng/hủy PO bị chặn khi còn phiếu nhập chưa ghi sổ.
- [ ] On-order: PO Approved làm `vw_InventoryAbcXyz` tính vị thế tồn = tồn + on-order, mã không còn "cần đặt" và không sinh cảnh báo ROP mới.
- [ ] Nhận một phần: tạo phiếu nhập đúng dòng, ghi sổ → `ReceivedQuantity` tăng, PO `PartiallyReceived`.
- [ ] Nhận lần 2 đủ → PO `Received`; nhận vượt bị chặn cả lúc tạo phiếu và lúc ghi sổ.
- [ ] Hủy: được khi chưa nhận; bị chặn khi đã nhận một phần; Đóng hoạt động.
- [ ] Tạo từ ROP: prefill đúng mã + số lượng + NCC mặc định.
- [ ] Trang danh sách/chi tiết/CSV trả 200; empty state khi chưa có dữ liệu.
- [ ] CI smoke: view 16 tồn tại; `ReceivedQuantity <= Quantity`; `ReceivedPct` trong [0,100].

### 1.6 DoD Bước 1

- Luồng tạo → duyệt → nhận một phần → nhận đủ chạy được trên UI.
- Toàn bộ test mới xanh; CI xanh; view 16 có trong DB.
- Ảnh demo: danh sách PO, chi tiết PO, form nhận hàng (3 ảnh).

---

## Bước 2 — 3.7 Kiểm kê kho theo lô (D054 khi xong)

### 2.1 Schema

Bảng mới (migration `AddStocktakes`):

**`Stocktakes`**
| Cột | Ghi chú |
|---|---|
| `Id` | PK |
| `Number` | `KK-{năm}-{seq}` qua `NumberSequenceService` |
| `WarehouseId` | FK `Warehouses` |
| `StocktakeDate` | `DateOnly`, không tương lai, thuộc kỳ mở |
| `Status` | enum `StocktakeStatus`: `Draft/Submitted/Approved/Posted/Cancelled` |
| `Notes` | `string?` |
| `CreatedById`, `SubmittedById`, `ApprovedById`, `PostedById` | audit |
| `CreatedAt`, `SubmittedAt`, `ApprovedAt`, `PostedAt` | audit |
| `RowVersion` | chống double-click |

**`StocktakeLines`**
| Cột | Ghi chú |
|---|---|
| `Id`, `StocktakeId` | FK cascade |
| `ItemId` | FK `Items` |
| `LotId` | FK `ItemLots`, nullable; **bắt buộc nếu `Item.IsLotTracked`** |
| `BookQuantity` | tồn sổ sách tại thời điểm tạo (snapshot), suy từ sổ cái |
| `CountedQuantity` | số lượng đếm thực tế, `>= 0` |
| `Difference` | `CountedQuantity − BookQuantity` (server tính) |
| `UnitCost` | giá vốn BQ tham khảo lúc duyệt (để xét hạn mức); **ghi sổ định giá lại theo BQ hiện tại** (D055) |
| `Note` | `string?` |

Ràng buộc: unique `(StocktakeId, ItemId, LotId)` — không trùng dòng.

### 2.2 Cách lấy tồn theo lô

- Tồn lô = `SUM(InventoryTransactions.Quantity)` nhóm theo `(ItemId, LotId, WarehouseId)` — vì `ItemLots` không lưu tồn.
- Vật tư không quản lý lô: một dòng `LotId = NULL`, tồn = tổng theo vật tư/kho.
- Khi tạo phiếu: chọn kho → nạp mọi vật tư có tồn hoặc có lô trong kho; có thể lọc theo nhóm vật tư.
- Cho phép thêm dòng cho vật tư/lô phát hiện ngoài sổ (nếu chọn lô chưa có → tạo nhanh `ItemLot` với số lô + hạn dùng; đánh dấu `BookQuantity = 0`). *Stretch — nếu cắt thì ghi rõ trong README.*

### 2.3 Nghiệp vụ

- **Nhập đếm:** sửa `CountedQuantity` khi `Draft`; hiển thị chênh lệch theo dòng; hỗ trợ quét QR mã vật tư (`CVERP:ITEM:<Code>`) để nhảy tới dòng, sau đó chọn lô.
- **Trình duyệt:** `Draft → Submitted`; chặn sửa sau khi trình.
- **Duyệt:** `Submitted → Approved`; maker ≠ checker ≠ creator; hạn mức = `Σ |Difference| × UnitCost` (không bù trừ dòng tăng với dòng giảm) qua `ApprovalLimitPolicy`; chốt `UnitCost` tại thời điểm duyệt.
- **Ghi sổ:** `Approved → Posted` trong transaction:
  - Mỗi dòng chênh lệch tạo `InventoryTransaction` `AdjustmentIn` (diff > 0) hoặc `AdjustmentOut` (diff < 0), kèm `LotId`, đơn giá = giá vốn BQ.
  - Cập nhật tồn kho; kiểm tra lại tồn hiện tại theo lô: nếu giảm quá tồn → chặn, báo dòng lỗi.
  - Áp `PostingPeriodPolicy`; ghi `AuditLog`.
- **Hủy:** `Draft/Submitted/Approved → Cancelled`; đã `Posted` thì không hủy (muốn sửa phải kiểm kê lại).
- **Phân quyền:** `Warehouse` tạo/đếm/trình; `Manager`/`Administrator` duyệt và xem.

### 2.4 UI

- `/Stocktakes`: danh sách + lọc kho/trạng thái/tháng + CSV.
- `/Stocktakes/Create`: chọn kho + ngày + nạp tồn.
- `/Stocktakes/Details/{id}`: bảng dòng (vật tư, lô, hạn dùng, tồn sổ, đếm, chênh lệch), nhập đếm inline, nút Trình/Duyệt/Ghi sổ/Hủy, cảnh báo dòng giảm quá tồn.
- Menu Kho: thêm mục **Kiểm kê**.

### 2.5 View 17 — `vw_StocktakeSummary`

- Theo tháng × kho: số phiếu, số dòng, tổng chênh lệch tăng/giảm (số lượng và giá trị), số dòng lệch.
- Dùng cho Power BI sau này.
- Thêm vào `database/views/00_create_views.sql`.

### 2.6 Test (`tests/CvErp.Web.Tests/StocktakeTests.cs`, ~10–12)

- [ ] Tạo phiếu nạp đúng tồn sổ theo lô; vật tư không lô có 1 dòng `LotId = NULL`.
- [ ] Chặn trùng dòng `(Item, Lot)`; chặn `CountedQuantity < 0`.
- [ ] `Difference = Counted − Book` đúng; hiển thị đúng trên UI.
- [ ] Trình → duyệt: maker ≠ checker ≠ creator.
- [ ] Hạn mức theo tổng |chênh lệch| × giá vốn BQ; lách bằng đơn giá không được.
- [ ] Ghi sổ: tạo đúng `AdjustmentIn/AdjustmentOut` theo lô, số lượng và đơn giá đúng; tồn sau ghi sổ khớp.
- [ ] Chặn ghi sổ khi giảm quá tồn hiện tại (cả tổng và theo lô).
- [ ] Kỳ ghi sổ: ngày ngoài kỳ mở bị chặn khi trình/ghi sổ.
- [ ] Hủy trước ghi sổ được; sau ghi sổ bị chặn.
- [ ] Trang/CSV/empty state trả 200.
- [ ] CI smoke: view 17 tồn tại; phiếu `Posted` có đúng số dòng sổ cái điều chỉnh.

### 2.7 DoD Bước 2

- Luồng tạo → đếm theo lô → duyệt → ghi sổ điều chỉnh chạy end-to-end.
- Test xanh, CI xanh, view 17 trong DB.
- Ảnh demo: danh sách kiểm kê, form đếm theo lô (2 ảnh).

---

## Bước 3 — Demo, tài liệu, phát hành

- [ ] Seed **2 PO đang mở** cho COT-BR và OIL-SP (Draft/Approved, chưa nhận) — không đổi tồn kho, không đổi ABC-XYZ/dự báo.
- [ ] Seed **1 phiếu kiểm kê nháp** mẫu (chưa ghi sổ) để demo UI; không tạo điều chỉnh lịch sử.
- [ ] `tools\reset-db.ps1 -Force`; xác nhận 17 view.
- [ ] Chụp ảnh 67–70 (PO list, PO detail, receive form, stocktake by lot).
- [ ] README: thêm mục Mua hàng + Kiểm kê, số liệu demo, giới hạn (chưa có MOQ, chưa có thanh toán, kiểm kê theo lô chưa có serial).
- [ ] `docs/ROADMAP.md`: tick 3.6/3.7 khi xong.
- [ ] `database/README.md`: bổ sung view 16–17.
- [ ] Vault: `04_Decisions_Log.md` D053/D054; `05_Checklist.md` mục 10; `00_INDEX.md` trạng thái.
- [ ] Chạy toàn bộ test C# + Python; push; theo dõi CI xanh.
- [ ] Cập nhật `06_Phong_van.md` kịch bản demo (thêm 1–2 phút cho PO/kiểm kê).

---

## Kiểm tra nhanh sau khi xong

```powershell
dotnet build
dotnet test tests\CvErp.Web.Tests\CvErp.Web.Tests.csproj
pytest analytics\test_forecast.py -q
tools\reset-db.ps1 -Force
# mở app
dotnet run --project src\CvErp.Web --no-launch-profile --urls http://localhost:5088
```

- Đăng nhập `manager` / `Manager@123`; thử tạo PO từ trang ABC-XYZ, trình duyệt, nhận một phần, nhận đủ.
- Tạo phiếu kiểm kê kho NVL, đếm lệch 1 lô, duyệt, ghi sổ; kiểm tra thẻ kho và view 17.

---

## Rủi ro & giới hạn cần ghi nhận

| Rủi ro | Cách xử lý |
|---|---|
| Nhận hàng làm tăng tồn → đổi số ABC-XYZ/ROP demo | Chỉ seed PO **Approved chưa nhận**; on-order làm COT-BR/OIL-SP rời danh sách "cần đặt" (chấp nhận, D055) — chụp lại ảnh 59–60 |
| Kiểm kê theo lô làm tăng độ phức tạp UI | Giữ 1 màn hình bảng; lô không có tồn vẫn hiện nếu chọn "hiện mọi lô"; test kỹ dòng giảm quá tồn |
| Giá vốn BQ thay đổi giữa lúc duyệt và ghi sổ | Ghi sổ định giá lại theo BQ hiện tại; giá trị tăng thì kiểm lại hạn mức người đã duyệt (D055, cùng cách phiếu xuất D043) |
| PO chưa có thanh toán/công nợ | Ngoài phạm vi đợt này; ghi rõ trong README |
| Chưa có MOQ/đơn vị đóng gói | Ngoài phạm vi; EOQ chỉ là gợi ý |

## Ngoài phạm vi (không làm đợt này)

- Thanh toán, công nợ nhà cung cấp, hóa đơn mua vào.
- Trả hàng bán, khóa/mở kỳ thủ công, đổi mật khẩu tự phục vụ.
- REST API, e-invoice, Docker (Giai đoạn 4).
- Đưa view 16–17 vào PBIP (hạng mục riêng).
