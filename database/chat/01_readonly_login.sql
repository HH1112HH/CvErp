/* ============================================================
   3.5 Trợ lý hỏi dữ liệu — login CHỈ ĐỌC cho ChatQueryExecutor (D050)
   - Không chạy tự động. Chạy tay khi triển khai thật, truyền mật khẩu qua biến sqlcmd
     (không lưu mật khẩu trong repo):
       sqlcmd -S .\SQLEXPRESS -E -i database\chat\01_readonly_login.sql -v ChatReaderPassword="<mật khẩu mạnh>"
   - Sau đó đặt Chatbot__ReadOnlyConnectionString (biến môi trường/user-secrets), ví dụ:
       Server=.\SQLEXPRESS;Database=CvErp;User Id=cverp_chat_reader;Password=...;TrustServerCertificate=True
   - User chỉ có quyền SELECT trên 17 view báo cáo; không đọc được bảng gốc (Items, AspNetUsers...)
     vì không được cấp quyền trực tiếp (view đọc bảng nhờ ownership chaining cùng chủ sở hữu dbo).
   ============================================================ */
USE CvErp;
GO

IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'cverp_chat_reader')
    CREATE LOGIN [cverp_chat_reader] WITH PASSWORD = N'$(ChatReaderPassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [CvErp];
GO

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'cverp_chat_reader')
    CREATE USER [cverp_chat_reader] FOR LOGIN [cverp_chat_reader] WITH DEFAULT_SCHEMA = dbo;
GO

GRANT SELECT ON dbo.vw_InventoryOnHand TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_StockMovement TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_LotExpiry TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_InventoryAbcXyz TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_ProductionOrderProgress TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_ProductionPerformance TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_OutputMonthly TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_QualityLotSpc TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_MachineOeeMonthly TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_ForecastMonthly TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_SalesRevenue TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_SalesDemandMonthly TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_MaterialCostVariance TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_ProductionCost TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_DocumentArchive TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_PurchaseOrderStatus TO [cverp_chat_reader];
GRANT SELECT ON dbo.vw_StocktakeSummary TO [cverp_chat_reader];
GO

-- Chặn tường minh mọi thao tác ghi/DDL dù sau này có ai lỡ thêm user vào role khác.
DENY INSERT, UPDATE, DELETE, EXECUTE, ALTER ON SCHEMA::dbo TO [cverp_chat_reader];
GO

PRINT N'Đã tạo login chỉ đọc cverp_chat_reader với quyền SELECT trên 17 view báo cáo.';
GO
