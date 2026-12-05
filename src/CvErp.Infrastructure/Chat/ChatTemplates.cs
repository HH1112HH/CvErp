namespace CvErp.Infrastructure.Chat;

/// <summary>
/// Bộ câu hỏi mẫu offline (từ khóa đã bỏ dấu). SQL chỉ đọc view báo cáo và vẫn đi qua cổng kiểm tra +
/// phân quyền như SQL do LLM sinh. Đây cũng là bộ đánh giá tối thiểu khi cắm provider LLM (DoD 3.5).
/// </summary>
public static class ChatTemplates
{
    private const string CurrentMonth = "DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1)";

    public static IReadOnlyList<ChatTemplate> All { get; } = new List<ChatTemplate>
    {
        new("low-stock", "Vật tư nào đang dưới định mức tồn kho?",
            new[] { "duoi dinh muc", "ton thap", "thieu hang", "dinh muc ton" },
            """
            SELECT ItemCode AS [Mã vật tư], ItemName AS [Tên vật tư], Unit AS [ĐVT], MinStock AS [Định mức tối thiểu],
                   SUM(OnHandQuantity) AS [Tổng tồn]
            FROM dbo.vw_InventoryOnHand
            WHERE IsBelowMinStock = 1
            GROUP BY ItemCode, ItemName, Unit, MinStock
            ORDER BY ItemCode
            """,
            "Tổng tồn toàn hệ thống của vật tư có cờ dưới định mức (vw_InventoryOnHand)."),
        new("reorder", "Vật tư nào cần đặt hàng vì dưới điểm đặt hàng (ROP)?",
            new[] { "dat hang", "diem dat hang", "rop", "can mua", "can dat" },
            """
            SELECT ItemCode AS [Mã vật tư], ItemName AS [Tên vật tư], OnHandQuantity AS [Tồn], ReorderPoint AS [ROP],
                   SuggestedOrderQty AS [Đề xuất đặt], SuggestedOrderValue AS [Giá trị đề xuất]
            FROM dbo.vw_InventoryAbcXyz
            WHERE OnHandQuantity < ReorderPoint
            ORDER BY SuggestedOrderValue DESC
            """,
            "Vật tư có tồn thấp hơn điểm đặt hàng theo chính sách ABC-XYZ (vw_InventoryAbcXyz)."),
        new("lot-expiry", "Lô nào đã quá hạn hoặc sắp hết hạn sử dụng?",
            new[] { "het han", "qua han su dung", "han su dung", "sap het han" },
            """
            SELECT LotNumber AS [Số lô], ItemCode AS [Mã vật tư], WarehouseCode AS [Kho], ExpiryDate AS [Hạn dùng],
                   DaysToExpiry AS [Số ngày còn lại], OnHandQuantity AS [Tồn]
            FROM dbo.vw_LotExpiry
            WHERE (IsExpired = 1 OR IsExpiringSoon = 1) AND OnHandQuantity > 0
            ORDER BY ExpiryDate
            """,
            "Lô còn tồn đã quá hạn hoặc sắp hết hạn (vw_LotExpiry)."),
        new("monthly-output", "Sản lượng tháng trước của từng sản phẩm là bao nhiêu?",
            new[] { "san luong", "thang truoc", "san xuat duoc" },
            $"""
            SELECT ProductCode AS [Mã SP], ProductName AS [Sản phẩm], GoodQuantity AS [SL tốt], DefectQuantity AS [SL lỗi],
                   DefectRatePct AS [Tỷ lệ lỗi %]
            FROM dbo.vw_OutputMonthly
            WHERE PeriodStart = DATEADD(month, -1, {CurrentMonth})
            ORDER BY GoodQuantity DESC
            """,
            "Sản lượng tốt/lỗi của tháng liền trước theo sản phẩm (vw_OutputMonthly)."),
        new("forecast", "Dự báo sản lượng các tháng tới thế nào?",
            new[] { "du bao", "thang toi", "forecast" },
            """
            SELECT ForecastMonth AS [Tháng], SUM(ForecastQuantity) AS [Dự báo], SUM(LowerBound) AS [Cận dưới 80%],
                   SUM(UpperBound) AS [Cận trên 80%]
            FROM dbo.vw_ForecastMonthly
            GROUP BY ForecastMonth
            ORDER BY ForecastMonth
            """,
            "Tổng dự báo 5 sản phẩm của lần chạy SARIMA mới nhất (vw_ForecastMonthly)."),
        new("quality-ucl", "Lô sản xuất nào vượt giới hạn kiểm soát chất lượng (UCL)?",
            new[] { "ucl", "vuot gioi han", "gioi han kiem soat", "chat luong", "spc" },
            """
            SELECT OutputDate AS [Ngày], ProductCode AS [Mã SP], OrderNo AS [Lệnh], LotNumber AS [Lô],
                   DefectRatePct AS [Tỷ lệ lỗi %], UclPct AS [UCL %]
            FROM dbo.vw_QualityLotSpc
            WHERE SpcStatus = N'Vượt UCL'
            ORDER BY OutputDate DESC
            """,
            "Lô có tỷ lệ lỗi vượt UCL Laney p′ (vw_QualityLotSpc)."),
        new("machine-oee", "OEE của từng máy trong 3 tháng gần nhất?",
            new[] { "oee", "hieu suat may", "hieu suat thiet bi", "dung may" },
            $"""
            SELECT MachineCode AS [Máy], MachineName AS [Tên máy],
                   CAST(100.0 * SUM(RunMinutes) / NULLIF(SUM(PlannedMinutes), 0)
                        * SUM(OutputQuantity) / NULLIF(SUM(IdealOutputQuantity), 0)
                        * SUM(GoodQuantity) / NULLIF(SUM(OutputQuantity), 0) AS decimal(9, 2)) AS [OEE %],
                   CAST(SUM(StopMinutes) / 60.0 AS decimal(12, 1)) AS [Giờ dừng]
            FROM dbo.vw_MachineOeeMonthly
            WHERE MonthStart >= DATEADD(month, -2, {CurrentMonth})
            GROUP BY MachineCode, MachineName
            ORDER BY [OEE %]
            """,
            "OEE gộp bằng tổng (A × P × Q) 3 tháng gần nhất theo máy (vw_MachineOeeMonthly)."),
        new("open-orders", "Lệnh sản xuất nào chưa hoàn thành và tiến độ ra sao?",
            new[] { "lenh san xuat", "tien do", "tre han", "chua hoan thanh" },
            """
            SELECT OrderNo AS [Lệnh], ProductCode AS [Mã SP], StatusName AS [Trạng thái], PlannedQuantity AS [KH],
                   ActualQuantity AS [Thực tế], ProgressPct AS [Tiến độ %], DueDate AS [Hạn], IsOverdue AS [Trễ hạn]
            FROM dbo.vw_ProductionOrderProgress
            WHERE CompletedAt IS NULL
            ORDER BY DueDate
            """,
            "Lệnh chưa hoàn thành, tiến độ và cờ trễ hạn (vw_ProductionOrderProgress)."),
        new("revenue", "Doanh thu 12 tháng gần nhất theo tháng?",
            new[] { "doanh thu", "doanh so", "revenue" },
            """
            SELECT TOP (12) RevenueMonth AS [Tháng], SUM(InvoiceCount) AS [Số hóa đơn], SUM(Subtotal) AS [Chưa thuế],
                   SUM(TotalAmount) AS [Tổng thanh toán]
            FROM dbo.vw_SalesRevenue
            GROUP BY RevenueMonth
            ORDER BY RevenueMonth DESC
            """,
            "Doanh thu theo tháng từ hóa đơn (vw_SalesRevenue)."),
        new("cost-variance", "Lệnh sản xuất nào vượt chi phí vật tư nhiều nhất?",
            new[] { "chenh lech", "vuot chi phi", "chi phi vat tu", "vuot dinh muc chi phi" },
            """
            SELECT TOP (10) OrderNo AS [Lệnh], ProductCode AS [Mã SP], StandardMaterialCost AS [Định mức],
                   ActualMaterialCost AS [Thực tế], VarianceAmount AS [Chênh lệch], VariancePct AS [Chênh lệch %]
            FROM dbo.vw_MaterialCostVariance
            ORDER BY VarianceAmount DESC
            """,
            "10 lệnh chênh lệch chi phí vật tư lớn nhất — chỉ Quản lý/Admin (vw_MaterialCostVariance).")
    };
}
