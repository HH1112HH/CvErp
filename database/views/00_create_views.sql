/*
    CvErp — Bộ view báo cáo quản trị
    Chạy: sqlcmd -S .\SQLEXPRESS -E -C -i database\views\00_create_views.sql
    Yêu cầu: database CvErp đã được tạo bằng EF migration (dotnet ef database update).
*/

USE CvErp;
GO

/* ============================================================
   1. Tồn kho hiện tại theo vật tư và kho
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_InventoryOnHand
AS
SELECT
    i.Id                                AS ItemId,
    i.Code                              AS ItemCode,
    i.Name                              AS ItemName,
    i.Unit,
    i.Category,
    CASE i.Type WHEN 1 THEN N'Nguyên vật liệu' WHEN 2 THEN N'Thành phẩm' ELSE N'Khác' END AS ItemTypeName,
    i.MinStock,
    i.StandardCost,
    w.Id                                AS WarehouseId,
    w.Code                              AS WarehouseCode,
    w.Name                              AS WarehouseName,
    ISNULL(SUM(t.Quantity), 0)          AS OnHandQuantity,
    ISNULL(SUM(t.Amount), 0)            AS StockValue,
    CASE
        WHEN ISNULL(SUM(t.Quantity), 0) <> 0
            THEN SUM(t.Amount) / SUM(t.Quantity)
        ELSE i.StandardCost
    END                                 AS AvgUnitCost,
    CASE
        -- Cảnh báo theo TỔNG tồn toàn hệ thống (khớp dashboard và báo cáo LowStock),
        -- không so từng kho: một vật tư có thể nằm rải ở nhiều kho.
        WHEN ISNULL((
            SELECT SUM(t2.Quantity)
            FROM dbo.InventoryTransactions t2
            WHERE t2.ItemId = i.Id
        ), 0) < i.MinStock THEN 1
        ELSE 0
    END                                 AS IsBelowMinStock
FROM dbo.Items i
CROSS JOIN dbo.Warehouses w
LEFT JOIN dbo.InventoryTransactions t
       ON t.ItemId = i.Id
      AND t.WarehouseId = w.Id
WHERE i.IsActive = 1
  AND w.IsActive = 1
GROUP BY
    i.Id, i.Code, i.Name, i.Unit, i.Category, i.Type, i.MinStock, i.StandardCost,
    w.Id, w.Code, w.Name;
GO

/* ============================================================
   2. Hiệu suất lệnh sản xuất: kế hoạch vs thực tế, tỷ lệ lỗi
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_ProductionPerformance
AS
SELECT
    po.Id                               AS ProductionOrderId,
    po.OrderNo,
    po.Status                           AS StatusCode,
    CASE po.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đang sản xuất'
        WHEN 4 THEN N'Hoàn thành'
        WHEN 5 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END                                 AS StatusName,
    i.Id                                AS ProductItemId,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    i.Unit,
    i.Category,
    b.Code                              AS BomCode,
    b.Version                           AS BomVersion,
    po.PlannedQuantity,
    po.ActualQuantity,
    po.DefectQuantity,
    CAST(
        CASE WHEN po.PlannedQuantity > 0
             THEN po.ActualQuantity * 100.0 / po.PlannedQuantity
             ELSE 0 END
        AS decimal(9,2))                AS CompletionRatePct,
    CAST(
        CASE WHEN po.ActualQuantity + po.DefectQuantity > 0
             THEN po.DefectQuantity * 100.0 / (po.ActualQuantity + po.DefectQuantity)
             ELSE 0 END
        AS decimal(9,2))                AS DefectRatePct,
    po.StandardMaterialCost,
    po.ActualMaterialCost,
    po.ActualMaterialCost - po.StandardMaterialCost AS MaterialCostVarianceAmount,
    CAST(
        CASE WHEN po.StandardMaterialCost > 0
             THEN (po.ActualMaterialCost - po.StandardMaterialCost) * 100.0 / po.StandardMaterialCost
             ELSE 0 END
        AS decimal(9,2))                AS MaterialCostVariancePct,
    po.StartDate,
    po.DueDate,
    CONVERT(varchar(7), po.DueDate, 126) AS DueMonth,
    po.CompletedAt
FROM dbo.ProductionOrders po
JOIN dbo.Items i ON i.Id = po.FinishedGoodItemId
JOIN dbo.Boms  b ON b.Id = po.BomId;
GO

/* ============================================================
   3. Chênh lệch chi phí nguyên vật liệu định mức vs thực tế
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_MaterialCostVariance
AS
SELECT
    po.Id                               AS ProductionOrderId,
    po.OrderNo,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    po.PlannedQuantity,
    po.ActualQuantity,
    po.StandardMaterialCost,
    po.ActualMaterialCost,
    po.ActualMaterialCost - po.StandardMaterialCost AS VarianceAmount,
    CAST(
        CASE WHEN po.StandardMaterialCost > 0
             THEN (po.ActualMaterialCost - po.StandardMaterialCost) * 100.0 / po.StandardMaterialCost
             ELSE 0 END
        AS decimal(9,2))                AS VariancePct,
    CASE
        WHEN po.StandardMaterialCost = 0 THEN N'Chưa có định mức'
        WHEN po.ActualMaterialCost > po.StandardMaterialCost THEN N'Vượt định mức'
        WHEN po.ActualMaterialCost < po.StandardMaterialCost THEN N'Tiết kiệm'
        ELSE N'Đúng định mức'
    END                                 AS VarianceStatus,
    CAST(
        CASE WHEN po.ActualQuantity > 0
             THEN po.ActualMaterialCost / po.ActualQuantity
             ELSE 0 END
        AS decimal(18,4))               AS ActualMaterialCostPerUnit,
    po.StartDate,
    po.DueDate,
    CONVERT(varchar(7), po.DueDate, 126) AS DueMonth,
    po.CompletedAt
FROM dbo.ProductionOrders po
JOIN dbo.Items i ON i.Id = po.FinishedGoodItemId
WHERE po.Status <> 5;
GO

/* ============================================================
   4. Tiến độ lệnh sản xuất và cảnh báo trễ hạn
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_ProductionOrderProgress
AS
SELECT
    po.Id                               AS ProductionOrderId,
    po.OrderNo,
    po.Status                           AS StatusCode,
    CASE po.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đang sản xuất'
        WHEN 4 THEN N'Hoàn thành'
        WHEN 5 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END                                 AS StatusName,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    po.PlannedQuantity,
    po.ActualQuantity,
    CAST(
        CASE WHEN po.PlannedQuantity > 0
             THEN po.ActualQuantity * 100.0 / po.PlannedQuantity
             ELSE 0 END
        AS decimal(9,2))                AS ProgressPct,
    po.StartDate,
    po.DueDate,
    po.CompletedAt,
    CAST(GETDATE() AS date)             AS Today,
    DATEDIFF(day, po.DueDate, CAST(GETDATE() AS date)) AS DaysPastDue,
    CASE
        WHEN po.Status = 4 THEN 0
        WHEN po.Status = 5 THEN 0
        WHEN po.DueDate < CAST(GETDATE() AS date) THEN 1
        ELSE 0
    END                                 AS IsOverdue
FROM dbo.ProductionOrders po
JOIN dbo.Items i ON i.Id = po.FinishedGoodItemId;
GO

/* ============================================================
   5. Nhập — xuất — tồn theo tháng, vật tư và kho
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_StockMovement
AS
WITH Monthly AS (
    SELECT
        i.Id                            AS ItemId,
        i.Code                          AS ItemCode,
        i.Name                          AS ItemName,
        i.Unit,
        w.Id                            AS WarehouseId,
        w.Code                          AS WarehouseCode,
        w.Name                          AS WarehouseName,
        DATEFROMPARTS(YEAR(t.TransactionDate), MONTH(t.TransactionDate), 1) AS PeriodStart,
        SUM(CASE WHEN t.Quantity > 0 THEN t.Quantity ELSE 0 END)  AS ReceiptQuantity,
        SUM(CASE WHEN t.Quantity < 0 THEN -t.Quantity ELSE 0 END) AS IssueQuantity,
        SUM(t.Quantity)                 AS NetQuantity,
        SUM(t.Amount)                   AS NetValue
    FROM dbo.InventoryTransactions t
    JOIN dbo.Items i      ON i.Id = t.ItemId
    JOIN dbo.Warehouses w ON w.Id = t.WarehouseId
    GROUP BY
        i.Id, i.Code, i.Name, i.Unit,
        w.Id, w.Code, w.Name,
        DATEFROMPARTS(YEAR(t.TransactionDate), MONTH(t.TransactionDate), 1)
)
SELECT
    ItemId, ItemCode, ItemName, Unit,
    WarehouseId, WarehouseCode, WarehouseName,
    PeriodStart,
    CONVERT(varchar(7), PeriodStart, 126) AS PeriodLabel,
    ReceiptQuantity,
    IssueQuantity,
    NetQuantity,
    NetValue,
    SUM(NetQuantity) OVER (
        PARTITION BY ItemId, WarehouseId
        ORDER BY PeriodStart
        ROWS UNBOUNDED PRECEDING
    )                                   AS ClosingQuantity
FROM Monthly;
GO

/* ============================================================
   6. Sản lượng theo tháng, sản phẩm và dòng hàng
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_OutputMonthly
AS
SELECT
    DATEFROMPARTS(YEAR(o.OutputDate), MONTH(o.OutputDate), 1) AS PeriodStart,
    CONVERT(varchar(7), o.OutputDate, 126) AS PeriodLabel,
    i.Id                                AS ItemId,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    i.Category,
    i.Unit,
    SUM(o.GoodQuantity)                 AS GoodQuantity,
    SUM(o.DefectQuantity)               AS DefectQuantity,
    SUM(o.GoodQuantity + o.DefectQuantity) AS TotalQuantity,
    CAST(
        CASE WHEN SUM(o.GoodQuantity + o.DefectQuantity) > 0
             THEN SUM(o.DefectQuantity) * 100.0 / SUM(o.GoodQuantity + o.DefectQuantity)
             ELSE 0 END
        AS decimal(9,2))                AS DefectRatePct,
    SUM(o.TotalCost)                    AS TotalCost,
    CAST(
        CASE WHEN SUM(o.GoodQuantity) > 0
             THEN SUM(o.TotalCost) / SUM(o.GoodQuantity)
             ELSE 0 END
        AS decimal(18,4))               AS UnitCost
FROM dbo.ProductionOutputs o
JOIN dbo.ProductionOrders po ON po.Id = o.ProductionOrderId
JOIN dbo.Items i             ON i.Id = po.FinishedGoodItemId
GROUP BY
    DATEFROMPARTS(YEAR(o.OutputDate), MONTH(o.OutputDate), 1),
    CONVERT(varchar(7), o.OutputDate, 126),
    i.Id, i.Code, i.Name, i.Category, i.Unit;
GO

/* ============================================================
   7. Tồn theo lô và trạng thái hạn sử dụng (FEFO)
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_LotExpiry
AS
SELECT
    l.Id                                AS LotId,
    l.LotNumber,
    i.Id                                AS ItemId,
    i.Code                              AS ItemCode,
    i.Name                              AS ItemName,
    i.Unit,
    w.Id                                AS WarehouseId,
    w.Code                              AS WarehouseCode,
    w.Name                              AS WarehouseName,
    l.ManufacturingDate,
    l.ReceivedDate,
    l.ExpiryDate,
    SUM(t.Quantity)                     AS OnHandQuantity,
    CAST(SUM(t.Amount) AS decimal(18,4)) AS StockValue,
    CASE
        WHEN l.ExpiryDate IS NULL THEN NULL
        ELSE DATEDIFF(day, CAST(GETDATE() AS date), l.ExpiryDate)
    END                                 AS DaysToExpiry,
    CASE
        WHEN l.ExpiryDate IS NOT NULL AND l.ExpiryDate < CAST(GETDATE() AS date) THEN 1
        ELSE 0
    END                                 AS IsExpired,
    CASE
        WHEN l.ExpiryDate IS NOT NULL
             AND l.ExpiryDate >= CAST(GETDATE() AS date)
             AND DATEDIFF(day, CAST(GETDATE() AS date), l.ExpiryDate) <= 30 THEN 1
        ELSE 0
    END                                 AS IsExpiringSoon
FROM dbo.ItemLots l
JOIN dbo.Items i              ON i.Id = l.ItemId
JOIN dbo.InventoryTransactions t ON t.LotId = l.Id
JOIN dbo.Warehouses w         ON w.Id = t.WarehouseId
GROUP BY
    l.Id, l.LotNumber,
    i.Id, i.Code, i.Name, i.Unit,
    w.Id, w.Code, w.Name,
    l.ManufacturingDate, l.ReceivedDate, l.ExpiryDate
HAVING SUM(t.Quantity) <> 0;
GO

/* ============================================================
   8. Giá thành đầy đủ: NVL + nhân công + khấu hao + chi phí chung
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_ProductionCost
AS
WITH CostByOrder AS (
    SELECT
        ProductionOrderId,
        SUM(CASE WHEN Category = 1 THEN Amount ELSE 0 END) AS LaborCost,
        SUM(CASE WHEN Category = 2 THEN Amount ELSE 0 END) AS DepreciationCost,
        SUM(CASE WHEN Category = 3 THEN Amount ELSE 0 END) AS OverheadCost
    FROM dbo.ProductionCosts
    GROUP BY ProductionOrderId
)
SELECT
    po.Id                               AS ProductionOrderId,
    po.OrderNo,
    po.Status                           AS StatusCode,
    CASE po.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đang sản xuất'
        WHEN 4 THEN N'Hoàn thành'
        WHEN 5 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END                                 AS StatusName,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    i.Unit,
    po.PlannedQuantity,
    po.ActualQuantity,
    po.DefectQuantity,
    po.StandardMaterialCost,
    po.ActualMaterialCost,
    ISNULL(c.LaborCost, 0)              AS ActualLaborCost,
    ISNULL(c.DepreciationCost, 0)       AS ActualDepreciationCost,
    ISNULL(c.OverheadCost, 0)           AS ActualOverheadCost,
    po.ActualMaterialCost
        + ISNULL(c.LaborCost, 0)
        + ISNULL(c.DepreciationCost, 0)
        + ISNULL(c.OverheadCost, 0)     AS ActualTotalCost,
    CAST(
        CASE WHEN po.ActualQuantity > 0
             THEN (po.ActualMaterialCost
                   + ISNULL(c.LaborCost, 0)
                   + ISNULL(c.DepreciationCost, 0)
                   + ISNULL(c.OverheadCost, 0)) / po.ActualQuantity
             ELSE 0 END
        AS decimal(18,4))               AS ActualUnitCost,
    po.StartDate,
    po.DueDate,
    CONVERT(varchar(7), po.DueDate, 126) AS DueMonth,
    po.CompletedAt
FROM dbo.ProductionOrders po
JOIN dbo.Items i ON i.Id = po.FinishedGoodItemId
LEFT JOIN CostByOrder c ON c.ProductionOrderId = po.Id
WHERE po.Status <> 5;
GO

/* ============================================================
   9. Lưu trữ đối chiếu chứng từ + bản scan ký
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_DocumentArchive
AS
SELECT
    'STOCK'                             AS DocumentType,
    d.Id                                AS DocumentId,
    d.DocumentNo,
    d.DocumentDate,
    d.Status                            AS StatusCode,
    CASE d.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đã ghi sổ'
        WHEN 4 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END                                 AS StatusName,
    w.Name                              AS WarehouseName,
    ISNULL(s.Name, dw.Name)             AS PartnerName,
    d.TotalAmount,
    (SELECT COUNT(*) FROM dbo.DocumentAttachments a
     WHERE a.DocumentType = 1 AND a.DocumentId = d.Id) AS AttachmentCount,
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.DocumentAttachments a
                           WHERE a.DocumentType = 1 AND a.DocumentId = d.Id AND a.IsSignatureScan = 1)
              THEN 1 ELSE 0 END AS bit) AS HasSignatureScan,
    d.CreatedAt
FROM dbo.StockDocuments d
JOIN dbo.Warehouses w  ON w.Id = d.WarehouseId
LEFT JOIN dbo.Suppliers s ON s.Id = d.SupplierId
LEFT JOIN dbo.Warehouses dw ON dw.Id = d.DestinationWarehouseId

UNION ALL

SELECT
    'MATERIAL',
    mi.Id,
    mi.IssueNo,
    mi.IssueDate,
    mi.Status,
    CASE mi.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đã ghi sổ'
        WHEN 4 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END,
    w.Name,
    po.OrderNo,
    mi.TotalAmount,
    (SELECT COUNT(*) FROM dbo.DocumentAttachments a
     WHERE a.DocumentType = 2 AND a.DocumentId = mi.Id),
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.DocumentAttachments a
                           WHERE a.DocumentType = 2 AND a.DocumentId = mi.Id AND a.IsSignatureScan = 1)
              THEN 1 ELSE 0 END AS bit),
    mi.CreatedAt
FROM dbo.MaterialIssues mi
JOIN dbo.Warehouses w ON w.Id = mi.WarehouseId
JOIN dbo.ProductionOrders po ON po.Id = mi.ProductionOrderId

UNION ALL

SELECT
    'PRODUCTION',
    po.Id,
    po.OrderNo,
    po.StartDate,
    po.Status,
    CASE po.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đang sản xuất'
        WHEN 4 THEN N'Hoàn thành'
        WHEN 5 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END,
    w.Name,
    i.Name,
    po.ActualTotalCost,
    (SELECT COUNT(*) FROM dbo.DocumentAttachments a
     WHERE a.DocumentType = 3 AND a.DocumentId = po.Id),
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.DocumentAttachments a
                           WHERE a.DocumentType = 3 AND a.DocumentId = po.Id AND a.IsSignatureScan = 1)
              THEN 1 ELSE 0 END AS bit),
    po.CreatedAt
FROM dbo.ProductionOrders po
JOIN dbo.Items i ON i.Id = po.FinishedGoodItemId
JOIN dbo.Warehouses w ON w.Id = po.OutputWarehouseId

UNION ALL

SELECT
    'SALES',
    so.Id,
    so.OrderNo,
    so.OrderDate,
    so.Status,
    CASE so.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Đã xác nhận'
        WHEN 2 THEN N'Đã xuất hóa đơn'
        WHEN 3 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END,
    w.Name,
    c.Name,
    so.GrandTotal,
    (SELECT COUNT(*) FROM dbo.DocumentAttachments a
     WHERE a.DocumentType = 4 AND a.DocumentId = so.Id),
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.DocumentAttachments a
                           WHERE a.DocumentType = 4 AND a.DocumentId = so.Id AND a.IsSignatureScan = 1)
              THEN 1 ELSE 0 END AS bit),
    so.CreatedAt
FROM dbo.SalesOrders so
JOIN dbo.Customers c ON c.Id = so.CustomerId
JOIN dbo.Warehouses w ON w.Id = so.WarehouseId

UNION ALL

SELECT
    'INVOICE',
    inv.Id,
    inv.InvoiceNo,
    inv.InvoiceDate,
    inv.Status,
    CASE inv.Status
        WHEN 1 THEN N'Đã phát hành'
        WHEN 2 THEN N'Đã hủy'
        ELSE N'Không xác định'
    END,
    NULL,
    inv.BuyerName,
    inv.TotalAmount,
    (SELECT COUNT(*) FROM dbo.DocumentAttachments a
     WHERE a.DocumentType = 5 AND a.DocumentId = inv.Id),
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.DocumentAttachments a
                           WHERE a.DocumentType = 5 AND a.DocumentId = inv.Id AND a.IsSignatureScan = 1)
              THEN 1 ELSE 0 END AS bit),
    inv.IssuedAt
FROM dbo.Invoices inv;
GO

/* ============================================================
   10. Doanh thu bán hàng theo tháng và series hóa đơn
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_SalesRevenue
AS
WITH Issued AS (
    SELECT
        YEAR(i.InvoiceDate)             AS RevenueYear,
        MONTH(i.InvoiceDate)            AS RevenueMonthNo,
        CONVERT(varchar(7), i.InvoiceDate, 126) AS RevenueMonth,
        i.Series,
        i.Subtotal,
        i.TaxAmount,
        i.TotalAmount,
        i.CustomerId
    FROM dbo.Invoices i
    WHERE i.Status = 1
),
Cancelled AS (
    SELECT
        YEAR(i.InvoiceDate)             AS RevenueYear,
        MONTH(i.InvoiceDate)            AS RevenueMonthNo,
        i.Series,
        COUNT(*)                        AS CancelledInvoiceCount
    FROM dbo.Invoices i
    WHERE i.Status = 2
    GROUP BY YEAR(i.InvoiceDate), MONTH(i.InvoiceDate), i.Series
)
SELECT
    x.RevenueMonth,
    x.RevenueYear,
    x.RevenueMonthNo,
    x.Series,
    COUNT(*)                            AS InvoiceCount,
    COUNT(DISTINCT x.CustomerId)        AS CustomerCount,
    CAST(SUM(x.Subtotal) AS decimal(18,4)) AS Subtotal,
    CAST(SUM(x.TaxAmount) AS decimal(18,4)) AS TaxAmount,
    CAST(SUM(x.TotalAmount) AS decimal(18,4)) AS TotalAmount,
    ISNULL(MAX(c.CancelledInvoiceCount), 0) AS CancelledInvoiceCount
FROM Issued x
LEFT JOIN Cancelled c
    ON c.RevenueYear = x.RevenueYear
   AND c.RevenueMonthNo = x.RevenueMonthNo
   AND c.Series = x.Series
GROUP BY x.RevenueMonth, x.RevenueYear, x.RevenueMonthNo, x.Series;
GO

/* ============================================================
   11. Nhu cầu bán hàng theo tháng và sản phẩm (đầu vào dự báo 3.1)
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_SalesDemandMonthly
AS
SELECT
    YEAR(inv.InvoiceDate)               AS DemandYear,
    MONTH(inv.InvoiceDate)              AS DemandMonthNo,
    CONVERT(varchar(7), inv.InvoiceDate, 126) AS DemandMonth,
    il.ItemId,
    il.ItemCode,
    il.ItemName,
    i.Category,
    il.Unit,
    CAST(SUM(il.Quantity) AS decimal(18,4)) AS SoldQuantity,
    CAST(SUM(il.Amount) AS decimal(18,4))   AS Revenue,
    COUNT(DISTINCT inv.Id)              AS InvoiceCount,
    COUNT(DISTINCT inv.CustomerId)      AS CustomerCount
FROM dbo.Invoices inv
JOIN dbo.InvoiceLines il ON il.InvoiceId = inv.Id
LEFT JOIN dbo.Items i ON i.Id = il.ItemId
WHERE inv.Status = 1
GROUP BY
    YEAR(inv.InvoiceDate),
    MONTH(inv.InvoiceDate),
    CONVERT(varchar(7), inv.InvoiceDate, 126),
    il.ItemId, il.ItemCode, il.ItemName, i.Category, il.Unit;
GO

/* ============================================================
   12. Dự báo sản lượng theo tháng (3.1) — lần chạy mới nhất
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_ForecastMonthly
AS
SELECT
    r.Id                                AS ForecastRunId,
    r.Model,
    r.TrainedAt,
    r.TrainFrom,
    r.TrainTo,
    r.HorizonMonths,
    r.HoldoutMonths,
    r.Mae                               AS RunMae,
    r.Mape                              AS RunMape,
    r.Rmse                              AS RunRmse,
    i.Id                                AS ItemId,
    i.Code                              AS ProductCode,
    i.Name                              AS ProductName,
    i.Unit,
    f.ForecastMonth,
    f.ForecastQuantity,
    f.LowerBound,
    f.UpperBound,
    f.Mae                               AS ProductMae,
    f.Mape                              AS ProductMape,
    CAST(act.GoodQuantity AS decimal(18,4)) AS ActualQuantity
FROM dbo.ForecastResults f
JOIN dbo.ForecastRuns r ON r.Id = f.ForecastRunId
JOIN dbo.Items i ON i.Id = f.ItemId
OUTER APPLY (
    SELECT SUM(po.GoodQuantity) AS GoodQuantity
    FROM dbo.ProductionOutputs po
    JOIN dbo.ProductionOrders o ON o.Id = po.ProductionOrderId
    WHERE o.FinishedGoodItemId = f.ItemId
      AND po.OutputDate >= f.ForecastMonth
      AND po.OutputDate < DATEADD(month, 1, f.ForecastMonth)
) act
WHERE r.Id = (SELECT MAX(Id) FROM dbo.ForecastRuns);
GO

PRINT N'Đã tạo 12 view báo cáo: vw_InventoryOnHand, vw_ProductionPerformance, vw_MaterialCostVariance, vw_ProductionOrderProgress, vw_StockMovement, vw_OutputMonthly, vw_LotExpiry, vw_ProductionCost, vw_DocumentArchive, vw_SalesRevenue, vw_SalesDemandMonthly, vw_ForecastMonthly';
GO