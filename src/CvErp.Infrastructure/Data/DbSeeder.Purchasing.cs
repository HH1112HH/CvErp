using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>
/// Seed demo 3.6 (D053/D055): nhà cung cấp mặc định cho NVL và đơn mua đang mở cho hai mã dưới ROP.
/// Đơn ở trạng thái Đã duyệt, chưa nhận, ngày đặt là hôm nay nên không đổi tồn kho, ABC-XYZ hay dự báo;
/// chỉ thêm hàng đang đặt, nên COT-BR/OIL-SP rời danh sách "cần đặt" (chấp nhận theo D055).
/// </summary>
public partial class DbSeeder
{
    private static readonly (string Prefix, string Supplier)[] DefaultSupplierRules =
    {
        ("COT-", "COT"), ("PES-", "PES"), ("RECY-F", "RECY"), ("OIL-", "OIL"),
        ("CONE", "PK"), ("BAG-", "PK"), ("LABEL", "PK"), ("WRAP-", "PK"), ("STRAP", "PK")
    };

    private async Task SeedPurchaseOrdersAsync()
    {
        await SeedDefaultSuppliersAsync();
        if (await _db.PurchaseOrders.AnyAsync()
            || !_warehouses.TryGetValue("NVL", out var warehouse)
            || !_warehouses.TryGetValue("PK", out var packaging))
        {
            return;
        }

        var cotton = await AddSeedPurchaseOrderAsync("COT", warehouse, PurchaseOrderStatus.Approved, _admin,
            "Bổ sung xơ cotton Brazil theo đề xuất ROP", ("COT-BR", 20_000m, 50_000m));
        var oil = await AddSeedPurchaseOrderAsync("OIL", warehouse, PurchaseOrderStatus.Approved, _manager,
            "Bổ sung dầu bôi trơn cọc sợi theo đề xuất ROP", ("OIL-SP", 5_000m, 85_000m));
        var draft = await AddSeedPurchaseOrderAsync("PK", packaging, PurchaseOrderStatus.Draft, null,
            "Bao bì quý tới — đang lấy báo giá", ("CONE", 30_000m, 7_500m), ("LABEL", 20_000m, 1_500m));

        if (cotton is null && oil is null && draft is null)
        {
            return;
        }

        await _db.SaveChangesAsync();
        await PersistSequencesAsync();
    }

    private async Task SeedDefaultSuppliersAsync()
    {
        foreach (var (prefix, supplierKey) in DefaultSupplierRules)
        {
            if (!_suppliers.TryGetValue(supplierKey, out var supplier))
            {
                continue;
            }

            await _db.Items
                .Where(x => x.Type == ItemType.RawMaterial && x.DefaultSupplierId == null && x.Code.StartsWith(prefix))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DefaultSupplierId, supplier.Id));
        }
    }

    private async Task<PurchaseOrder?> AddSeedPurchaseOrderAsync(string supplierKey, Warehouse warehouse,
        PurchaseOrderStatus status, ApplicationUser? approver, string note,
        params (string ItemCode, decimal Quantity, decimal UnitCost)[] lines)
    {
        if (!_suppliers.TryGetValue(supplierKey, out var supplier)
            || lines.Any(line => !_items.ContainsKey(line.ItemCode)))
        {
            return null;
        }

        var created = DateTime.UtcNow.AddHours(-6);
        var order = new PurchaseOrder
        {
            OrderNo = NextNo(DocumentPrefixes.PurchaseOrder, _today),
            Status = status,
            OrderDate = _today,
            ExpectedDate = _today.AddDays(21),
            SupplierId = supplier.Id,
            WarehouseId = warehouse.Id,
            Note = note,
            CreatedById = _purchasing.Id,
            CreatedAt = created
        };

        foreach (var (itemCode, quantity, unitCost) in lines)
        {
            order.Lines.Add(new PurchaseOrderLine
            {
                ItemId = _items[itemCode].Id,
                Quantity = quantity,
                UnitCost = unitCost,
                Amount = quantity * unitCost
            });
        }

        order.TotalAmount = order.Lines.Sum(x => x.Amount);
        if (approver is not null)
        {
            // Giá mua seed bằng giá chuẩn và sát giá vốn bình quân; giá trị xét hạn mức lấy theo đơn.
            order.ApprovalAmount = order.TotalAmount;
            order.SubmittedById = _purchasing.Id;
            order.SubmittedAt = created.AddHours(1);
            order.ApprovedById = approver.Id;
            order.ApprovedAt = created.AddHours(3);
        }

        _db.PurchaseOrders.Add(order);
        return order;
    }
}
