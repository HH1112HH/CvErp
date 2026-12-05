using System.Data;
using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record PurchaseOrderLineInput(int ItemId, decimal Quantity, decimal UnitCost, string? Note);

public sealed record PurchaseOrderInput(DateOnly OrderDate, DateOnly? ExpectedDate, int SupplierId, int WarehouseId,
    string? Note, IReadOnlyList<PurchaseOrderLineInput> Lines);

public sealed record PurchaseReceiptLineInput(int PurchaseOrderLineId, decimal Quantity, string? LotNumber,
    DateOnly? ExpiryDate);

public sealed record PurchaseReceiptInput(DateOnly ReceiptDate, string? Note, IReadOnlyList<PurchaseReceiptLineInput> Lines);

/// <summary>Tình trạng nhận của một dòng đơn: đã nhận (ghi sổ), đang chờ trên phiếu nháp, còn lại.</summary>
public sealed record PurchaseOrderLineProgress(PurchaseOrderLine Line, decimal PendingQuantity, decimal RemainingQuantity);

/// <summary>Giá trị điền sẵn khi lập đơn mua từ đề xuất ROP.</summary>
public sealed record PurchaseOrderPrefill(int ItemId, decimal Quantity, decimal UnitCost, int? SupplierId, int? WarehouseId);

/// <summary>
/// Nghiệp vụ đơn mua hàng (3.6, D053/D055): lập → trình → duyệt (maker ≠ checker, hạn mức theo
/// max(giá mua, giá vốn)) → nhận một phần nhiều lần qua phiếu nhập kho → đủ/đóng.
/// Phiếu nhập sinh từ đơn vẫn đi qua trình/duyệt/ghi sổ như phiếu nhập thường.
/// </summary>
public class PurchaseOrderService
{
    // Thành tiền lưu decimal(18,4) (≤ ~1e14): chặn giá trị phi thực tế bằng lỗi nghiệp vụ thay vì tràn số khi lưu.
    private const decimal MaxQuantity = 1_000_000_000m;
    private const decimal MaxUnitCost = 10_000_000_000m;
    private const decimal MaxLineAmount = 1_000_000_000_000m;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;
    private readonly AuditService _audit;
    private readonly InventoryCostingService _costing;
    private readonly ApprovalLimitPolicy _limits;
    private readonly PurchaseReceiptPolicy _receipts;
    private readonly LotService _lots;

    public PurchaseOrderService(AppDbContext db, NumberSequenceService numbers, AuditService audit,
        InventoryCostingService costing, ApprovalLimitPolicy limits, PurchaseReceiptPolicy receipts, LotService lots)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _costing = costing;
        _limits = limits;
        _receipts = receipts;
        _lots = lots;
    }

    public async Task<PurchaseOrder> CreateAsync(PurchaseOrderInput input, UserContext user)
    {
        var data = await NormalizeAsync(input);
        var order = new PurchaseOrder
        {
            OrderNo = await _numbers.NextAsync(DocumentPrefixes.PurchaseOrder, data.OrderDate),
            Status = PurchaseOrderStatus.Draft,
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        };
        Apply(order, data);

        _db.PurchaseOrders.Add(order);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CREATE", nameof(PurchaseOrder), order.Id.ToString(),
            $"Lập đơn mua {order.OrderNo} · {data.SupplierName} · {order.TotalAmount.ToString("N0", Vi)} đ");
        return order;
    }

    public async Task<PurchaseOrder> UpdateAsync(int id, PurchaseOrderInput input, UserContext user)
    {
        // Khóa đơn để một lần Trình duyệt song song không bị ghi đè dòng sau khi đã trình.
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _receipts.LockOrderAsync(id);
        var order = await _db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn mua hàng.");
        if (order.Status != PurchaseOrderStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ đơn mua nháp mới được chỉnh sửa.");
        }

        var data = await NormalizeAsync(input);
        _db.PurchaseOrderLines.RemoveRange(order.Lines);
        order.Lines.Clear();
        Apply(order, data);

        await SaveAsync();
        await _audit.LogAsync(user, "UPDATE", nameof(PurchaseOrder), order.Id.ToString(),
            $"Cập nhật đơn mua {order.OrderNo}");
        await transaction.CommitAsync();
        return order;
    }

    public async Task SubmitAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _receipts.LockOrderAsync(id);
        var order = await FindAsync(id);
        if (order.Status != PurchaseOrderStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ đơn mua nháp mới được trình duyệt.");
        }

        order.Status = PurchaseOrderStatus.Submitted;
        order.SubmittedById = user.UserId;
        order.SubmittedAt = DateTime.UtcNow;
        await SaveAsync();
        await _audit.LogAsync(user, "SUBMIT", nameof(PurchaseOrder), order.Id.ToString(),
            $"Trình duyệt đơn mua {order.OrderNo}");
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Duyệt đơn: so hạn mức trên Σ SL × max(giá mua, giá vốn bình quân kho nhận / giá chuẩn) (D055)
    /// để đơn giá thấp bất thường không lách được hạn mức.
    /// </summary>
    public async Task ApproveAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var order = await _db.PurchaseOrders
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn mua hàng.");
        if (order.Status != PurchaseOrderStatus.Submitted)
        {
            throw new BusinessRuleException("Chỉ đơn mua đang chờ duyệt mới được phê duyệt.");
        }

        var reference = $"đơn mua {order.OrderNo}";
        WorkflowService.EnsureDifferentApprover(order.CreatedById, order.SubmittedById, user, reference);

        order.ApprovalAmount = await ComputeApprovalAmountAsync(order);
        await _limits.EnsureWithinLimitAsync(user.Roles, order.ApprovalAmount, reference);

        order.Status = PurchaseOrderStatus.Approved;
        order.ApprovedById = user.UserId;
        order.ApprovedAt = DateTime.UtcNow;
        await SaveAsync();
        await _audit.LogAsync(user, "APPROVE", nameof(PurchaseOrder), order.Id.ToString(),
            $"Phê duyệt {reference} · giá trị xét hạn mức {order.ApprovalAmount.ToString("N0", Vi)} đ");
        await transaction.CommitAsync();
    }

    /// <summary>Hủy đơn chưa nhận hàng. Đã nhận một phần thì chỉ được Đóng.</summary>
    public async Task CancelAsync(int id, string? reason, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await _receipts.LockOrderAsync(id);
        var order = await _db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn mua hàng.");
        if (order.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Submitted or PurchaseOrderStatus.Approved)
            || order.Lines.Any(x => x.ReceivedQuantity > 0))
        {
            throw new BusinessRuleException(
                "Chỉ hủy được đơn mua chưa nhận hàng (nháp, chờ duyệt, đã duyệt). Đơn đã nhận một phần thì dùng Đóng đơn.");
        }

        await EnsureNoPendingReceiptsAsync(order, "hủy");
        order.Status = PurchaseOrderStatus.Cancelled;
        order.CancelledById = user.UserId;
        order.CancelledAt = DateTime.UtcNow;
        order.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();
        await SaveAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(PurchaseOrder), order.Id.ToString(),
            $"Hủy đơn mua {order.OrderNo}: {order.CancelReason}");
        await transaction.CommitAsync();
    }

    /// <summary>Đóng đơn đã duyệt/đang nhận khi không nhận phần còn lại; phần còn lại thôi là hàng đang đặt.</summary>
    public async Task CloseAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await _receipts.LockOrderAsync(id);
        var order = await FindAsync(id);
        if (!PurchaseReceiptPolicy.IsReceivable(order.Status))
        {
            throw new BusinessRuleException("Chỉ đóng được đơn mua đã duyệt hoặc đang nhận hàng.");
        }

        await EnsureNoPendingReceiptsAsync(order, "đóng");
        order.Status = PurchaseOrderStatus.Closed;
        order.ClosedById = user.UserId;
        order.ClosedAt = DateTime.UtcNow;
        await SaveAsync();
        await _audit.LogAsync(user, "CLOSE", nameof(PurchaseOrder), order.Id.ToString(),
            $"Đóng đơn mua {order.OrderNo}, không nhận phần còn lại");
        await transaction.CommitAsync();
    }

    /// <summary>Tình trạng nhận từng dòng (đã nhận, đang chờ trên phiếu chưa ghi sổ, còn lại).</summary>
    public async Task<List<PurchaseOrderLineProgress>> GetProgressAsync(PurchaseOrder order)
    {
        var pending = await _receipts.GetPendingQuantitiesAsync(order.Id);
        return order.Lines.Select(line =>
        {
            var waiting = pending.GetValueOrDefault(line.Id);
            return new PurchaseOrderLineProgress(line, waiting, PurchaseReceiptPolicy.Remaining(line, waiting));
        }).ToList();
    }

    /// <summary>
    /// Lập phiếu nhập kho Nháp từ đơn: kho/NCC/vật tư/đơn giá theo đơn, số lượng không vượt phần còn lại.
    /// Phiếu vẫn phải trình → duyệt → ghi sổ (D055); số đã nhận chỉ tăng khi ghi sổ.
    /// </summary>
    public async Task<StockDocument> CreateReceiptAsync(int id, PurchaseReceiptInput input, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await _receipts.LockOrderAsync(id);
        var order = await _db.PurchaseOrders
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn mua hàng.");
        if (!PurchaseReceiptPolicy.IsReceivable(order.Status))
        {
            throw new BusinessRuleException($"Đơn mua {order.OrderNo} chưa duyệt hoặc đã kết thúc, không nhận hàng được.");
        }

        if (input.ReceiptDate < order.OrderDate)
        {
            throw new BusinessRuleException("Ngày nhận hàng không được trước ngày đặt hàng.");
        }

        PostingPeriodPolicy.EnsurePostable(input.ReceiptDate, $"phiếu nhập theo đơn {order.OrderNo}");

        // Làm tròn trước khi lọc: số rất nhỏ làm tròn về 0 không được thành dòng phiếu 0 (kẹt khi ghi sổ).
        var requested = input.Lines
            .Select(x => x with { Quantity = decimal.Round(x.Quantity, 4) })
            .Where(x => x.Quantity != 0)
            .ToList();
        if (requested.Count == 0)
        {
            throw new BusinessRuleException("Nhập số lượng nhận cho ít nhất một dòng.");
        }

        if (requested.GroupBy(x => x.PurchaseOrderLineId).Any(g => g.Count() > 1))
        {
            throw new BusinessRuleException("Mỗi dòng đơn mua chỉ nhận một lần trong một phiếu.");
        }

        var document = new StockDocument
        {
            DocumentNo = await _numbers.NextAsync(DocumentPrefixes.Receipt, input.ReceiptDate),
            Type = StockDocumentType.Receipt,
            Status = DocumentStatus.Draft,
            DocumentDate = input.ReceiptDate,
            WarehouseId = order.WarehouseId,
            SupplierId = order.SupplierId,
            PurchaseOrderId = order.Id,
            Note = string.IsNullOrWhiteSpace(input.Note) ? $"Nhận hàng theo đơn mua {order.OrderNo}" : input.Note.Trim(),
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        };

        var pending = await _receipts.GetPendingQuantitiesAsync(order.Id);
        foreach (var line in requested)
        {
            document.Lines.Add(await BuildReceiptLineAsync(order, line, pending, input.ReceiptDate));
        }

        document.TotalAmount = document.Lines.Sum(x => x.Amount);
        _db.StockDocuments.Add(document);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CREATE", nameof(StockDocument), document.Id.ToString(),
            $"Tạo phiếu nhập {document.DocumentNo} theo đơn mua {order.OrderNo}");
        await transaction.CommitAsync();
        return document;
    }

    /// <summary>Điền sẵn đơn mua từ đề xuất ROP: NCC mặc định (hoặc NCC lần nhập gần nhất), giá nhập gần nhất.</summary>
    public async Task<PurchaseOrderPrefill?> GetReorderPrefillAsync(int itemId, decimal? quantity)
    {
        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == itemId
            && x.IsActive && x.Type == ItemType.RawMaterial);
        if (item is null)
        {
            return null;
        }

        var lastReceipt = await _db.StockDocumentLines.AsNoTracking()
            .Where(x => x.ItemId == itemId
                        && x.StockDocument!.Type == StockDocumentType.Receipt
                        && x.StockDocument.Status == DocumentStatus.Posted)
            .OrderByDescending(x => x.StockDocument!.DocumentDate).ThenByDescending(x => x.Id)
            .Select(x => new { x.UnitCost, x.StockDocument!.SupplierId, x.StockDocument.WarehouseId })
            .FirstOrDefaultAsync();

        var supplierId = item.DefaultSupplierId ?? lastReceipt?.SupplierId;
        if (supplierId is not null && !await _db.Suppliers.AnyAsync(x => x.Id == supplierId && x.IsActive))
        {
            supplierId = null;
        }

        var unitCost = lastReceipt?.UnitCost > 0 ? lastReceipt.UnitCost : item.StandardCost;
        var amount = quantity is > 0 ? Math.Ceiling(quantity.Value) : 1m;
        return new PurchaseOrderPrefill(item.Id, amount, unitCost, supplierId, lastReceipt?.WarehouseId);
    }

    private async Task<StockDocumentLine> BuildReceiptLineAsync(PurchaseOrder order, PurchaseReceiptLineInput input,
        IReadOnlyDictionary<int, decimal> pending, DateOnly receiptDate)
    {
        var orderLine = order.Lines.FirstOrDefault(x => x.Id == input.PurchaseOrderLineId)
            ?? throw new BusinessRuleException($"Có dòng nhận không thuộc đơn mua {order.OrderNo}.");
        var itemName = orderLine.Item?.Name ?? $"#{orderLine.ItemId}";
        if (input.Quantity < 0)
        {
            throw new BusinessRuleException($"Số lượng nhận của \"{itemName}\" không được âm.");
        }

        var quantity = decimal.Round(input.Quantity, 4);
        var remaining = PurchaseReceiptPolicy.Remaining(orderLine, pending.GetValueOrDefault(orderLine.Id));
        if (quantity > remaining)
        {
            throw new BusinessRuleException(
                $"Nhận vượt đơn mua cho \"{itemName}\": còn lại được nhận {remaining.ToString("N4", Vi)} " +
                "(đã trừ số trên phiếu nhập chưa ghi sổ). Không cho nhận vượt số đặt.");
        }

        var line = new StockDocumentLine
        {
            ItemId = orderLine.ItemId,
            Quantity = quantity,
            UnitCost = orderLine.UnitCost,
            Amount = decimal.Round(quantity * orderLine.UnitCost, 4),
            PurchaseOrderLineId = orderLine.Id
        };

        if (orderLine.Item?.IsLotTracked == true)
        {
            if (string.IsNullOrWhiteSpace(input.LotNumber))
            {
                throw new BusinessRuleException($"Vật tư \"{itemName}\" quản lý lô — vui lòng nhập số lô.");
            }

            line.Lot = await _lots.GetOrCreateAsync(orderLine.ItemId, input.LotNumber, input.ExpiryDate,
                order.SupplierId, receiptDate);
            if (line.Lot.SupplierId is not null && line.Lot.SupplierId != order.SupplierId)
            {
                throw new BusinessRuleException(
                    $"Số lô {line.Lot.LotNumber} của \"{itemName}\" đã thuộc nhà cung cấp khác. Dùng số lô của nhà cung cấp trên đơn {order.OrderNo}.");
            }
        }

        return line;
    }

    private async Task<decimal> ComputeApprovalAmountAsync(PurchaseOrder order)
    {
        var costs = await _costing.GetIssueUnitCostsAsync(order.WarehouseId,
            order.Lines.Select(x => (x.ItemId, x.Item?.StandardCost ?? 0m)));
        return order.Lines.Sum(line =>
            decimal.Round(line.Quantity * Math.Max(line.UnitCost, costs.GetValueOrDefault(line.ItemId)), 4));
    }

    private async Task EnsureNoPendingReceiptsAsync(PurchaseOrder order, string action)
    {
        if (await _receipts.HasPendingReceiptsAsync(order.Id))
        {
            throw new BusinessRuleException(
                $"Không thể {action} đơn mua {order.OrderNo}: còn phiếu nhập liên kết chưa ghi sổ. Hãy ghi sổ hoặc hủy phiếu đó trước.");
        }
    }

    private async Task<PurchaseOrder> FindAsync(int id) =>
        await _db.PurchaseOrders.FirstOrDefaultAsync(x => x.Id == id)
        ?? throw new BusinessRuleException("Không tìm thấy đơn mua hàng.");

    private static void Apply(PurchaseOrder order, NormalizedOrder data)
    {
        order.OrderDate = data.OrderDate;
        order.ExpectedDate = data.ExpectedDate;
        order.SupplierId = data.SupplierId;
        order.WarehouseId = data.WarehouseId;
        order.Note = data.Note;
        foreach (var line in data.Lines)
        {
            order.Lines.Add(new PurchaseOrderLine
            {
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                UnitCost = line.UnitCost,
                Amount = decimal.Round(line.Quantity * line.UnitCost, 4),
                Note = line.Note
            });
        }

        order.TotalAmount = order.Lines.Sum(x => x.Amount);
    }

    private async Task<NormalizedOrder> NormalizeAsync(PurchaseOrderInput input)
    {
        var today = PostingPeriodPolicy.Today;
        var orderDate = input.OrderDate == default ? today : input.OrderDate;
        if (orderDate > today)
        {
            throw new BusinessRuleException("Ngày đặt hàng không được ở tương lai.");
        }

        if (input.ExpectedDate is not null && input.ExpectedDate < orderDate)
        {
            throw new BusinessRuleException("Ngày dự kiến nhận không được trước ngày đặt hàng.");
        }

        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.SupplierId)
            ?? throw new BusinessRuleException("Nhà cung cấp không hợp lệ.");
        if (!supplier.IsActive)
        {
            throw new BusinessRuleException($"Nhà cung cấp {supplier.Code} đã ngừng giao dịch.");
        }

        if (!await _db.Warehouses.AnyAsync(x => x.Id == input.WarehouseId && x.IsActive))
        {
            throw new BusinessRuleException("Kho nhận hàng không hợp lệ.");
        }

        var lines = input.Lines.Where(x => x.ItemId > 0 || x.Quantity != 0 || x.UnitCost != 0).ToList();
        if (lines.Count == 0)
        {
            throw new BusinessRuleException("Đơn mua phải có ít nhất một dòng vật tư.");
        }

        if (lines.GroupBy(x => x.ItemId).Any(g => g.Count() > 1))
        {
            throw new BusinessRuleException("Mỗi vật tư chỉ được xuất hiện một lần trong đơn mua.");
        }

        var itemIds = lines.Select(x => x.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var normalized = lines.Select(line => NormalizeLine(line, items)).ToList();
        return new NormalizedOrder(orderDate, input.ExpectedDate, supplier.Id, input.WarehouseId,
            Clean(input.Note), supplier.Name, normalized);
    }

    private static PurchaseOrderLineInput NormalizeLine(PurchaseOrderLineInput line, IReadOnlyDictionary<int, Item> items)
    {
        if (!items.TryGetValue(line.ItemId, out var item))
        {
            throw new BusinessRuleException("Có dòng vật tư không hợp lệ.");
        }

        if (!item.IsActive)
        {
            throw new BusinessRuleException($"Vật tư {item.Code} đã ngừng sử dụng.");
        }

        if (item.Type != ItemType.RawMaterial)
        {
            throw new BusinessRuleException($"\"{item.Name}\" là thành phẩm — bổ sung bằng lệnh sản xuất, không đặt mua.");
        }

        if (line.Quantity <= 0)
        {
            throw new BusinessRuleException($"Số lượng đặt của \"{item.Name}\" phải lớn hơn 0.");
        }

        if (line.UnitCost <= 0)
        {
            throw new BusinessRuleException($"Đơn giá mua của \"{item.Name}\" phải lớn hơn 0.");
        }

        if (line.Quantity > MaxQuantity || line.UnitCost > MaxUnitCost || line.Quantity * line.UnitCost > MaxLineAmount)
        {
            throw new BusinessRuleException(
                $"Số lượng hoặc đơn giá của \"{item.Name}\" vượt giới hạn hợp lý (thành tiền tối đa {MaxLineAmount.ToString("N0", Vi)} đ).");
        }

        return new PurchaseOrderLineInput(item.Id, decimal.Round(line.Quantity, 4), decimal.Round(line.UnitCost, 2),
            Clean(line.Note));
    }

    private async Task SaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn mua vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record NormalizedOrder(DateOnly OrderDate, DateOnly? ExpectedDate, int SupplierId, int WarehouseId,
        string? Note, string SupplierName, List<PurchaseOrderLineInput> Lines);
}
