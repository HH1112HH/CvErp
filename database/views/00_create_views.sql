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
        -- HĐĐT 4.2 (D056): điều chỉnh giảm mang dấu âm; hóa đơn bị CQT từ chối không phát sinh;
        -- hóa đơn gốc đã có hóa đơn thay thế hiệu lực bị loại (doanh thu chuyển sang hóa đơn thay thế).
        -- Chế độ in giấy mô phỏng: Kind = 0, EInvoiceStatus = 0 nên số liệu không đổi.
        CASE WHEN i.Kind = 1 AND i.AdjustmentDirection = 2 THEN -1 ELSE 1 END * i.Subtotal    AS Subtotal,
        CASE WHEN i.Kind = 1 AND i.AdjustmentDirection = 2 THEN -1 ELSE 1 END * i.TaxAmount   AS TaxAmount,
        CASE WHEN i.Kind = 1 AND i.AdjustmentDirection = 2 THEN -1 ELSE 1 END * i.TotalAmount AS TotalAmount,
        i.CustomerId
    FROM dbo.Invoices i
    WHERE i.Status = 1
      AND i.EInvoiceStatus <> 4
      AND NOT EXISTS (
          SELECT 1 FROM dbo.Invoices r
          WHERE r.RelatedInvoiceId = i.Id AND r.Kind = 2 AND r.Status = 1 AND r.EInvoiceStatus <> 4)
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
    -- HĐĐT 4.2: hóa đơn điều chỉnh chỉ đổi doanh thu (có dấu), không cộng số lượng bán;
    -- bỏ hóa đơn bị từ chối và hóa đơn gốc đã bị thay thế (như vw_SalesRevenue).
    CAST(SUM(CASE WHEN inv.Kind = 1 THEN 0 ELSE il.Quantity END) AS decimal(18,4)) AS SoldQuantity,
    CAST(SUM(CASE WHEN inv.Kind = 1 AND inv.AdjustmentDirection = 2 THEN -il.Amount ELSE il.Amount END) AS decimal(18,4)) AS Revenue,
    COUNT(DISTINCT CASE WHEN inv.Kind <> 1 THEN inv.Id END) AS InvoiceCount,
    COUNT(DISTINCT inv.CustomerId)      AS CustomerCount
FROM dbo.Invoices inv
JOIN dbo.InvoiceLines il ON il.InvoiceId = inv.Id
LEFT JOIN dbo.Items i ON i.Id = il.ItemId
WHERE inv.Status = 1
  AND inv.EInvoiceStatus <> 4
  AND NOT EXISTS (
      SELECT 1 FROM dbo.Invoices r
      WHERE r.RelatedInvoiceId = inv.Id AND r.Kind = 2 AND r.Status = 1 AND r.EInvoiceStatus <> 4)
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
    -- Chỉ so thực tế với tháng đã kết thúc: tháng hiện tại còn dở dang nên để NULL
    -- (so sản lượng vài ngày đầu tháng với dự báo cả tháng là sai lệch giả).
    CAST(CASE WHEN f.ForecastMonth < DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1)
              THEN act.GoodQuantity END AS decimal(18,4)) AS ActualQuantity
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

/* ============================================================
   13. ABC-XYZ, reorder point và EOQ (3.2)
   - ABC theo giá trị sử dụng bình quân năm trên 24 tháng (tổng 24 tháng / 2),
     xếp Pareto RIÊNG trong từng loại vật tư (ItemType): giá trị xuất bán thành phẩm
     đã chứa giá trị NVL, gộp chung sẽ đếm hai lần và đẩy NVL xuống nhóm thấp (D045, #10)
   - XYZ theo hệ số biến động CV của nhu cầu 24 tháng
   - ROP = nhu cầu bình quân/ngày x lead time + safety stock
   - EOQ = sqrt(2 x nhu cầu năm x chi phí đặt hàng / chi phí lưu kho đơn vị);
     với thành phẩm đây là cỡ lô sản xuất (chi phí đặt hàng = chi phí chuẩn bị lô)
   - Vị thế tồn = tồn + hàng đang đặt (dòng đơn mua Approved/PartiallyReceived chưa nhận);
     ROP, lượng đề xuất và trạng thái so với vị thế tồn để không đề xuất đặt trùng (3.6, D055)
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_InventoryAbcXyz
AS
WITH Bounds AS (
    SELECT
        DATEADD(month, -24, DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1)) AS FromMonth,
        DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1) AS ToMonth
),
MonthOffsets AS (
    SELECT 0 AS Offset
    UNION ALL
    SELECT Offset + 1 FROM MonthOffsets WHERE Offset < 23
),
Periods AS (
    SELECT DATEADD(month, o.Offset, b.FromMonth) AS PeriodStart
    FROM Bounds b
    CROSS JOIN MonthOffsets o
),
Outbound AS (
    SELECT
        t.ItemId,
        DATEFROMPARTS(YEAR(t.TransactionDate), MONTH(t.TransactionDate), 1) AS PeriodStart,
        SUM(-t.Quantity)                     AS DemandQuantity,
        SUM(-t.Amount)                       AS UsageValue
    FROM dbo.InventoryTransactions t
    CROSS JOIN Bounds b
    WHERE t.TransactionDate >= b.FromMonth
      AND t.TransactionDate < b.ToMonth
      AND t.Quantity < 0
      -- Chỉ tiêu thụ thật: xuất bán (3) và cấp phát sản xuất (6).
      -- Loại TransferOut (5) và AdjustmentOut (9) vì không phải nhu cầu.
      AND t.Type IN (3, 6)
    GROUP BY t.ItemId, DATEFROMPARTS(YEAR(t.TransactionDate), MONTH(t.TransactionDate), 1)
),
Demand AS (
    SELECT
        i.Id                                AS ItemId,
        p.PeriodStart,
        ISNULL(o.DemandQuantity, 0)         AS DemandQuantity,
        DATEDIFF(day, p.PeriodStart, DATEADD(month, 1, p.PeriodStart)) AS DaysInMonth
    FROM dbo.Items i
    CROSS JOIN Periods p
    LEFT JOIN Outbound o
           ON o.ItemId = i.Id
          AND o.PeriodStart = p.PeriodStart
    WHERE i.IsActive = 1
),
Stats AS (
    SELECT
        ItemId,
        CAST(SUM(DemandQuantity) / 2.0 AS decimal(18,4)) AS AnnualDemand,
        CAST(AVG(DemandQuantity) AS decimal(18,4))       AS AvgMonthlyDemand,
        CAST(ISNULL(STDEV(DemandQuantity), 0) AS decimal(18,4)) AS MonthlyStdDev,
        CAST(SUM(DemandQuantity) / NULLIF(SUM(DaysInMonth), 0) AS decimal(18,4)) AS AvgDailyDemand,
        CAST(ISNULL(STDEV(DemandQuantity), 0) / NULLIF(SQRT(SUM(DaysInMonth) / 24.0), 0) AS decimal(18,4)) AS DailyStdDev
    FROM Demand
    GROUP BY ItemId
),
Usage AS (
    SELECT
        ItemId,
        CAST(SUM(UsageValue) / 2.0 AS decimal(18,4)) AS AnnualUsageValue
    FROM Outbound
    GROUP BY ItemId
),
OnHand AS (
    SELECT
        ItemId,
        CAST(SUM(Quantity) AS decimal(18,4)) AS OnHandQuantity,
        CAST(SUM(Amount) AS decimal(18,4))   AS StockValue
    FROM dbo.InventoryTransactions
    GROUP BY ItemId
),
OnOrder AS (
    SELECT
        l.ItemId,
        CAST(SUM(l.Quantity - l.ReceivedQuantity) AS decimal(18,4)) AS OnOrderQuantity
    FROM dbo.PurchaseOrderLines l
    JOIN dbo.PurchaseOrders po ON po.Id = l.PurchaseOrderId
    WHERE po.Status IN (2, 3)          -- Approved, PartiallyReceived
      AND l.Quantity > l.ReceivedQuantity
    GROUP BY l.ItemId
),
Base AS (
    SELECT
        i.Id                                AS ItemId,
        i.Code                              AS ItemCode,
        i.Name                              AS ItemName,
        i.Unit,
        i.Category,
        i.Type                              AS ItemType,
        i.MinStock,
        i.LeadTimeDays,
        i.OrderingCost,
        i.HoldingCostRatePct,
        ISNULL(u.AnnualUsageValue, 0)       AS AnnualUsageValue,
        ISNULL(s.AnnualDemand, 0)           AS AnnualDemand,
        ISNULL(s.AvgMonthlyDemand, 0)       AS AvgMonthlyDemand,
        ISNULL(s.MonthlyStdDev, 0)          AS MonthlyStdDev,
        ISNULL(s.AvgDailyDemand, 0)         AS AvgDailyDemand,
        ISNULL(s.DailyStdDev, 0)            AS DailyStdDev,
        ISNULL(h.OnHandQuantity, 0)         AS OnHandQuantity,
        ISNULL(h.StockValue, 0)             AS StockValue,
        ISNULL(oo.OnOrderQuantity, 0)       AS OnOrderQuantity,
        CAST(ISNULL(h.OnHandQuantity, 0) + ISNULL(oo.OnOrderQuantity, 0) AS decimal(18,4)) AS InventoryPosition,
        CAST(CASE
            WHEN ISNULL(h.OnHandQuantity, 0) <> 0 AND ISNULL(h.StockValue, 0) <> 0
                THEN h.StockValue / h.OnHandQuantity
            ELSE i.StandardCost
        END AS decimal(18,4))               AS UnitCost
    FROM dbo.Items i
    LEFT JOIN Usage u ON u.ItemId = i.Id
    LEFT JOIN Stats s ON s.ItemId = i.Id
    LEFT JOIN OnHand h ON h.ItemId = i.Id
    LEFT JOIN OnOrder oo ON oo.ItemId = i.Id
    WHERE i.IsActive = 1
),
Ranked AS (
    SELECT
        b.*,
        SUM(b.AnnualUsageValue) OVER (PARTITION BY b.ItemType) AS TotalUsageValue,
        SUM(b.AnnualUsageValue) OVER (
            PARTITION BY b.ItemType
            ORDER BY b.AnnualUsageValue DESC, b.ItemCode
            ROWS UNBOUNDED PRECEDING
        ) AS CumulativeUsageValue
    FROM Base b
),
Classified AS (
    SELECT
        r.*,
        CAST(CASE WHEN r.TotalUsageValue > 0
            THEN r.AnnualUsageValue * 100.0 / r.TotalUsageValue ELSE 0 END AS decimal(9,2)) AS ValueSharePct,
        CAST(CASE WHEN r.TotalUsageValue > 0
            THEN r.CumulativeUsageValue * 100.0 / r.TotalUsageValue ELSE 0 END AS decimal(9,2)) AS CumulativeValuePct,
        CASE
            WHEN r.TotalUsageValue <= 0 THEN 'C'
            -- Mã đứng đầu loại luôn là A: Pareto tách theo loại nên loại ít mã dễ có một mã
            -- chiếm > 80% giá trị; tính lũy kế cả chính nó sẽ đẩy mã quan trọng nhất xuống B/C.
            WHEN r.AnnualUsageValue > 0 AND r.CumulativeUsageValue = r.AnnualUsageValue THEN 'A'
            WHEN r.CumulativeUsageValue * 100.0 / r.TotalUsageValue <= 80 THEN 'A'
            WHEN r.CumulativeUsageValue * 100.0 / r.TotalUsageValue <= 95 THEN 'B'
            ELSE 'C'
        END                                 AS AbcClass,
        CAST(CASE WHEN r.AvgMonthlyDemand > 0
            THEN r.MonthlyStdDev / r.AvgMonthlyDemand ELSE 0 END AS decimal(9,4)) AS DemandCv,
        CASE
            WHEN r.AnnualDemand <= 0 OR r.AvgMonthlyDemand <= 0 THEN 'Z'
            WHEN r.MonthlyStdDev / r.AvgMonthlyDemand <= 0.25 THEN 'X'
            WHEN r.MonthlyStdDev / r.AvgMonthlyDemand <= 0.50 THEN 'Y'
            ELSE 'Z'
        END                                 AS XyzClass
    FROM Ranked r
),
Scored AS (
    SELECT
        c.*,
        c.AbcClass + c.XyzClass             AS Segment,
        CASE c.AbcClass WHEN 'A' THEN CAST(98.00 AS decimal(9,2))
                        WHEN 'B' THEN CAST(95.00 AS decimal(9,2))
                        ELSE CAST(90.00 AS decimal(9,2)) END AS ServiceLevelPct,
        CASE c.AbcClass WHEN 'A' THEN CAST(2.05 AS decimal(9,4))
                        WHEN 'B' THEN CAST(1.65 AS decimal(9,4))
                        ELSE CAST(1.28 AS decimal(9,4)) END AS ZScore
    FROM Classified c
),
WithSafety AS (
    SELECT
        s.*,
        CAST(CASE WHEN s.AnnualDemand <= 0 THEN 0
            ELSE CEILING(s.ZScore * s.DailyStdDev * SQRT(CAST(s.LeadTimeDays AS float))) END
            AS decimal(18,4))               AS SafetyStock
    FROM Scored s
),
WithRop AS (
    SELECT
        w.*,
        CAST(CASE WHEN w.AnnualDemand <= 0 THEN w.MinStock
            WHEN CEILING(w.AvgDailyDemand * w.LeadTimeDays + w.SafetyStock) < w.MinStock THEN w.MinStock
            ELSE CEILING(w.AvgDailyDemand * w.LeadTimeDays + w.SafetyStock) END
            AS decimal(18,4))               AS ReorderPoint,
        CAST(CASE WHEN w.AnnualDemand > 0 AND w.UnitCost > 0 AND w.OrderingCost > 0 AND w.HoldingCostRatePct > 0
            THEN CEILING(SQRT(2.0 * w.AnnualDemand * w.OrderingCost / (w.UnitCost * w.HoldingCostRatePct / 100.0)))
            ELSE 0 END AS decimal(18,4))    AS EconomicOrderQty
    FROM WithSafety w
)
SELECT
    ItemId,
    ItemCode,
    ItemName,
    Unit,
    Category,
    ItemType,
    LeadTimeDays,
    OrderingCost,
    HoldingCostRatePct,
    AbcClass,
    XyzClass,
    Segment,
    AnnualUsageValue,
    ValueSharePct,
    CumulativeValuePct,
    AnnualDemand,
    AvgMonthlyDemand,
    DemandCv,
    OnHandQuantity,
    StockValue,
    UnitCost,
    ServiceLevelPct,
    ZScore,
    SafetyStock,
    ReorderPoint,
    EconomicOrderQty,
    CAST(CASE WHEN ReorderPoint > InventoryPosition
        THEN ReorderPoint - InventoryPosition ELSE 0 END AS decimal(18,4)) AS ReorderGap,
    CAST(CASE WHEN AnnualDemand > 0 AND InventoryPosition < ReorderPoint
        THEN CASE WHEN CEILING(ReorderPoint - InventoryPosition) > EconomicOrderQty
                  THEN CEILING(ReorderPoint - InventoryPosition) ELSE EconomicOrderQty END
        ELSE 0 END AS decimal(18,4)) AS SuggestedOrderQty,
    CAST(CASE WHEN AvgDailyDemand > 0
        THEN OnHandQuantity / AvgDailyDemand ELSE NULL END AS decimal(18,1)) AS DaysOfCover,
    CASE
        WHEN AnnualDemand <= 0 THEN N'Không phát sinh'
        WHEN InventoryPosition < ReorderPoint AND OnHandQuantity <= 0 THEN N'Hết hàng'
        -- Thành phẩm bổ sung bằng lệnh sản xuất, không phải đơn mua.
        WHEN InventoryPosition < ReorderPoint AND ItemType = 2 THEN N'Cần sản xuất'
        WHEN InventoryPosition < ReorderPoint THEN N'Cần đặt hàng'
        -- Đơn mua đang về đã đưa vị thế tồn lên trên ROP.
        WHEN OnOrderQuantity > 0 THEN N'Đang về hàng'
        WHEN InventoryPosition < ReorderPoint + EconomicOrderQty THEN N'Theo dõi'
        ELSE N'Đủ tồn'
    END                                 AS PolicyStatus,
    CAST(CASE WHEN AnnualDemand > 0 AND InventoryPosition < ReorderPoint
        THEN CASE WHEN CEILING(ReorderPoint - InventoryPosition) > EconomicOrderQty
                  THEN CEILING(ReorderPoint - InventoryPosition) ELSE EconomicOrderQty END * UnitCost
        ELSE 0 END AS decimal(18,4)) AS SuggestedOrderValue,
    OnOrderQuantity,
    InventoryPosition
FROM WithRop;
GO

/* ============================================================
   14. SPC chất lượng — p-chart theo lô (3.3, D047)
   - Mỗi lệnh sản xuất hoàn thành = 1 lô; n = sản lượng tốt + lỗi (kg), p = lỗi / n
   - Cửa sổ: 24 tháng trọn + tháng hiện tại, theo ngày nhập thành phẩm
   - Giới hạn Laney p′ riêng từng sản phẩm. n tính bằng kg (hàng chục nghìn) nên
     σ_p nhị thức chỉ ~0,05% và p-chart cổ điển báo gần như mọi lô ngoài kiểm soát
     (biến động giữa các lô lớn hơn nhiều mức nhị thức). Laney chuẩn hóa
     z_i = (p_i − p̄)/σ_pi, ước lượng σ_z = MR̄(z)/1,128 rồi nới giới hạn:
     UCL/LCL = p̄ ± 3·σ_pi·σ_z (kẹp trong [0, 1])
   - Chỉ tính giới hạn khi sản phẩm có ≥ 20 lô trong cửa sổ (Phase I); ít hơn
     thì trạng thái 'Chưa đủ lô'
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_QualityLotSpc
AS
WITH Bounds AS (
    SELECT DATEADD(month, -24, DATEFROMPARTS(YEAR(GETDATE()), MONTH(GETDATE()), 1)) AS FromDate
),
Lots AS (
    SELECT
        o.Id                                AS ProductionOrderId,
        o.OrderNo,
        o.FinishedGoodItemId                AS ItemId,
        MAX(po.OutputDate)                  AS OutputDate,
        SUM(po.GoodQuantity)                AS GoodQuantity,
        SUM(po.DefectQuantity)              AS DefectQuantity,
        MAX(l.LotNumber)                    AS LotNumber
    FROM dbo.ProductionOutputs po
    JOIN dbo.ProductionOrders o ON o.Id = po.ProductionOrderId
    LEFT JOIN dbo.ItemLots l ON l.Id = po.LotId
    CROSS JOIN Bounds b
    WHERE o.Status = 4                      -- Completed
      AND po.OutputDate >= b.FromDate
    GROUP BY o.Id, o.OrderNo, o.FinishedGoodItemId
    HAVING SUM(po.GoodQuantity + po.DefectQuantity) > 0
),
Center AS (
    SELECT
        ItemId,
        COUNT(*)                            AS LotCount,
        CAST(SUM(DefectQuantity) AS float)
            / CAST(SUM(GoodQuantity + DefectQuantity) AS float) AS PBar
    FROM Lots
    GROUP BY ItemId
),
Scored AS (
    SELECT
        l.ProductionOrderId, l.OrderNo, l.ItemId, l.OutputDate, l.GoodQuantity, l.DefectQuantity, l.LotNumber,
        c.LotCount,
        c.PBar,
        CAST(l.DefectQuantity AS float) / CAST(l.GoodQuantity + l.DefectQuantity AS float) AS P,
        SQRT(c.PBar * (1 - c.PBar) / CAST(l.GoodQuantity + l.DefectQuantity AS float)) AS SigmaP,
        ROW_NUMBER() OVER (PARTITION BY l.ItemId ORDER BY l.OutputDate, l.ProductionOrderId) AS LotSeq
    FROM Lots l
    JOIN Center c ON c.ItemId = l.ItemId
),
Standardized AS (
    SELECT s.*,
        CASE WHEN s.SigmaP > 0 THEN (s.P - s.PBar) / s.SigmaP ELSE 0 END AS Z
    FROM Scored s
),
MovingRange AS (
    SELECT z.*,
        ABS(z.Z - LAG(z.Z) OVER (PARTITION BY z.ItemId ORDER BY z.LotSeq)) AS MR
    FROM Standardized z
),
Dispersion AS (
    SELECT ItemId, AVG(MR) / 1.128 AS SigmaZ     -- AVG bỏ qua MR NULL của lô đầu tiên
    FROM MovingRange
    GROUP BY ItemId
),
Limits AS (
    SELECT m.*, d.SigmaZ,
        CASE WHEN m.LotCount >= 20 AND d.SigmaZ IS NOT NULL THEN
            CASE WHEN m.PBar + 3 * m.SigmaP * d.SigmaZ > 1 THEN 1 ELSE m.PBar + 3 * m.SigmaP * d.SigmaZ END
        END AS Ucl,
        CASE WHEN m.LotCount >= 20 AND d.SigmaZ IS NOT NULL THEN
            CASE WHEN m.PBar - 3 * m.SigmaP * d.SigmaZ < 0 THEN 0 ELSE m.PBar - 3 * m.SigmaP * d.SigmaZ END
        END AS Lcl
    FROM MovingRange m
    JOIN Dispersion d ON d.ItemId = m.ItemId
)
SELECT
    x.ProductionOrderId,
    x.OrderNo,
    x.LotNumber,
    x.ItemId,
    i.Code                                  AS ProductCode,
    i.Name                                  AS ProductName,
    i.Unit,
    x.OutputDate,
    CAST(x.GoodQuantity AS decimal(18,4))   AS GoodQuantity,
    CAST(x.DefectQuantity AS decimal(18,4)) AS DefectQuantity,
    CAST(x.GoodQuantity + x.DefectQuantity AS decimal(18,4)) AS InspectedQuantity,
    CAST(x.P * 100 AS decimal(18,4))        AS DefectRatePct,
    CAST(x.LotSeq AS int)                   AS LotSeq,
    x.LotCount,
    CAST(x.PBar * 100 AS decimal(18,4))     AS CenterLinePct,
    CAST(x.SigmaZ AS decimal(18,4))         AS SigmaZ,
    CAST(x.Z AS decimal(18,4))              AS ZScore,
    CAST(x.Ucl * 100 AS decimal(18,4))      AS UclPct,
    CAST(x.Lcl * 100 AS decimal(18,4))      AS LclPct,
    CAST(CASE
        WHEN x.Ucl IS NULL THEN N'Chưa đủ lô'
        WHEN x.P > x.Ucl + 1e-9 THEN N'Vượt UCL'      -- dung sai tránh nhiễu dấu phẩy động khi σ_z = 0
        WHEN x.P < x.Lcl - 1e-9 THEN N'Dưới LCL'
        ELSE N'Trong kiểm soát'
    END AS nvarchar(30))                    AS SpcStatus
FROM Limits x
JOIN dbo.Items i ON i.Id = x.ItemId;
GO

/* ============================================================
   15. OEE thiết bị theo máy × tháng × ca (3.4, D049)
   - Nguồn: nhật ký ca MachineShiftLogs + MachineStops (phút dừng theo nguyên nhân)
   - Run = kế hoạch − dừng; lý tưởng = Run/60 × công suất định mức (bản chụp lúc ghi)
   - Availability = Run/kế hoạch; Performance = sản lượng/lý tưởng;
     Quality = (sản lượng − phế phẩm)/sản lượng; OEE = A × P × Q
   - Cột tổng để gộp tiếp (cộng tổng rồi mới chia), cột % để xem nhanh trong Power BI
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_MachineOeeMonthly
AS
WITH StopTotals AS (
    SELECT
        s.MachineShiftLogId,
        SUM(s.Minutes) AS StopMinutes,
        SUM(CASE WHEN s.Reason = 1 THEN s.Minutes ELSE 0 END) AS BreakdownMinutes,
        SUM(CASE WHEN s.Reason = 2 THEN s.Minutes ELSE 0 END) AS ChangeoverMinutes,
        SUM(CASE WHEN s.Reason = 3 THEN s.Minutes ELSE 0 END) AS MaterialShortageMinutes,
        SUM(CASE WHEN s.Reason = 4 THEN s.Minutes ELSE 0 END) AS PowerOutageMinutes,
        SUM(CASE WHEN s.Reason = 5 THEN s.Minutes ELSE 0 END) AS CleaningMinutes,
        SUM(CASE WHEN s.Reason NOT IN (1, 2, 3, 4, 5) THEN s.Minutes ELSE 0 END) AS OtherMinutes
    FROM dbo.MachineStops s
    GROUP BY s.MachineShiftLogId
),
Shifts AS (
    SELECT
        l.MachineId,
        DATEFROMPARTS(YEAR(l.LogDate), MONTH(l.LogDate), 1) AS MonthStart,
        l.Shift,
        l.PlannedMinutes,
        ISNULL(st.StopMinutes, 0) AS StopMinutes,
        ISNULL(st.BreakdownMinutes, 0) AS BreakdownMinutes,
        ISNULL(st.ChangeoverMinutes, 0) AS ChangeoverMinutes,
        ISNULL(st.MaterialShortageMinutes, 0) AS MaterialShortageMinutes,
        ISNULL(st.PowerOutageMinutes, 0) AS PowerOutageMinutes,
        ISNULL(st.CleaningMinutes, 0) AS CleaningMinutes,
        ISNULL(st.OtherMinutes, 0) AS OtherMinutes,
        l.OutputQuantity,
        l.DefectQuantity,
        CAST(CASE WHEN l.PlannedMinutes > ISNULL(st.StopMinutes, 0)
                  THEN l.PlannedMinutes - ISNULL(st.StopMinutes, 0) ELSE 0 END AS decimal(18, 4))
            / 60 * l.RatedOutputPerHour AS IdealOutputQuantity
    FROM dbo.MachineShiftLogs l
    LEFT JOIN StopTotals st ON st.MachineShiftLogId = l.Id
),
Monthly AS (
    SELECT
        MachineId, MonthStart, Shift,
        COUNT(*) AS ShiftCount,
        SUM(PlannedMinutes) AS PlannedMinutes,
        SUM(StopMinutes) AS StopMinutes,
        SUM(BreakdownMinutes) AS BreakdownMinutes,
        SUM(ChangeoverMinutes) AS ChangeoverMinutes,
        SUM(MaterialShortageMinutes) AS MaterialShortageMinutes,
        SUM(PowerOutageMinutes) AS PowerOutageMinutes,
        SUM(CleaningMinutes) AS CleaningMinutes,
        SUM(OtherMinutes) AS OtherMinutes,
        SUM(OutputQuantity) AS OutputQuantity,
        SUM(DefectQuantity) AS DefectQuantity,
        SUM(IdealOutputQuantity) AS IdealOutputQuantity
    FROM Shifts
    GROUP BY MachineId, MonthStart, Shift
),
Rates AS (
    SELECT
        mo.*,
        CASE WHEN mo.PlannedMinutes > mo.StopMinutes THEN mo.PlannedMinutes - mo.StopMinutes ELSE 0 END AS RunMinutes,
        CAST(CASE WHEN mo.PlannedMinutes > 0
                  THEN CAST(CASE WHEN mo.PlannedMinutes > mo.StopMinutes THEN mo.PlannedMinutes - mo.StopMinutes ELSE 0 END AS decimal(18, 6))
                       / mo.PlannedMinutes
                  ELSE 0 END AS decimal(18, 6)) AS A,
        CAST(CASE WHEN mo.IdealOutputQuantity > 0 THEN mo.OutputQuantity / mo.IdealOutputQuantity ELSE 0 END AS decimal(18, 6)) AS P,
        CAST(CASE WHEN mo.OutputQuantity > 0 THEN (mo.OutputQuantity - mo.DefectQuantity) / mo.OutputQuantity ELSE 0 END AS decimal(18, 6)) AS Q
    FROM Monthly mo
)
SELECT
    m.Id AS MachineId,
    m.Code AS MachineCode,
    m.Name AS MachineName,
    m.Area,
    r.MonthStart,
    YEAR(r.MonthStart) AS [Year],
    MONTH(r.MonthStart) AS [Month],
    r.Shift,
    r.ShiftCount,
    r.PlannedMinutes,
    r.StopMinutes,
    r.RunMinutes,
    r.BreakdownMinutes,
    r.ChangeoverMinutes,
    r.MaterialShortageMinutes,
    r.PowerOutageMinutes,
    r.CleaningMinutes,
    r.OtherMinutes,
    CAST(r.OutputQuantity AS decimal(18, 4)) AS OutputQuantity,
    CAST(r.DefectQuantity AS decimal(18, 4)) AS DefectQuantity,
    CAST(r.OutputQuantity - r.DefectQuantity AS decimal(18, 4)) AS GoodQuantity,
    CAST(r.IdealOutputQuantity AS decimal(18, 4)) AS IdealOutputQuantity,
    CAST(r.A * 100 AS decimal(18, 4)) AS AvailabilityPct,
    CAST(r.P * 100 AS decimal(18, 4)) AS PerformancePct,
    CAST(r.Q * 100 AS decimal(18, 4)) AS QualityPct,
    CAST(r.A * r.P * r.Q * 100 AS decimal(18, 4)) AS OeePct
FROM Rates r
JOIN dbo.Machines m ON m.Id = r.MachineId;
GO

/* ============================================================
   16. Tiến độ đơn mua hàng (3.6, D053)
   - Một dòng / đơn mua: số đặt, đã nhận (phiếu nhập đã ghi sổ), còn lại, % nhận
   - IsOverdue: quá ngày dự kiến mà đơn còn đang chờ nhận (Approved/PartiallyReceived)
   - Status: 0 Nháp, 1 Chờ duyệt, 2 Đã duyệt, 3 Đang nhận, 4 Đã nhận đủ, 5 Đã đóng, 6 Đã hủy
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_PurchaseOrderStatus
AS
WITH Totals AS (
    SELECT
        l.PurchaseOrderId,
        COUNT(*)                                        AS LineCount,
        CAST(SUM(l.Quantity) AS decimal(18,4))          AS OrderedQuantity,
        CAST(SUM(l.ReceivedQuantity) AS decimal(18,4))  AS ReceivedQuantity,
        CAST(SUM(l.ReceivedQuantity * l.UnitCost) AS decimal(18,4)) AS ReceivedAmount
    FROM dbo.PurchaseOrderLines l
    GROUP BY l.PurchaseOrderId
)
SELECT
    po.Id                                   AS PurchaseOrderId,
    po.OrderNo,
    po.OrderDate,
    po.ExpectedDate,
    DATEFROMPARTS(YEAR(po.OrderDate), MONTH(po.OrderDate), 1) AS OrderMonth,
    s.Code                                  AS SupplierCode,
    s.Name                                  AS SupplierName,
    w.Code                                  AS WarehouseCode,
    w.Name                                  AS WarehouseName,
    po.Status,
    CASE po.Status
        WHEN 0 THEN N'Nháp'
        WHEN 1 THEN N'Chờ duyệt'
        WHEN 2 THEN N'Đã duyệt'
        WHEN 3 THEN N'Đang nhận hàng'
        WHEN 4 THEN N'Đã nhận đủ'
        WHEN 5 THEN N'Đã đóng'
        ELSE N'Đã hủy'
    END                                     AS StatusName,
    ISNULL(t.LineCount, 0)                  AS LineCount,
    ISNULL(t.OrderedQuantity, 0)            AS OrderedQuantity,
    ISNULL(t.ReceivedQuantity, 0)           AS ReceivedQuantity,
    CAST(CASE WHEN po.Status IN (2, 3)
        THEN ISNULL(t.OrderedQuantity, 0) - ISNULL(t.ReceivedQuantity, 0) ELSE 0 END AS decimal(18,4)) AS OpenQuantity,
    CAST(CASE WHEN ISNULL(t.OrderedQuantity, 0) > 0
        THEN ISNULL(t.ReceivedQuantity, 0) * 100.0 / t.OrderedQuantity ELSE 0 END AS decimal(9,2)) AS ReceivedPct,
    po.TotalAmount,
    ISNULL(t.ReceivedAmount, 0)             AS ReceivedAmount,
    po.ApprovalAmount,
    CAST(CASE WHEN po.Status IN (2, 3) AND po.ExpectedDate IS NOT NULL
              AND po.ExpectedDate < CAST(GETDATE() AS date) THEN 1 ELSE 0 END AS bit) AS IsOverdue
FROM dbo.PurchaseOrders po
JOIN dbo.Suppliers s ON s.Id = po.SupplierId
JOIN dbo.Warehouses w ON w.Id = po.WarehouseId
LEFT JOIN Totals t ON t.PurchaseOrderId = po.Id;
GO

/* ============================================================
   17. Tổng hợp kiểm kê theo tháng × kho (3.7, D054)
   - Chỉ phiếu đã ghi sổ (Status = 3); số liệu dòng là giá trị đã dùng lúc ghi sổ
     (tồn sổ tính lại tại mốc, giá vốn bình quân lúc ghi sổ)
   - AccuracyPct: tỷ lệ dòng (vật tư × lô) đếm khớp sổ
   ============================================================ */
CREATE OR ALTER VIEW dbo.vw_StocktakeSummary
AS
SELECT
    DATEFROMPARTS(YEAR(s.StocktakeDate), MONTH(s.StocktakeDate), 1) AS StocktakeMonth,
    w.Code                                  AS WarehouseCode,
    w.Name                                  AS WarehouseName,
    COUNT(DISTINCT s.Id)                    AS StocktakeCount,
    COUNT(l.Id)                             AS LineCount,
    SUM(CASE WHEN l.Difference <> 0 THEN 1 ELSE 0 END) AS DiffLineCount,
    CAST(SUM(CASE WHEN l.Difference > 0 THEN l.Difference ELSE 0 END) AS decimal(18,4)) AS IncreaseQuantity,
    CAST(SUM(CASE WHEN l.Difference < 0 THEN -l.Difference ELSE 0 END) AS decimal(18,4)) AS DecreaseQuantity,
    CAST(SUM(CASE WHEN l.Difference > 0 THEN l.Difference * l.UnitCost ELSE 0 END) AS decimal(18,4)) AS IncreaseValue,
    CAST(SUM(CASE WHEN l.Difference < 0 THEN -l.Difference * l.UnitCost ELSE 0 END) AS decimal(18,4)) AS DecreaseValue,
    CAST(SUM(l.Difference * l.UnitCost) AS decimal(18,4)) AS NetValue,
    CAST(CASE WHEN COUNT(l.Id) > 0
        THEN SUM(CASE WHEN l.Difference = 0 THEN 1 ELSE 0 END) * 100.0 / COUNT(l.Id) ELSE 100 END AS decimal(9,2)) AS AccuracyPct
FROM dbo.Stocktakes s
JOIN dbo.Warehouses w ON w.Id = s.WarehouseId
JOIN dbo.StocktakeLines l ON l.StocktakeId = s.Id
WHERE s.Status = 3
GROUP BY DATEFROMPARTS(YEAR(s.StocktakeDate), MONTH(s.StocktakeDate), 1), w.Code, w.Name;
GO

PRINT N'Đã tạo 17 view báo cáo: vw_InventoryOnHand, vw_ProductionPerformance, vw_MaterialCostVariance, vw_ProductionOrderProgress, vw_StockMovement, vw_OutputMonthly, vw_LotExpiry, vw_ProductionCost, vw_DocumentArchive, vw_SalesRevenue, vw_SalesDemandMonthly, vw_ForecastMonthly, vw_InventoryAbcXyz, vw_QualityLotSpc, vw_MachineOeeMonthly, vw_PurchaseOrderStatus, vw_StocktakeSummary';
GO