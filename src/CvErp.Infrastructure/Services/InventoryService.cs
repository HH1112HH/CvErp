using System.Data;
using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public class InventoryService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly InventoryCostingService _costing;
    private readonly InventoryQueryService _inventoryQuery;
    private readonly ApprovalLimitPolicy _limits;
    private readonly PurchaseReceiptPolicy _purchaseReceipts;
    private readonly StocktakeFreezePolicy _stocktakeFreeze;

    public InventoryService(AppDbContext db, AuditService audit, InventoryCostingService costing,
        InventoryQueryService inventoryQuery, ApprovalLimitPolicy limits, PurchaseReceiptPolicy purchaseReceipts,
        StocktakeFreezePolicy stocktakeFreeze)
    {
        _stocktakeFreeze = stocktakeFreeze;
        _db = db;
        _audit = audit;
        _costing = costing;
        _inventoryQuery = inventoryQuery;
        _limits = limits;
        _purchaseReceipts = purchaseReceipts;
    }

    public async Task PostStockDocumentAsync(int documentId, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        // Khóa đơn mua TRƯỚC khi quét dòng phiếu (Serializable giữ khóa khoảng): cùng thứ tự khóa với
        // lập phiếu nhập từ đơn, tránh deadlock khi hai thao tác chạy song song trên cùng một đơn.
        var purchaseOrderId = await _db.StockDocuments.Where(x => x.Id == documentId)
            .Select(x => x.PurchaseOrderId).FirstOrDefaultAsync();
        if (purchaseOrderId is not null)
        {
            await _purchaseReceipts.LockOrderAsync(purchaseOrderId.Value);
        }

        var document = await _db.StockDocuments
            .Include(x => x.Lines)
            .ThenInclude(x => x.Item)
            .Include(x => x.Lines)
            .ThenInclude(x => x.Lot)
            .FirstOrDefaultAsync(x => x.Id == documentId)
            ?? throw new BusinessRuleException("Không tìm thấy chứng từ kho.");

        if (document.Status != DocumentStatus.Approved)
        {
            throw new BusinessRuleException("Chỉ chứng từ đã duyệt mới được ghi sổ.");
        }

        PostingPeriodPolicy.EnsurePostable(document.DocumentDate, $"chứng từ {document.DocumentNo}");
        await _stocktakeFreeze.EnsureNotFrozenAsync(
            new[] { document.WarehouseId, document.DestinationWarehouseId ?? document.WarehouseId },
            document.DocumentDate, $"chứng từ {document.DocumentNo}");

        if (document.Lines.Count == 0)
        {
            throw new BusinessRuleException("Chứng từ không có dòng vật tư.");
        }

        if (document.Type == StockDocumentType.Transfer)
        {
            if (document.DestinationWarehouseId is null)
            {
                throw new BusinessRuleException("Phiếu điều chuyển chưa chọn kho nhận.");
            }

            if (document.DestinationWarehouseId == document.WarehouseId)
            {
                throw new BusinessRuleException("Kho nhận phải khác kho xuất.");
            }
        }

        var lines = document.Lines;
        ValidateLotLines(lines);

        // Phiếu nhập từ đơn mua: kiểm tra lại phần còn lại dưới khóa đơn rồi cộng số đã nhận (D055).
        var purchaseOrder = await _purchaseReceipts.EnsureReceiptMatchesOrderAsync(document);
        if (purchaseOrder is not null)
        {
            PurchaseReceiptPolicy.ApplyPostedReceipt(purchaseOrder, document);
        }

        // Xuất kho / điều chuyển dùng giá vốn bình quân di động của kho nguồn
        // (hết tồn thì đơn giá chuẩn), không tin đơn giá người dùng đã nhập.
        var issueCosts = document.Type == StockDocumentType.Receipt
            ? new Dictionary<int, decimal>()
            : await _costing.GetIssueUnitCostsAsync(document.WarehouseId,
                lines.Select(x => (x.ItemId, x.Item?.StandardCost ?? 0m)));

        foreach (var line in lines)
        {
            if (line.Quantity <= 0)
            {
                throw new BusinessRuleException($"Số lượng của vật tư {line.Item?.Name} phải lớn hơn 0.");
            }

            if (document.Type != StockDocumentType.Receipt)
            {
                line.UnitCost = issueCosts[line.ItemId];
            }
            else if (line.UnitCost <= 0)
            {
                line.UnitCost = line.Item?.StandardCost ?? 0;
            }

            line.Amount = decimal.Round(line.Quantity * line.UnitCost, 4);
        }

        var approvedAmount = document.TotalAmount;
        document.TotalAmount = lines.Sum(x => x.Amount);
        if (document.Type != StockDocumentType.Receipt)
        {
            // Chỉ phiếu xuất/điều chuyển bị định giá lại; phiếu nhập giữ đơn giá mua đã duyệt.
            await EnsureRevaluedWithinApproverLimitAsync(document.ApprovedById, approvedAmount,
                document.TotalAmount, $"chứng từ {document.DocumentNo}");
        }

        if (document.Type is StockDocumentType.Issue or StockDocumentType.Transfer)
        {
            await EnsureStockAvailableAsync(document.WarehouseId, lines
                .GroupBy(x => x.ItemId)
                .Select(g => new StockDemand(g.Key, g.Sum(x => x.Quantity), g.First().Item?.Name ?? $"#{g.Key}")),
                document.DocumentDate);
            await EnsureLotStockAvailableAsync(document.WarehouseId, lines, document.DocumentDate);
        }

        var now = DateTime.UtcNow;
        foreach (var line in lines)
        {
            if (document.Type == StockDocumentType.Receipt)
            {
                AddTransaction(document, line, document.WarehouseId, line.Quantity, InventoryTransactionType.GoodsReceipt, user.UserId, now);
            }
            else if (document.Type == StockDocumentType.Issue)
            {
                AddTransaction(document, line, document.WarehouseId, -line.Quantity, InventoryTransactionType.GoodsIssue, user.UserId, now);
            }
            else
            {
                AddTransaction(document, line, document.WarehouseId, -line.Quantity, InventoryTransactionType.TransferOut, user.UserId, now);
                AddTransaction(document, line, document.DestinationWarehouseId!.Value, line.Quantity, InventoryTransactionType.TransferIn, user.UserId, now);
            }
        }

        document.Status = DocumentStatus.Posted;
        document.PostedAt = now;
        document.PostedById = user.UserId;

        try
        {
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Chứng từ vừa được người khác xử lý. Vui lòng tải lại trang.");
        }

        await _audit.LogAsync(user, "POST", nameof(StockDocument), document.Id.ToString(),
            $"Ghi sổ {TypeName(document.Type)} {document.DocumentNo}{ExpiredLotNote(lines)}");
    }

    public async Task PostMaterialIssueAsync(int materialIssueId, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var issue = await _db.MaterialIssues
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .Include(x => x.ProductionOrder)
            .FirstOrDefaultAsync(x => x.Id == materialIssueId)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu cấp phát.");

        if (issue.Status != DocumentStatus.Approved)
        {
            throw new BusinessRuleException("Chỉ phiếu cấp phát đã duyệt mới được ghi sổ.");
        }

        PostingPeriodPolicy.EnsurePostable(issue.IssueDate, $"phiếu cấp phát {issue.IssueNo}");
        await _stocktakeFreeze.EnsureNotFrozenAsync(new[] { issue.WarehouseId }, issue.IssueDate,
            $"phiếu cấp phát {issue.IssueNo}");

        var order = issue.ProductionOrder
            ?? throw new BusinessRuleException("Phiếu cấp phát chưa gắn lệnh sản xuất.");

        if (order.Status is not (ProductionOrderStatus.Approved or ProductionOrderStatus.InProgress))
        {
            throw new BusinessRuleException("Lệnh sản xuất phải ở trạng thái Đã duyệt hoặc Đang sản xuất mới được cấp phát vật tư.");
        }

        if (issue.Lines.Count == 0)
        {
            throw new BusinessRuleException("Phiếu cấp phát không có dòng vật tư.");
        }

        ValidateLotLines(issue.Lines);

        // Giá vốn bình quân của kho; hết tồn thì đơn giá chuẩn (thống nhất với phiếu kho).
        var issueCosts = await _costing.GetIssueUnitCostsAsync(issue.WarehouseId,
            issue.Lines.Select(x => (x.ItemId, x.Item?.StandardCost ?? 0m)));
        foreach (var line in issue.Lines)
        {
            if (line.Quantity <= 0)
            {
                throw new BusinessRuleException("Số lượng cấp phát phải lớn hơn 0.");
            }

            line.UnitCost = issueCosts[line.ItemId];
            line.Amount = decimal.Round(line.Quantity * line.UnitCost, 4);
        }

        await EnsureRevaluedWithinApproverLimitAsync(issue.ApprovedById, issue.TotalAmount,
            issue.Lines.Sum(x => x.Amount), $"phiếu cấp phát {issue.IssueNo}");

        await EnsureStockAvailableAsync(issue.WarehouseId, issue.Lines
            .GroupBy(x => x.ItemId)
            .Select(g => new StockDemand(g.Key, g.Sum(x => x.Quantity), g.First().Item?.Name ?? $"#{g.Key}")),
            issue.IssueDate);
        await EnsureLotStockAvailableAsync(issue.WarehouseId, issue.Lines, issue.IssueDate);

        var total = issue.Lines.Sum(x => x.Amount);
        var now = DateTime.UtcNow;
        foreach (var line in issue.Lines)
        {
            _db.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionDate = issue.IssueDate,
                ItemId = line.ItemId,
                WarehouseId = issue.WarehouseId,
                Type = InventoryTransactionType.ProductionIssue,
                Quantity = -line.Quantity,
                UnitCost = line.UnitCost,
                Amount = -line.Amount,
                LotId = line.LotId,
                ReferenceType = ReferenceType.MaterialIssue,
                ReferenceId = issue.Id,
                ReferenceNo = issue.IssueNo,
                Note = issue.Note,
                CreatedById = user.UserId,
                CreatedAt = now
            });
        }

        issue.TotalAmount = total;
        issue.Status = DocumentStatus.Posted;
        issue.PostedAt = now;
        issue.PostedById = user.UserId;

        order.ActualMaterialCost += total;
        if (order.Status == ProductionOrderStatus.Approved)
        {
            order.Status = ProductionOrderStatus.InProgress;
        }

        try
        {
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Phiếu cấp phát vừa được người khác xử lý. Vui lòng tải lại trang.");
        }

        await _audit.LogAsync(user, "POST", nameof(MaterialIssue), issue.Id.ToString(),
            $"Ghi sổ phiếu cấp phát {issue.IssueNo} cho lệnh {order.OrderNo}{ExpiredLotNote(issue.Lines)}");
    }

    public async Task<List<InventoryTransaction>> GetLedgerAsync(int itemId, int warehouseId)
    {
        return await _db.InventoryTransactions
            .AsNoTracking()
            .Include(x => x.Item)
            .Include(x => x.Warehouse)
            .Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId)
            .OrderBy(x => x.TransactionDate)
            .ThenBy(x => x.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Giá vốn bình quân có thể tăng giữa lúc duyệt và lúc ghi sổ (có phiếu nhập giá cao hơn).
    /// Khi giá trị ghi sổ lớn hơn giá trị đã duyệt, kiểm tra lại hạn mức của người đã duyệt.
    /// </summary>
    private async Task EnsureRevaluedWithinApproverLimitAsync(string? approvedById, decimal approvedAmount,
        decimal postedAmount, string reference)
    {
        if (string.IsNullOrEmpty(approvedById) || postedAmount <= approvedAmount)
        {
            return;
        }

        await _limits.EnsureApproverStillCoversAsync(approvedById, postedAmount, reference);
    }

    /// <summary>
    /// Chặn xuất vượt tồn. Khả dụng = tồn thấp nhất từ ngày chứng từ đến nay, nên chứng từ
    /// lùi ngày không thể làm tồn của những ngày trước đó bị âm (D043, #9).
    /// </summary>
    internal async Task EnsureStockAvailableAsync(int warehouseId, IEnumerable<StockDemand> demands,
        DateOnly documentDate)
    {
        var list = demands.ToList();
        if (list.Count == 0)
        {
            return;
        }

        var itemIds = list.Select(x => x.ItemId).Distinct().ToList();
        var balances = await _inventoryQuery.GetBalancesAvailableFromAsync(warehouseId, itemIds, documentDate);

        foreach (var demand in list)
        {
            balances.TryGetValue(demand.ItemId, out var available);
            if (available < demand.Quantity)
            {
                throw new BusinessRuleException(
                    $"Không đủ tồn kho cho \"{demand.ItemName}\". Khả dụng {available.ToString("N4", Vi)}, cần {demand.Quantity.ToString("N4", Vi)}{BackdatedNote(documentDate)}.");
            }
        }
    }

    /// <summary>
    /// Kiểm tra quy tắc lô: vật tư quản lý lô bắt buộc có LotId, vật tư không
    /// quản lý lô không được gán lô, và lô phải thuộc đúng vật tư.
    /// </summary>
    private static void ValidateLotLines(IEnumerable<StockDocumentLine> lines)
    {
        foreach (var line in lines)
        {
            var tracked = line.Item?.IsLotTracked == true;
            if (tracked && line.LotId is null)
            {
                throw new BusinessRuleException(
                    $"Vật tư \"{line.Item!.Name}\" quản lý lô — hãy chọn số lô trước khi ghi sổ.");
            }

            if (!tracked && line.LotId is not null)
            {
                throw new BusinessRuleException(
                    $"Vật tư \"{line.Item!.Name}\" không quản lý lô — không được gán lô.");
            }

            if (tracked && (line.Lot is null || line.Lot.ItemId != line.ItemId))
            {
                throw new BusinessRuleException(
                    $"Lô của vật tư \"{line.Item!.Name}\" không hợp lệ hoặc không tồn tại.");
            }
        }
    }

    private static void ValidateLotLines(IEnumerable<MaterialIssueLine> lines)
    {
        foreach (var line in lines)
        {
            var tracked = line.Item?.IsLotTracked == true;
            if (tracked && line.LotId is null)
            {
                throw new BusinessRuleException(
                    $"Vật tư \"{line.Item!.Name}\" quản lý lô — hãy chọn số lô trước khi ghi sổ.");
            }

            if (!tracked && line.LotId is not null)
            {
                throw new BusinessRuleException(
                    $"Vật tư \"{line.Item!.Name}\" không quản lý lô — không được gán lô.");
            }

            if (tracked && (line.Lot is null || line.Lot.ItemId != line.ItemId))
            {
                throw new BusinessRuleException(
                    $"Lô của vật tư \"{line.Item!.Name}\" không hợp lệ hoặc không tồn tại.");
            }
        }
    }

    private static string BackdatedNote(DateOnly documentDate) =>
        documentDate < PostingPeriodPolicy.Today
            ? $" (tồn thấp nhất từ ngày chứng từ {documentDate:dd/MM/yyyy} đến nay)"
            : string.Empty;

    private async Task EnsureLotStockAvailableAsync<T>(int warehouseId, IEnumerable<T> lines,
        DateOnly documentDate)
        where T : notnull
    {
        // Hai loại dòng chứng từ có cùng bộ ba ItemId/Quantity/Lot; chuẩn hóa qua projection.
        var demands = lines.Select(line => line switch
        {
            StockDocumentLine stock => new LotDemand(stock.ItemId, stock.Quantity, stock.LotId,
                stock.Lot?.LotNumber, stock.Item?.Name),
            MaterialIssueLine issue => new LotDemand(issue.ItemId, issue.Quantity, issue.LotId,
                issue.Lot?.LotNumber, issue.Item?.Name),
            _ => throw new ArgumentOutOfRangeException(nameof(lines))
        }).Where(x => x.LotId is not null).ToList();

        if (demands.Count == 0)
        {
            return;
        }

        var balances = await _inventoryQuery.GetLotBalancesAvailableFromAsync(warehouseId,
            demands.Select(x => x.ItemId), documentDate);
        foreach (var group in demands.GroupBy(x => (x.ItemId, LotId: x.LotId!.Value)))
        {
            balances.TryGetValue((group.Key.ItemId, group.Key.LotId), out var available);
            var required = group.Sum(x => x.Quantity);
            if (available < required)
            {
                var first = group.First();
                throw new BusinessRuleException(
                    $"Không đủ tồn lô {first.LotNumber ?? $"#{group.Key.LotId}"} cho \"{first.ItemName}\". " +
                    $"Khả dụng {available.ToString("N4", Vi)}, cần {required.ToString("N4", Vi)}{BackdatedNote(documentDate)}.");
            }
        }
    }

    private static string ExpiredLotNote<T>(IEnumerable<T> lines)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var expired = lines.Select(line => line switch
        {
            StockDocumentLine stock => stock.Lot,
            MaterialIssueLine issue => issue.Lot,
            _ => null
        }).Where(lot => lot?.ExpiryDate is not null && lot.ExpiryDate < today)
            .Select(lot => $"{lot!.LotNumber} ({lot.ExpiryDate:dd/MM/yyyy})")
            .Distinct()
            .ToList();

        return expired.Count == 0 ? string.Empty : $" · lô quá hạn: {string.Join(", ", expired)}";
    }

    private void AddTransaction(StockDocument document, StockDocumentLine line, int warehouseId,
        decimal quantity, InventoryTransactionType type, string userId, DateTime now)
    {
        var amount = decimal.Round(quantity * line.UnitCost, 4);
        _db.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionDate = document.DocumentDate,
            ItemId = line.ItemId,
            WarehouseId = warehouseId,
            Type = type,
            Quantity = quantity,
            UnitCost = line.UnitCost,
            Amount = amount,
            LotId = line.LotId,
            ReferenceType = ReferenceType.StockDocument,
            ReferenceId = document.Id,
            ReferenceNo = document.DocumentNo,
            Note = document.Note,
            CreatedById = userId,
            CreatedAt = now
        });
    }

    private static string TypeName(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => "phiếu nhập kho",
        StockDocumentType.Issue => "phiếu xuất kho",
        _ => "phiếu điều chuyển"
    };
}

internal readonly record struct StockDemand(int ItemId, decimal Quantity, string ItemName);

internal readonly record struct LotDemand(int ItemId, decimal Quantity, int? LotId, string? LotNumber,
    string? ItemName);
