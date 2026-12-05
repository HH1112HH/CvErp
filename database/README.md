# Database — CvErp

Thư mục chứa script SQL độc lập với mã ứng dụng, dùng cho báo cáo và Power BI.

Database thuộc dự án **CvErp** — portfolio hướng tới vị trí **Chuyên viên Công nghệ thông tin** tại **Công ty Cổ phần Vinatex Phú Hưng**. Dữ liệu chỉ phục vụ demo, không phải dữ liệu vận hành thật.

## Yêu cầu

- SQL Server (instance `.\SQLEXPRESS` trên máy dev)
- Database `CvErp` đã được tạo bằng EF migration

## Tạo database

```powershell
dotnet ef database update --project src/CvErp.Infrastructure --startup-project src/CvErp.Web
```

## Tạo bộ view báo cáo

```powershell
powershell -ExecutionPolicy Bypass -File database\run-views.ps1
```

> Script dùng .NET `SqlClient` và đọc file SQL bằng UTF-8 để giữ đúng literal tiếng Việt (`Vượt định mức`, `Tiết kiệm`). Không dùng `sqlcmd -i` mặc định vì dễ làm hỏng các chuỗi này.

Có thể truyền tham số khi cần:

```powershell
powershell -File database\run-views.ps1 -Server '.\SQLEXPRESS' -Database 'CvErp'
```

## Danh sách view

| View | Mục đích | Nguồn dữ liệu |
|---|---|---|
| `vw_InventoryOnHand` | Tồn kho hiện tại theo vật tư/kho, giá trị tồn, cảnh báo dưới mức tối thiểu | Items × Warehouses, InventoryTransactions |
| `vw_ProductionPerformance` | Kế hoạch vs thực tế, tỷ lệ hoàn thành, tỷ lệ lỗi, chênh lệch chi phí NVL | ProductionOrders, Items, Boms |
| `vw_MaterialCostVariance` | Chênh lệch chi phí nguyên vật liệu định mức vs thực tế theo lệnh | ProductionOrders, Items |
| `vw_ProductionOrderProgress` | Tiến độ lệnh, số ngày trễ, cờ trễ hạn | ProductionOrders, Items |
| `vw_StockMovement` | Nhập–xuất–tồn theo tháng, có tồn cuối kỳ lũy kế | InventoryTransactions |
| `vw_OutputMonthly` | Sản lượng tốt/lỗi theo tháng và sản phẩm, đơn giá thành | ProductionOutputs, ProductionOrders, Items |
| `vw_LotExpiry` | Tồn theo lô, hạn sử dụng, cờ quá hạn/sắp hết hạn phục vụ FEFO — gồm cả lô thành phẩm (mỗi lệnh sản xuất = 1 lô) | ItemLots, Items, Warehouses, InventoryTransactions |
| `vw_ProductionCost` | Giá thành đầy đủ theo lệnh: NVL + nhân công + khấu hao + chi phí chung, đơn giá thành | ProductionOrders, ProductionCosts, Items |
| `vw_DocumentArchive` | Lưu trữ đối chiếu chứng từ kho/cấp phát/lệnh SX/đơn bán/hóa đơn, cờ có bản scan ký | StockDocuments, MaterialIssues, ProductionOrders, SalesOrders, Invoices, DocumentAttachments |
| `vw_SalesRevenue` | Doanh thu, thuế GTGT và số hóa đơn hủy theo tháng/series | Invoices |
| `vw_SalesDemandMonthly` | Nhu cầu bán theo tháng/sản phẩm (từ hóa đơn) cho Power BI; dự báo 3.1 đọc `vw_OutputMonthly` | Invoices, InvoiceLines, Items |
| `vw_ForecastMonthly` | Dự báo sản lượng 6 tháng của lần chạy mới nhất, khoảng tin cậy và độ chính xác | ForecastRuns, ForecastResults, ProductionOutputs |
| `vw_QualityLotSpc` | SPC 3.3: tỷ lệ lỗi từng lô (mỗi lệnh hoàn thành = 1 lô, n = tốt + lỗi), đường tâm, giới hạn Laney p′ riêng từng sản phẩm (≥ 20 lô trong 24 tháng + tháng hiện tại), σz và trạng thái Vượt UCL/Dưới LCL | ProductionOutputs, ProductionOrders, Items, ItemLots |
| `vw_MachineOeeMonthly` | OEE 3.4 theo máy × tháng × ca: phút kế hoạch/chạy/dừng (tách 6 nguyên nhân), sản lượng, phế phẩm, sản lượng lý tưởng theo định mức chụp lúc ghi, Availability/Performance/Quality/OEE (%) | Machines, MachineShiftLogs, MachineStops |
| `vw_InventoryAbcXyz` | ABC-XYZ (Pareto ABC xếp riêng NVL và thành phẩm), nhu cầu 24 tháng (chỉ xuất bán + cấp phát sản xuất), safety stock, ROP, EOQ (thành phẩm: cỡ lô sản xuất) và lượng đề xuất theo vật tư; từ 3.6 so ROP với **vị thế tồn = tồn + hàng đang đặt** (`OnOrderQuantity`, `InventoryPosition`) | InventoryTransactions, Items, PurchaseOrders, PurchaseOrderLines |
| `vw_StocktakeSummary` | Kiểm kê 3.7 đã ghi sổ theo tháng × kho: số phiếu, số dòng (vật tư × lô), dòng lệch, chênh lệch tăng/giảm theo số lượng và giá trị (giá vốn lúc ghi sổ), giá trị ròng, tỷ lệ dòng khớp `AccuracyPct` | Stocktakes, StocktakeLines, Warehouses |
| `vw_PurchaseOrderStatus` | Tiến độ đơn mua 3.6: NCC, kho nhận, số đặt/đã nhận/còn mở, % nhận, giá trị đơn và giá trị xét hạn mức, cờ quá ngày dự kiến (`IsOverdue`) | PurchaseOrders, PurchaseOrderLines, Suppliers, Warehouses |

## Kiểm tra nhanh

```sql
USE CvErp;
SELECT COUNT(*) FROM dbo.vw_InventoryOnHand;
SELECT COUNT(*) FROM dbo.vw_ProductionPerformance;
SELECT COUNT(*) FROM dbo.vw_MaterialCostVariance;
SELECT COUNT(*) FROM dbo.vw_ProductionOrderProgress;
SELECT COUNT(*) FROM dbo.vw_StockMovement;
SELECT COUNT(*) FROM dbo.vw_OutputMonthly;
SELECT COUNT(*) FROM dbo.vw_LotExpiry;
SELECT COUNT(*) FROM dbo.vw_ProductionCost;
SELECT COUNT(*) FROM dbo.vw_DocumentArchive;
SELECT COUNT(*) FROM dbo.vw_SalesRevenue;
SELECT COUNT(*) FROM dbo.vw_SalesDemandMonthly;
SELECT COUNT(*) FROM dbo.vw_ForecastMonthly;
SELECT COUNT(*) FROM dbo.vw_InventoryAbcXyz;
SELECT COUNT(*) FROM dbo.vw_QualityLotSpc;
SELECT COUNT(*) FROM dbo.vw_MachineOeeMonthly;
SELECT COUNT(*) FROM dbo.vw_PurchaseOrderStatus;
SELECT COUNT(*) FROM dbo.vw_StocktakeSummary;
```

## Kết nối Power BI

- Server: `localhost\SQLEXPRESS` (hoặc `localhost,1433` nếu đã bật TCP cổ định)
- Database: `CvErp`
- Authentication: Windows (hoặc SQL Server với tài khoản `sa` trên môi trường dev)
- Import các view ở trên; không cần import bảng gốc. Mô hình Power BI hiện dùng 6 view; 7 view còn lại có thể thêm khi cần phân tích lô, lưu trữ, doanh thu, nhu cầu, dự báo hoặc ABC-XYZ.

Dashboard đã dựng sẵn: `database/powerbi/CvErp_Dashboard/CvErp_Dashboard.pbip` (PBIP: TMDL + PBIR).
Ảnh 3 trang: `database/powerbi/screenshots/01-san-xuat.png`, `02-kho-nvl.png`, `03-chi-phi-xu-huong.png`.

## Xuất CSV cho Power BI (phương án dự phòng)

```powershell
powershell -ExecutionPolicy Bypass -File database\export-views.ps1
```

File CSV nằm trong `database/exports/`, mã hoá UTF-8, dấu chấm thập phân (en-US) để Power BI parse đúng.
Dùng khi không kết nối trực tiếp được SQL Server: Power BI → Get Data → Text/CSV.

## Mở kết nối nhanh bằng Power BI

Double-click `database/CvErp.pbids` để Power BI Desktop mở sẵn kết nối tới `localhost\SQLEXPRESS`, database `CvErp`.

## Lưu ý

- Script dùng `CREATE OR ALTER VIEW`, chạy lại nhiều lần an toàn.
- Nếu database bị tạo lại hoặc seed lại từ đầu, **phải chạy lại script view** (view không được EF migration quản lý nên sẽ mất theo database cũ).
- View không phụ thuộc dữ liệu cụ thể, nên dùng được cho cả dữ liệu mô phỏng hiện tại và dữ liệu ngành sợi sau khi chuyển seed.
- Khi đổi schema (thêm/xóa cột), phải chạy lại script view.
- **Trợ lý hỏi dữ liệu (3.5):** `chat/01_readonly_login.sql` tạo login `cverp_chat_reader` chỉ có `SELECT` trên 17 view (DENY ghi/EXEC/ALTER). Không chạy tự động. Chạy tay khi triển khai, mật khẩu truyền qua biến sqlcmd `ChatReaderPassword`, rồi đặt `Chatbot__ReadOnlyConnectionString` bằng biến môi trường. Khi thêm view mới vào `ChatCatalog`, nhớ `GRANT SELECT` tương ứng.
