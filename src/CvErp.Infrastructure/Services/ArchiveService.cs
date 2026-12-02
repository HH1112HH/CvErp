using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Một dòng trong kho lưu trữ đối chiếu chứng từ.</summary>
public class ArchiveRow
{
    public AttachmentDocumentType DocumentType { get; set; }
    public int DocumentId { get; set; }
    public string DocumentNo { get; set; } = string.Empty;
    public string KindLabel { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; }
    public int StatusCode { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public string? WarehouseName { get; set; }
    public string? PartnerName { get; set; }
    public decimal TotalAmount { get; set; }
    public int AttachmentCount { get; set; }
    public bool HasSignatureScan { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ArchiveFilter
{
    /// <summary>stock | material | production | sales | invoice | null (tất cả).</summary>
    public string? Type { get; set; }
    public int? Year { get; set; }
    public int? Status { get; set; }
    public bool? HasSignatureScan { get; set; }
    public string? Search { get; set; }
}

public class ArchiveResult
{
    public List<ArchiveRow> Rows { get; set; } = new();
    public int TotalCount { get; set; }
    public int ScannedCount { get; set; }
    public decimal TotalAmount { get; set; }
}

/// <summary>
/// Tra cứu chứng từ theo loại/năm/trạng thái/bản scan phục vụ đối chiếu hằng năm.
/// Dữ liệu đọc trực tiếp từ bảng nghiệp vụ; view <c>vw_DocumentArchive</c>
/// dùng cho báo cáo/Power BI.
/// </summary>
public class ArchiveService
{
    private readonly AppDbContext _db;

    public ArchiveService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<ArchiveResult> QueryAsync(ArchiveFilter filter, int page, int pageSize)
    {
        var all = await LoadRowsAsync(filter);
        var filtered = all.AsEnumerable();

        if (filter.HasSignatureScan is not null)
        {
            filtered = filtered.Where(x => x.HasSignatureScan == filter.HasSignatureScan.Value);
        }

        var rows = filtered
            .OrderByDescending(x => x.DocumentDate)
            .ThenByDescending(x => x.DocumentId)
            .ToList();

        var result = new ArchiveResult
        {
            TotalCount = rows.Count,
            ScannedCount = rows.Count(x => x.HasSignatureScan),
            TotalAmount = rows.Sum(x => x.TotalAmount),
            Rows = rows.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToList()
        };
        return result;
    }

    public async Task<List<ArchiveRow>> ExportAsync(ArchiveFilter filter)
    {
        var all = await LoadRowsAsync(filter);
        var query = all.AsEnumerable();
        if (filter.HasSignatureScan is not null)
        {
            query = query.Where(x => x.HasSignatureScan == filter.HasSignatureScan.Value);
        }

        return query.OrderByDescending(x => x.DocumentDate).ThenByDescending(x => x.DocumentId).ToList();
    }

    public async Task<List<int>> GetYearsAsync()
    {
        var stockYears = await _db.StockDocuments.AsNoTracking()
            .Select(x => x.DocumentDate.Year).Distinct().ToListAsync();
        var issueYears = await _db.MaterialIssues.AsNoTracking()
            .Select(x => x.IssueDate.Year).Distinct().ToListAsync();
        var orderYears = await _db.ProductionOrders.AsNoTracking()
            .Select(x => x.StartDate.Year).Distinct().ToListAsync();
        var salesYears = await _db.SalesOrders.AsNoTracking()
            .Select(x => x.OrderDate.Year).Distinct().ToListAsync();
        var invoiceYears = await _db.Invoices.AsNoTracking()
            .Select(x => x.InvoiceDate.Year).Distinct().ToListAsync();

        return stockYears.Concat(issueYears).Concat(orderYears).Concat(salesYears).Concat(invoiceYears)
            .Append(DateTime.Today.Year)
            .Distinct()
            .OrderByDescending(x => x)
            .ToList();
    }

    private async Task<List<ArchiveRow>> LoadRowsAsync(ArchiveFilter filter)
    {
        var rows = new List<ArchiveRow>();
        var includeStock = string.IsNullOrWhiteSpace(filter.Type) || filter.Type == "stock";
        var includeMaterial = string.IsNullOrWhiteSpace(filter.Type) || filter.Type == "material";
        var includeProduction = string.IsNullOrWhiteSpace(filter.Type) || filter.Type == "production";
        var includeSales = string.IsNullOrWhiteSpace(filter.Type) || filter.Type == "sales";
        var includeInvoice = string.IsNullOrWhiteSpace(filter.Type) || filter.Type == "invoice";
        var search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();

        if (includeStock)
        {
            var query = _db.StockDocuments.AsNoTracking()
                .Include(x => x.Warehouse)
                .Include(x => x.DestinationWarehouse)
                .Include(x => x.Supplier)
                .AsQueryable();

            if (filter.Year is not null)
            {
                query = query.Where(x => x.DocumentDate.Year == filter.Year);
            }

            if (filter.Status is not null)
            {
                query = query.Where(x => (int)x.Status == filter.Status);
            }

            if (search is not null)
            {
                query = query.Where(x => x.DocumentNo.Contains(search) || (x.Note != null && x.Note.Contains(search)));
            }

            var documents = await query.ToListAsync();
            rows.AddRange(documents.Select(x => new ArchiveRow
            {
                DocumentType = AttachmentDocumentType.StockDocument,
                DocumentId = x.Id,
                DocumentNo = x.DocumentNo,
                KindLabel = x.Type switch
                {
                    StockDocumentType.Receipt => "Nhập kho",
                    StockDocumentType.Issue => "Xuất kho",
                    StockDocumentType.Transfer => "Điều chuyển kho",
                    _ => "Chứng từ kho"
                },
                DocumentDate = x.DocumentDate,
                StatusCode = (int)x.Status,
                StatusLabel = StatusText(x.Status),
                WarehouseName = x.Warehouse?.Name,
                PartnerName = x.Supplier?.Name ?? x.DestinationWarehouse?.Name,
                TotalAmount = x.TotalAmount,
                CreatedAt = x.CreatedAt
            }));
        }

        if (includeMaterial)
        {
            var query = _db.MaterialIssues.AsNoTracking()
                .Include(x => x.Warehouse)
                .Include(x => x.ProductionOrder)
                .AsQueryable();

            if (filter.Year is not null)
            {
                query = query.Where(x => x.IssueDate.Year == filter.Year);
            }

            if (filter.Status is not null)
            {
                query = query.Where(x => (int)x.Status == filter.Status);
            }

            if (search is not null)
            {
                query = query.Where(x => x.IssueNo.Contains(search) || (x.Note != null && x.Note.Contains(search)));
            }

            var issues = await query.ToListAsync();
            rows.AddRange(issues.Select(x => new ArchiveRow
            {
                DocumentType = AttachmentDocumentType.MaterialIssue,
                DocumentId = x.Id,
                DocumentNo = x.IssueNo,
                KindLabel = "Cấp phát vật tư",
                DocumentDate = x.IssueDate,
                StatusCode = (int)x.Status,
                StatusLabel = StatusText(x.Status),
                WarehouseName = x.Warehouse?.Name,
                PartnerName = x.ProductionOrder?.OrderNo,
                TotalAmount = x.TotalAmount,
                CreatedAt = x.CreatedAt
            }));
        }

        if (includeProduction)
        {
            var query = _db.ProductionOrders.AsNoTracking()
                .Include(x => x.FinishedGoodItem)
                .Include(x => x.OutputWarehouse)
                .AsQueryable();

            if (filter.Year is not null)
            {
                query = query.Where(x => x.StartDate.Year == filter.Year);
            }

            if (filter.Status is not null)
            {
                query = query.Where(x => (int)x.Status == filter.Status);
            }

            if (search is not null)
            {
                query = query.Where(x => x.OrderNo.Contains(search) || (x.Note != null && x.Note.Contains(search)));
            }

            var orders = await query.ToListAsync();
            rows.AddRange(orders.Select(x => new ArchiveRow
            {
                DocumentType = AttachmentDocumentType.ProductionOrder,
                DocumentId = x.Id,
                DocumentNo = x.OrderNo,
                KindLabel = "Lệnh sản xuất",
                DocumentDate = x.StartDate,
                StatusCode = (int)x.Status,
                StatusLabel = ProductionStatusText(x.Status),
                WarehouseName = x.OutputWarehouse?.Name,
                PartnerName = x.FinishedGoodItem?.Name,
                TotalAmount = x.ActualTotalCost != 0 ? x.ActualTotalCost : x.StandardMaterialCost,
                CreatedAt = x.CreatedAt
            }));
        }

        if (includeSales)
        {
            var query = _db.SalesOrders.AsNoTracking()
                .Include(x => x.Customer)
                .Include(x => x.Warehouse)
                .AsQueryable();

            if (filter.Year is not null)
            {
                query = query.Where(x => x.OrderDate.Year == filter.Year);
            }

            if (filter.Status is not null)
            {
                query = query.Where(x => (int)x.Status == filter.Status);
            }

            if (search is not null)
            {
                query = query.Where(x => x.OrderNo.Contains(search)
                                         || (x.Customer != null && x.Customer.Name.Contains(search))
                                         || (x.Note != null && x.Note.Contains(search)));
            }

            var orders = await query.ToListAsync();
            rows.AddRange(orders.Select(x => new ArchiveRow
            {
                DocumentType = AttachmentDocumentType.SalesOrder,
                DocumentId = x.Id,
                DocumentNo = x.OrderNo,
                KindLabel = "Đơn bán hàng",
                DocumentDate = x.OrderDate,
                StatusCode = (int)x.Status,
                StatusLabel = SalesStatusText(x.Status),
                WarehouseName = x.Warehouse?.Name,
                PartnerName = x.Customer?.Name,
                TotalAmount = x.GrandTotal,
                CreatedAt = x.CreatedAt
            }));
        }

        if (includeInvoice)
        {
            var query = _db.Invoices.AsNoTracking()
                .Include(x => x.Customer)
                .Include(x => x.SalesOrder)
                .AsQueryable();

            if (filter.Year is not null)
            {
                query = query.Where(x => x.InvoiceDate.Year == filter.Year);
            }

            if (filter.Status is not null)
            {
                query = query.Where(x => (int)x.Status == filter.Status);
            }

            if (search is not null)
            {
                query = query.Where(x => x.InvoiceNo.Contains(search)
                                         || x.BuyerName.Contains(search)
                                         || (x.SalesOrder != null && x.SalesOrder.OrderNo.Contains(search)));
            }

            var invoices = await query.ToListAsync();
            rows.AddRange(invoices.Select(x => new ArchiveRow
            {
                DocumentType = AttachmentDocumentType.Invoice,
                DocumentId = x.Id,
                DocumentNo = x.InvoiceNo,
                KindLabel = x.Type == InvoiceType.Vat ? "Hóa đơn GTGT" : "Hóa đơn bán hàng",
                DocumentDate = x.InvoiceDate,
                StatusCode = (int)x.Status,
                StatusLabel = InvoiceStatusText(x.Status),
                PartnerName = x.BuyerName,
                TotalAmount = x.TotalAmount,
                CreatedAt = x.IssuedAt
            }));
        }

        await AttachAttachmentStatsAsync(rows);
        return rows;
    }

    private async Task AttachAttachmentStatsAsync(List<ArchiveRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var stockIds = rows.Where(x => x.DocumentType == AttachmentDocumentType.StockDocument)
            .Select(x => x.DocumentId).ToList();
        var issueIds = rows.Where(x => x.DocumentType == AttachmentDocumentType.MaterialIssue)
            .Select(x => x.DocumentId).ToList();
        var orderIds = rows.Where(x => x.DocumentType == AttachmentDocumentType.ProductionOrder)
            .Select(x => x.DocumentId).ToList();
        var salesIds = rows.Where(x => x.DocumentType == AttachmentDocumentType.SalesOrder)
            .Select(x => x.DocumentId).ToList();
        var invoiceIds = rows.Where(x => x.DocumentType == AttachmentDocumentType.Invoice)
            .Select(x => x.DocumentId).ToList();

        var attachments = await _db.DocumentAttachments.AsNoTracking()
            .Where(x =>
                (x.DocumentType == AttachmentDocumentType.StockDocument && stockIds.Contains(x.DocumentId))
                || (x.DocumentType == AttachmentDocumentType.MaterialIssue && issueIds.Contains(x.DocumentId))
                || (x.DocumentType == AttachmentDocumentType.ProductionOrder && orderIds.Contains(x.DocumentId))
                || (x.DocumentType == AttachmentDocumentType.SalesOrder && salesIds.Contains(x.DocumentId))
                || (x.DocumentType == AttachmentDocumentType.Invoice && invoiceIds.Contains(x.DocumentId)))
            .Select(x => new { x.DocumentType, x.DocumentId, x.IsSignatureScan })
            .ToListAsync();

        var stats = attachments
            .GroupBy(x => (x.DocumentType, x.DocumentId))
            .ToDictionary(x => x.Key, x => new
            {
                Count = x.Count(),
                HasScan = x.Any(a => a.IsSignatureScan)
            });

        foreach (var row in rows)
        {
            if (stats.TryGetValue((row.DocumentType, row.DocumentId), out var stat))
            {
                row.AttachmentCount = stat.Count;
                row.HasSignatureScan = stat.HasScan;
            }
        }
    }

    private static string StatusText(DocumentStatus status) => status switch
    {
        DocumentStatus.Draft => "Nháp",
        DocumentStatus.Submitted => "Chờ duyệt",
        DocumentStatus.Approved => "Đã duyệt",
        DocumentStatus.Posted => "Đã ghi sổ",
        DocumentStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    private static string ProductionStatusText(ProductionOrderStatus status) => status switch
    {
        ProductionOrderStatus.Draft => "Nháp",
        ProductionOrderStatus.Submitted => "Chờ duyệt",
        ProductionOrderStatus.Approved => "Đã duyệt",
        ProductionOrderStatus.InProgress => "Đang sản xuất",
        ProductionOrderStatus.Completed => "Hoàn thành",
        ProductionOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    private static string SalesStatusText(SalesOrderStatus status) => status switch
    {
        SalesOrderStatus.Draft => "Nháp",
        SalesOrderStatus.Confirmed => "Đã xác nhận",
        SalesOrderStatus.Invoiced => "Đã xuất hóa đơn",
        SalesOrderStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };

    private static string InvoiceStatusText(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "Đã phát hành",
        InvoiceStatus.Cancelled => "Đã hủy",
        _ => status.ToString()
    };
}
