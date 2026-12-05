using System.Data;
using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public class ProductionService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    private readonly StocktakeFreezePolicy _stocktakeFreeze;

    public ProductionService(AppDbContext db, AuditService audit, StocktakeFreezePolicy stocktakeFreeze)
    {
        _db = db;
        _audit = audit;
        _stocktakeFreeze = stocktakeFreeze;
    }

    /// <summary>Tổng hợp chi phí NVL + vận hành của một lệnh sản xuất.</summary>
    public async Task<ProductionCostSummary> GetCostSummaryAsync(int orderId,
        CancellationToken cancellationToken = default)
    {
        var materialCost = await _db.ProductionOrders.AsNoTracking()
            .Where(x => x.Id == orderId)
            .Select(x => (decimal?)x.ActualMaterialCost)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        var rows = await _db.ProductionCosts.AsNoTracking()
            .Where(x => x.ProductionOrderId == orderId)
            .GroupBy(x => x.Category)
            .Select(g => new { Category = g.Key, Amount = g.Sum(x => x.Amount) })
            .ToListAsync(cancellationToken);

        return new ProductionCostSummary(
            materialCost,
            rows.Where(x => x.Category == ProductionCostCategory.Labor).Sum(x => x.Amount),
            rows.Where(x => x.Category == ProductionCostCategory.Depreciation).Sum(x => x.Amount),
            rows.Where(x => x.Category == ProductionCostCategory.Overhead).Sum(x => x.Amount));
    }

    /// <summary>
    /// Ghi nhận chi phí vận hành (nhân công / khấu hao / chi phí chung) cho lệnh
    /// đã duyệt hoặc đang sản xuất. Lệnh đã hoàn thành/hủy thì khóa chi phí.
    /// </summary>
    public async Task AddCostAsync(int orderId, ProductionCostCategory category, decimal amount,
        DateOnly costDate, string? note, UserContext user)
    {
        if (category is not (ProductionCostCategory.Labor or ProductionCostCategory.Depreciation
            or ProductionCostCategory.Overhead))
        {
            throw new BusinessRuleException("Loại chi phí không hợp lệ.");
        }

        if (amount <= 0)
        {
            throw new BusinessRuleException("Số tiền chi phí phải lớn hơn 0.");
        }

        if (costDate > DateOnly.FromDateTime(DateTime.Today))
        {
            throw new BusinessRuleException("Ngày phát sinh chi phí không được ở tương lai.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == orderId)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        if (order.Status is not (ProductionOrderStatus.Approved or ProductionOrderStatus.InProgress))
        {
            throw new BusinessRuleException(
                "Chỉ ghi nhận chi phí cho lệnh đã duyệt hoặc đang sản xuất (lệnh đã hoàn thành/hủy bị khóa).");
        }

        _db.ProductionCosts.Add(new ProductionCost
        {
            ProductionOrderId = order.Id,
            Category = category,
            Amount = decimal.Round(amount, 4),
            CostDate = costDate,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        await _audit.LogAsync(user, "COST", nameof(ProductionOrder), order.Id.ToString(),
            $"Ghi nhận chi phí {CategoryName(category)} {amount.ToString("N0", Vi)} đ cho lệnh {order.OrderNo}");
    }

    public async Task DeleteCostAsync(int costId, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var cost = await _db.ProductionCosts
            .Include(x => x.ProductionOrder)
            .FirstOrDefaultAsync(x => x.Id == costId)
            ?? throw new BusinessRuleException("Không tìm thấy khoản chi phí.");

        var order = cost.ProductionOrder!;
        if (order.Status is not (ProductionOrderStatus.Approved or ProductionOrderStatus.InProgress))
        {
            throw new BusinessRuleException(
                "Chỉ xóa chi phí của lệnh đã duyệt hoặc đang sản xuất (lệnh đã hoàn thành/hủy bị khóa).");
        }

        _db.ProductionCosts.Remove(cost);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        await _audit.LogAsync(user, "COST_DELETE", nameof(ProductionOrder), order.Id.ToString(),
            $"Xóa chi phí {CategoryName(cost.Category)} {cost.Amount.ToString("N0", Vi)} đ của lệnh {order.OrderNo}");
    }

    public async Task SaveCostRatesAsync(IReadOnlyList<ProductionCostRateUpdate> updates, UserContext user)
    {
        var allowed = new[]
        {
            ProductionCostCategory.Labor, ProductionCostCategory.Depreciation, ProductionCostCategory.Overhead
        };

        if (updates.Any(x => !allowed.Contains(x.Category)))
        {
            throw new BusinessRuleException("Loại định mức chi phí không hợp lệ.");
        }

        if (updates.Any(x => x.RatePerUnit < 0))
        {
            throw new BusinessRuleException("Định mức chi phí không được âm.");
        }

        var existing = await _db.ProductionCostRates.ToListAsync();
        foreach (var category in allowed)
        {
            var update = updates.FirstOrDefault(x => x.Category == category);
            if (update is null)
            {
                continue;
            }

            var rate = existing.FirstOrDefault(x => x.Category == category);
            if (rate is null)
            {
                rate = new ProductionCostRate { Category = category };
                _db.ProductionCostRates.Add(rate);
            }

            rate.RatePerUnit = decimal.Round(update.RatePerUnit, 4);
            rate.Description = string.IsNullOrWhiteSpace(update.Description) ? null : update.Description.Trim();
            rate.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "COST_RATE", nameof(ProductionCostRate), null,
            "Cập nhật định mức chi phí sản xuất");
    }

    public async Task CompleteProductionOrderAsync(int orderId, decimal goodQuantity, decimal defectQuantity,
        string? note, UserContext user)
    {
        if (goodQuantity < 0 || defectQuantity < 0)
        {
            throw new BusinessRuleException("Sản lượng không được âm.");
        }

        if (goodQuantity + defectQuantity <= 0)
        {
            throw new BusinessRuleException("Tổng sản lượng phải lớn hơn 0.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var order = await _db.ProductionOrders
            .Include(x => x.FinishedGoodItem)
            .Include(x => x.OutputWarehouse)
            .Include(x => x.Materials)
            .Include(x => x.MaterialIssues).ThenInclude(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == orderId)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        if (order.Status is not (ProductionOrderStatus.Approved or ProductionOrderStatus.InProgress))
        {
            throw new BusinessRuleException("Chỉ lệnh đã duyệt hoặc đang sản xuất mới được ghi nhận hoàn thành.");
        }

        var postedIssues = order.MaterialIssues.Where(x => x.Status == DocumentStatus.Posted).ToList();
        if (postedIssues.Count == 0)
        {
            throw new BusinessRuleException("Chưa có phiếu cấp phát nào được ghi sổ. Hãy cấp phát vật tư trước khi hoàn thành.");
        }

        var actualCost = postedIssues.Sum(x => x.TotalAmount);
        var costRows = await _db.ProductionCosts.AsNoTracking()
            .Where(x => x.ProductionOrderId == orderId)
            .GroupBy(x => x.Category)
            .Select(g => new { Category = g.Key, Amount = g.Sum(x => x.Amount) })
            .ToListAsync();
        var laborCost = costRows.Where(x => x.Category == ProductionCostCategory.Labor).Sum(x => x.Amount);
        var depreciationCost = costRows.Where(x => x.Category == ProductionCostCategory.Depreciation)
            .Sum(x => x.Amount);
        var overheadCost = costRows.Where(x => x.Category == ProductionCostCategory.Overhead).Sum(x => x.Amount);
        var nonMaterialCost = laborCost + depreciationCost + overheadCost;
        var totalCost = actualCost + nonMaterialCost;
        var unitCost = goodQuantity > 0 ? decimal.Round(totalCost / goodQuantity, 4) : 0m;
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (goodQuantity > 0)
        {
            await _stocktakeFreeze.EnsureNotFrozenAsync(new[] { order.OutputWarehouseId }, today,
                $"nhập thành phẩm lệnh {order.OrderNo}");
        }

        // Mỗi lần hoàn thành lệnh sinh một lô thành phẩm mang số lệnh để
        // truy xuất nguồn gốc (phục vụ SPC theo lô ở giai đoạn sau) — chỉ khi
        // thành phẩm có bật quản lý lô; ngược lại không gán lô để giữ nguyên
        // quy tắc "vật tư không quản lý lô không được gán lô" (D032).
        var finishedItem = order.FinishedGoodItem!;
        ItemLot? outputLot = null;
        if (finishedItem.IsLotTracked)
        {
            outputLot = await _db.ItemLots.FirstOrDefaultAsync(
                x => x.ItemId == order.FinishedGoodItemId && x.LotNumber == order.OrderNo);
            if (outputLot is null)
            {
                outputLot = new ItemLot
                {
                    ItemId = order.FinishedGoodItemId,
                    LotNumber = order.OrderNo,
                    ReceivedDate = today,
                    Note = $"Thành phẩm của lệnh {order.OrderNo}",
                    CreatedAt = now
                };
                _db.ItemLots.Add(outputLot);
            }
        }

        _db.ProductionOutputs.Add(new ProductionOutput
        {
            ProductionOrderId = order.Id,
            OutputDate = today,
            GoodQuantity = goodQuantity,
            DefectQuantity = defectQuantity,
            UnitCost = unitCost,
            TotalCost = totalCost,
            Lot = outputLot,
            Note = note,
            CreatedById = user.UserId,
            CreatedAt = now
        });

        if (goodQuantity > 0)
        {
            _db.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionDate = today,
                ItemId = order.FinishedGoodItemId,
                WarehouseId = order.OutputWarehouseId,
                Type = InventoryTransactionType.ProductionReceipt,
                Quantity = goodQuantity,
                UnitCost = unitCost,
                // Amount chốt bằng tổng giá thành (không nhân lại Quantity × UnitCost
                // đã làm tròn) để sổ cái giữ nguyên tổng giá trị chính xác;
                // sai số làm tròn tối đa vài phần nghìn.
                Amount = totalCost,
                Lot = outputLot,
                ReferenceType = ReferenceType.ProductionOrder,
                ReferenceId = order.Id,
                ReferenceNo = order.OrderNo,
                Note = string.IsNullOrWhiteSpace(note) ? $"Nhập thành phẩm từ lệnh {order.OrderNo}" : note,
                CreatedById = user.UserId,
                CreatedAt = now
            });
        }

        order.ActualQuantity = goodQuantity;
        order.DefectQuantity = defectQuantity;
        order.ActualMaterialCost = actualCost;
        order.ActualTotalCost = totalCost;
        order.Status = ProductionOrderStatus.Completed;
        order.CompletedAt = now;

        try
        {
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Lệnh sản xuất vừa được người khác xử lý. Vui lòng tải lại trang.");
        }

        await _audit.LogAsync(user, "COMPLETE", nameof(ProductionOrder), order.Id.ToString(),
            $"Hoàn thành lệnh {order.OrderNo}: {goodQuantity.ToString("N4", Vi)} tốt, {defectQuantity.ToString("N4", Vi)} lỗi, " +
            $"tổng giá thành {totalCost.ToString("N0", Vi)} đ (NVL {actualCost.ToString("N0", Vi)} đ, " +
            $"nhân công {laborCost.ToString("N0", Vi)} đ, khấu hao {depreciationCost.ToString("N0", Vi)} đ, " +
            $"chi phí chung {overheadCost.ToString("N0", Vi)} đ)");
    }

    private static string CategoryName(ProductionCostCategory category) => category switch
    {
        ProductionCostCategory.Labor => "nhân công",
        ProductionCostCategory.Depreciation => "khấu hao",
        ProductionCostCategory.Overhead => "chi phí sản xuất chung",
        _ => category.ToString()
    };
}

public sealed record ProductionCostSummary(decimal MaterialCost, decimal LaborCost, decimal DepreciationCost,
    decimal OverheadCost)
{
    public decimal NonMaterialCost => LaborCost + DepreciationCost + OverheadCost;
    public decimal TotalCost => MaterialCost + NonMaterialCost;
}

public sealed record ProductionCostRateUpdate(ProductionCostCategory Category, decimal RatePerUnit,
    string? Description);
