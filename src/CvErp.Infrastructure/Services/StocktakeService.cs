using System.Data;
using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record StocktakeCountInput(int LineId, decimal? CountedQuantity, string? Note);

/// <summary>
/// Kiểm kê kho theo lô (3.7, D054/D055). Tạo phiếu nạp tồn sổ theo (vật tư, lô) tại mốc cuối ngày kiểm kê
/// (chỉ dòng có tồn ≠ 0); đếm → trình → duyệt (maker ≠ checker, hạn mức Σ |chênh lệch| × giá vốn) → ghi sổ.
/// Ghi sổ tính lại tồn sổ tại mốc, định giá theo giá vốn bình quân hiện tại, kiểm tra đủ tồn mọi ngày từ mốc
/// đến nay cho phần giảm (D044) rồi sinh AdjustmentIn/Out kèm lô, ghi ngày kiểm kê.
/// </summary>
public class StocktakeService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Số dòng tối đa của một phiếu: form đếm gửi 3 trường/dòng, giới hạn binding nâng tương ứng ở Program/controller.</summary>
    public const int MaxLines = 3_000;

    private const decimal MaxCountedQuantity = 1_000_000_000_000m;
    private const int MaxReasonLength = 500;
    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;
    private readonly AuditService _audit;
    private readonly InventoryCostingService _costing;
    private readonly InventoryQueryService _inventoryQuery;
    private readonly ApprovalLimitPolicy _limits;

    public StocktakeService(AppDbContext db, NumberSequenceService numbers, AuditService audit,
        InventoryCostingService costing, InventoryQueryService inventoryQuery, ApprovalLimitPolicy limits)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _costing = costing;
        _inventoryQuery = inventoryQuery;
        _limits = limits;
    }

    public async Task<Stocktake> CreateAsync(int warehouseId, DateOnly stocktakeDate, string? note, UserContext user)
    {
        var warehouse = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == warehouseId && x.IsActive)
            ?? throw new BusinessRuleException("Kho kiểm kê không hợp lệ.");
        PostingPeriodPolicy.EnsurePostable(stocktakeDate, $"phiếu kiểm kê {warehouse.Name}");

        if (await _db.Stocktakes.AnyAsync(x => x.WarehouseId == warehouseId
                                               && x.Status != DocumentStatus.Posted && x.Status != DocumentStatus.Cancelled))
        {
            throw new BusinessRuleException(
                $"{warehouse.Name} đang có phiếu kiểm kê chưa ghi sổ. Hoàn tất hoặc hủy phiếu đó trước khi lập phiếu mới.");
        }

        var book = await LoadBookAsync(warehouseId, stocktakeDate);
        if (book.Count == 0)
        {
            throw new BusinessRuleException($"{warehouse.Name} không có tồn sổ tại ngày {stocktakeDate:dd/MM/yyyy} để kiểm kê.");
        }

        if (book.Count > MaxLines)
        {
            throw new BusinessRuleException(
                $"{warehouse.Name} có {book.Count:N0} dòng vật tư × lô, vượt {MaxLines:N0} dòng/phiếu. Hãy chia kho thành các kho con để kiểm kê.");
        }

        var stocktake = new Stocktake
        {
            StocktakeNo = await _numbers.NextAsync(DocumentPrefixes.Stocktake, stocktakeDate),
            WarehouseId = warehouseId,
            StocktakeDate = stocktakeDate,
            Note = Clean(note),
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow,
            Lines = book.Select(x => new StocktakeLine { ItemId = x.Key.ItemId, LotId = x.Key.LotId, BookQuantity = x.Value })
                .ToList()
        };

        _db.Stocktakes.Add(stocktake);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException?.Message.Contains("IX_Stocktakes_WarehouseId_Open") == true)
        {
            // Unique filtered index chặn hai phiên cùng lập phiếu cho một kho (kiểm tra AnyAsync phía trên không đủ khi chạy song song).
            throw new BusinessRuleException(
                $"{warehouse.Name} vừa được lập phiếu kiểm kê ở phiên khác. Vui lòng tải lại danh sách.");
        }

        await _audit.LogAsync(user, "CREATE", nameof(Stocktake), stocktake.Id.ToString(),
            $"Lập phiếu kiểm kê {stocktake.StocktakeNo} ({warehouse.Name}), {stocktake.Lines.Count} dòng vật tư × lô");
        return stocktake;
    }

    /// <summary>Lưu số đếm khi phiếu còn Nháp; chênh lệch do server tính.</summary>
    public async Task SaveCountsAsync(int id, IReadOnlyList<StocktakeCountInput> counts, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockAsync(id);
        var stocktake = await _db.Stocktakes.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu kiểm kê.");
        if (stocktake.Status != DocumentStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ phiếu kiểm kê nháp mới được nhập số đếm.");
        }

        var lines = stocktake.Lines.ToDictionary(x => x.Id);
        foreach (var count in counts)
        {
            if (!lines.TryGetValue(count.LineId, out var line))
            {
                throw new BusinessRuleException("Có dòng đếm không thuộc phiếu kiểm kê.");
            }

            if (count.CountedQuantity is < 0)
            {
                throw new BusinessRuleException("Số lượng đếm không được âm.");
            }

            if (count.CountedQuantity > MaxCountedQuantity)
            {
                throw new BusinessRuleException("Số lượng đếm vượt giới hạn hợp lý.");
            }

            line.CountedQuantity = count.CountedQuantity is null ? null : decimal.Round(count.CountedQuantity.Value, 4);
            line.Difference = line.CountedQuantity is null ? 0m : line.CountedQuantity.Value - line.BookQuantity;
            line.Note = Truncate(Clean(count.Note), 300);
        }

        await SaveAsync();
        await _audit.LogAsync(user, "UPDATE", nameof(Stocktake), stocktake.Id.ToString(),
            $"Nhập số đếm phiếu kiểm kê {stocktake.StocktakeNo}");
        await transaction.CommitAsync();
    }

    public async Task SubmitAsync(int id, UserContext user)
    {
        // Serializable: đọc tồn sổ và chuyển trạng thái (bật khóa sổ) là một bước, chứng từ lùi ngày không chen giữa được.
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await LockAsync(id);
        var stocktake = await _db.Stocktakes.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu kiểm kê.");
        if (stocktake.Status != DocumentStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ phiếu kiểm kê nháp mới được trình duyệt.");
        }

        // Đồng bộ tồn sổ tại mốc: chứng từ ngày ≤ mốc ghi sổ trong lúc đang đếm có thể đổi tồn sổ hoặc sinh lô mới.
        // Sau khi trình, kho bị khóa ghi sổ đến mốc nên tồn sổ không đổi nữa.
        var added = await SyncBookAsync(stocktake);
        if (added > 0)
        {
            await SaveAsync();
            await transaction.CommitAsync();
            throw new BusinessRuleException(
                $"Có {added} dòng vật tư × lô mới phát sinh tồn sổ đến mốc kiểm kê sau khi lập phiếu, đã thêm vào phiếu. Đếm các dòng này rồi trình lại.");
        }

        var uncounted = stocktake.Lines.Count(x => x.CountedQuantity is null);
        if (uncounted > 0)
        {
            throw new BusinessRuleException($"Còn {uncounted} dòng chưa nhập số đếm. Đếm đủ mọi dòng (kể cả dòng khớp sổ) trước khi trình.");
        }

        PostingPeriodPolicy.EnsurePostable(stocktake.StocktakeDate, $"phiếu kiểm kê {stocktake.StocktakeNo}");
        stocktake.Status = DocumentStatus.Submitted;
        stocktake.SubmittedById = user.UserId;
        stocktake.SubmittedAt = DateTime.UtcNow;
        await SaveAsync();
        await _audit.LogAsync(user, "SUBMIT", nameof(Stocktake), stocktake.Id.ToString(),
            $"Trình duyệt phiếu kiểm kê {stocktake.StocktakeNo}");
        await transaction.CommitAsync();
    }

    /// <summary>Duyệt: hạn mức xét trên Σ |chênh lệch| × giá vốn bình quân (không bù trừ dòng tăng với dòng giảm).</summary>
    public async Task ApproveAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockAsync(id);
        var stocktake = await LoadWithItemsAsync(id);
        if (stocktake.Status != DocumentStatus.Submitted)
        {
            throw new BusinessRuleException("Chỉ phiếu kiểm kê đang chờ duyệt mới được phê duyệt.");
        }

        var reference = $"phiếu kiểm kê {stocktake.StocktakeNo}";
        WorkflowService.EnsureDifferentApprover(stocktake.CreatedById, stocktake.SubmittedById, user, reference);

        var costs = await UnitCostsAsync(stocktake);
        foreach (var line in stocktake.Lines)
        {
            line.UnitCost = costs[line.ItemId];
        }

        stocktake.ApprovalAmount = AbsoluteValue(stocktake.Lines);
        await _limits.EnsureWithinLimitAsync(user.Roles, stocktake.ApprovalAmount, reference);

        stocktake.Status = DocumentStatus.Approved;
        stocktake.ApprovedById = user.UserId;
        stocktake.ApprovedAt = DateTime.UtcNow;
        await SaveAsync();
        await _audit.LogAsync(user, "APPROVE", nameof(Stocktake), stocktake.Id.ToString(),
            $"Phê duyệt {reference} · giá trị chênh lệch tuyệt đối {stocktake.ApprovalAmount.ToString("N0", Vi)} đ");
        await transaction.CommitAsync();
    }

    public async Task PostAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await LockAsync(id);
        var stocktake = await LoadWithItemsAsync(id);
        if (stocktake.Status != DocumentStatus.Approved)
        {
            throw new BusinessRuleException("Chỉ phiếu kiểm kê đã duyệt mới được ghi sổ.");
        }

        var reference = $"phiếu kiểm kê {stocktake.StocktakeNo}";
        PostingPeriodPolicy.EnsurePostable(stocktake.StocktakeDate, reference);

        // Tồn sổ tính lại tại mốc: chứng từ phát sinh sau khi tạo phiếu nhưng ghi ngày ≤ mốc đã nằm trong sổ.
        var book = await LoadBookAsync(stocktake.WarehouseId, stocktake.StocktakeDate);
        var lineKeys = stocktake.Lines.Select(x => new BookKey(x.ItemId, x.LotId)).ToHashSet();
        if (book.Keys.Any(key => !lineKeys.Contains(key)))
        {
            throw new BusinessRuleException(
                $"Tồn sổ của kho đến mốc kiểm kê có vật tư × lô chưa nằm trong {reference}. Hủy phiếu và lập lại phiếu kiểm kê.");
        }

        var costs = await UnitCostsAsync(stocktake);
        foreach (var line in stocktake.Lines)
        {
            line.BookQuantity = book.GetValueOrDefault(new BookKey(line.ItemId, line.LotId));
            line.Difference = line.CountedQuantity!.Value - line.BookQuantity;
            line.UnitCost = costs[line.ItemId];
        }

        var postedAmount = AbsoluteValue(stocktake.Lines);
        if (!string.IsNullOrEmpty(stocktake.ApprovedById) && postedAmount > stocktake.ApprovalAmount)
        {
            await _limits.EnsureApproverStillCoversAsync(stocktake.ApprovedById, postedAmount, reference);
        }

        await EnsureDecreasesAvailableAsync(stocktake);
        AddAdjustments(stocktake, user.UserId);

        stocktake.Status = DocumentStatus.Posted;
        stocktake.PostedById = user.UserId;
        stocktake.PostedAt = DateTime.UtcNow;
        await SaveAsync();
        await transaction.CommitAsync();

        var changed = stocktake.Lines.Count(x => x.Difference != 0);
        await _audit.LogAsync(user, "POST", nameof(Stocktake), stocktake.Id.ToString(),
            $"Ghi sổ {reference}: {changed} dòng chênh lệch, giá trị tuyệt đối {postedAmount.ToString("N0", Vi)} đ");
    }

    public async Task CancelAsync(int id, string? reason, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        await LockAsync(id);
        var stocktake = await _db.Stocktakes.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu kiểm kê.");
        if (stocktake.Status == DocumentStatus.Posted)
        {
            throw new BusinessRuleException("Phiếu kiểm kê đã ghi sổ, không thể hủy. Muốn điều chỉnh tiếp thì lập phiếu kiểm kê mới.");
        }

        if (stocktake.Status == DocumentStatus.Cancelled)
        {
            throw new BusinessRuleException("Phiếu kiểm kê đã được hủy trước đó.");
        }

        stocktake.Status = DocumentStatus.Cancelled;
        stocktake.CancelledById = user.UserId;
        stocktake.CancelledAt = DateTime.UtcNow;
        stocktake.CancelReason = Truncate(Clean(reason), MaxReasonLength) ?? "Không có lý do";
        await SaveAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(Stocktake), stocktake.Id.ToString(),
            $"Hủy phiếu kiểm kê {stocktake.StocktakeNo}: {stocktake.CancelReason}");
        await transaction.CommitAsync();
    }

    /// <summary>Cập nhật tồn sổ/chênh lệch các dòng hiện có và thêm dòng chưa đếm cho khóa mới; trả số dòng thêm.</summary>
    private async Task<int> SyncBookAsync(Stocktake stocktake)
    {
        var book = await LoadBookAsync(stocktake.WarehouseId, stocktake.StocktakeDate);
        foreach (var line in stocktake.Lines)
        {
            line.BookQuantity = book.GetValueOrDefault(new BookKey(line.ItemId, line.LotId));
            line.Difference = line.CountedQuantity is null ? 0m : line.CountedQuantity.Value - line.BookQuantity;
        }

        var existing = stocktake.Lines.Select(x => new BookKey(x.ItemId, x.LotId)).ToHashSet();
        var missing = book.Where(x => !existing.Contains(x.Key)).ToList();
        foreach (var (key, quantity) in missing)
        {
            stocktake.Lines.Add(new StocktakeLine { ItemId = key.ItemId, LotId = key.LotId, BookQuantity = quantity });
        }

        return missing.Count;
    }

    /// <summary>
    /// Tồn sổ cuối ngày <paramref name="asOf"/> theo (vật tư, lô), chỉ dòng ≠ 0. Vật tư không quản lý lô gộp
    /// về một dòng không lô; vật tư theo lô giữ từng lô và phần tồn không lô (nếu có) thành dòng "(không lô)".
    /// </summary>
    internal async Task<Dictionary<BookKey, decimal>> LoadBookAsync(int warehouseId, DateOnly asOf)
    {
        var rows = await _db.InventoryTransactions.AsNoTracking()
            .Where(x => x.WarehouseId == warehouseId && x.TransactionDate <= asOf)
            .GroupBy(x => new { x.ItemId, x.LotId, x.Item!.IsLotTracked })
            .Select(g => new { g.Key.ItemId, g.Key.LotId, g.Key.IsLotTracked, Quantity = g.Sum(x => x.Quantity) })
            .ToListAsync();

        return rows
            .GroupBy(x => new BookKey(x.ItemId, x.IsLotTracked ? x.LotId : null))
            .Select(g => (g.Key, Quantity: g.Sum(x => x.Quantity)))
            .Where(x => x.Quantity != 0)
            .ToDictionary(x => x.Key, x => x.Quantity);
    }

    /// <summary>
    /// Phần giảm phải đủ tồn mọi ngày từ mốc kiểm kê đến nay (D044): theo tổng vật tư (bù trừ tăng/giảm giữa
    /// các lô của cùng vật tư) và theo từng lô bị giảm.
    /// </summary>
    private async Task EnsureDecreasesAvailableAsync(Stocktake stocktake)
    {
        var netByItem = stocktake.Lines.GroupBy(x => x.ItemId)
            .Select(g => (ItemId: g.Key, Net: g.Sum(x => x.Difference), Name: g.First().Item?.Name ?? $"#{g.Key}"))
            .Where(x => x.Net < 0)
            .ToList();
        if (netByItem.Count > 0)
        {
            var available = await _inventoryQuery.GetBalancesAvailableFromAsync(stocktake.WarehouseId,
                netByItem.Select(x => x.ItemId), stocktake.StocktakeDate);
            foreach (var (itemId, net, name) in netByItem)
            {
                EnsureEnough(available.GetValueOrDefault(itemId), -net, $"\"{name}\"", stocktake.StocktakeDate);
            }
        }

        var lotDecreases = stocktake.Lines.Where(x => x.LotId is not null && x.Difference < 0).ToList();
        if (lotDecreases.Count > 0)
        {
            var available = await _inventoryQuery.GetLotBalancesAvailableFromAsync(stocktake.WarehouseId,
                lotDecreases.Select(x => x.ItemId), stocktake.StocktakeDate);
            foreach (var line in lotDecreases)
            {
                EnsureEnough(available.GetValueOrDefault((line.ItemId, line.LotId!.Value)), -line.Difference,
                    $"lô {line.Lot?.LotNumber} của \"{line.Item?.Name}\"", stocktake.StocktakeDate);
            }
        }
    }

    private static void EnsureEnough(decimal available, decimal required, string subject, DateOnly cutoff)
    {
        if (available < required)
        {
            throw new BusinessRuleException(
                $"Không thể ghi giảm {required.ToString("N4", Vi)} cho {subject}: tồn thấp nhất từ mốc kiểm kê " +
                $"{cutoff:dd/MM/yyyy} đến nay chỉ còn {available.ToString("N4", Vi)} (đã có chứng từ xuất sau mốc).");
        }
    }

    private void AddAdjustments(Stocktake stocktake, string userId)
    {
        var now = DateTime.UtcNow;
        foreach (var line in stocktake.Lines.Where(x => x.Difference != 0))
        {
            _db.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionDate = stocktake.StocktakeDate,
                ItemId = line.ItemId,
                WarehouseId = stocktake.WarehouseId,
                Type = line.Difference > 0 ? InventoryTransactionType.AdjustmentIn : InventoryTransactionType.AdjustmentOut,
                Quantity = line.Difference,
                UnitCost = line.UnitCost,
                Amount = decimal.Round(line.Difference * line.UnitCost, 4),
                LotId = line.LotId,
                ReferenceType = ReferenceType.Adjustment,
                ReferenceId = stocktake.Id,
                ReferenceNo = stocktake.StocktakeNo,
                Note = $"Điều chỉnh theo kiểm kê {stocktake.StocktakeNo}",
                CreatedById = userId,
                CreatedAt = now
            });
        }
    }

    private Task<Dictionary<int, decimal>> UnitCostsAsync(Stocktake stocktake) =>
        _costing.GetIssueUnitCostsAsync(stocktake.WarehouseId,
            stocktake.Lines.GroupBy(x => x.ItemId).Select(g => (g.Key, g.First().Item?.StandardCost ?? 0m)));

    private static decimal AbsoluteValue(IEnumerable<StocktakeLine> lines) =>
        lines.Sum(x => decimal.Round(Math.Abs(x.Difference) * x.UnitCost, 4));

    private async Task<Stocktake> LoadWithItemsAsync(int id) =>
        await _db.Stocktakes
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .FirstOrDefaultAsync(x => x.Id == id)
        ?? throw new BusinessRuleException("Không tìm thấy phiếu kiểm kê.");

    private async Task SaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Phiếu kiểm kê vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>
    /// Khóa dòng phiếu kiểm kê trong transaction hiện tại: mọi bước đếm/trình/duyệt/ghi sổ/hủy tuần tự hóa trên
    /// phiếu, nên không thể lưu số đếm vào phiếu vừa được trình/duyệt ở phiên khác (lưu dòng không đổi RowVersion phiếu).
    /// </summary>
    private Task LockAsync(int id) =>
        _db.Database.ExecuteSqlInterpolatedAsync($"SELECT Id FROM dbo.Stocktakes WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}");
}

/// <summary>Khóa tồn sổ của phiếu kiểm kê: vật tư × lô (lô <c>null</c> = không lô).</summary>
public readonly record struct BookKey(int ItemId, int? LotId);
