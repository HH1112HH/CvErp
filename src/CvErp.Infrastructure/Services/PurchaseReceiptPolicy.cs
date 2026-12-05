using System.Globalization;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Quy tắc phiếu nhập sinh từ đơn mua (3.6, D055), dùng chung lúc lập phiếu, duyệt và ghi sổ:
/// - Kho, nhà cung cấp, vật tư và đơn giá khóa theo đơn; không thêm dòng ngoài đơn.
/// - Còn lại được nhận = đặt − đã nhận (đã ghi sổ) − số trên phiếu nhập liên kết chưa ghi sổ/chưa hủy.
///   Dung sai = 0: không nhận vượt.
/// - Mọi thao tác khóa dòng đơn mua (UPDLOCK) trong transaction để hai phiếu song song không cùng
///   nhận hết phần còn lại.
/// </summary>
public class PurchaseReceiptPolicy
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private readonly AppDbContext _db;

    public PurchaseReceiptPolicy(AppDbContext db)
    {
        _db = db;
    }

    public static bool IsReceivable(PurchaseOrderStatus status) =>
        status is PurchaseOrderStatus.Approved or PurchaseOrderStatus.PartiallyReceived;

    /// <summary>Khóa dòng đơn mua tới hết transaction hiện tại (gọi trong transaction).</summary>
    public async Task LockOrderAsync(int purchaseOrderId)
    {
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM dbo.PurchaseOrders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {purchaseOrderId}");
    }

    /// <summary>Số đang nằm trên phiếu nhập liên kết chưa ghi sổ/chưa hủy, theo dòng đơn mua.</summary>
    public async Task<Dictionary<int, decimal>> GetPendingQuantitiesAsync(int purchaseOrderId,
        int? excludeDocumentId = null)
    {
        return await _db.StockDocumentLines.AsNoTracking()
            .Where(x => x.PurchaseOrderLineId != null
                        && x.StockDocument!.PurchaseOrderId == purchaseOrderId
                        && x.StockDocument.Status != DocumentStatus.Posted
                        && x.StockDocument.Status != DocumentStatus.Cancelled
                        && (excludeDocumentId == null || x.StockDocumentId != excludeDocumentId))
            .GroupBy(x => x.PurchaseOrderLineId!.Value)
            .Select(g => new { LineId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.LineId, x => x.Quantity);
    }

    /// <summary>Có phiếu nhập liên kết chưa ghi sổ/chưa hủy hay không (chặn Đóng/Hủy đơn).</summary>
    public Task<bool> HasPendingReceiptsAsync(int purchaseOrderId) =>
        _db.StockDocuments.AnyAsync(x => x.PurchaseOrderId == purchaseOrderId
                                         && x.Status != DocumentStatus.Posted
                                         && x.Status != DocumentStatus.Cancelled);

    /// <summary>
    /// Kiểm tra phiếu nhập (đã nạp dòng) khớp đơn mua và không vượt số còn lại. Trả về đơn mua
    /// (được theo dõi) nếu phiếu gắn đơn, <c>null</c> nếu là phiếu nhập thường.
    /// </summary>
    public async Task<PurchaseOrder?> EnsureReceiptMatchesOrderAsync(StockDocument document)
    {
        if (document.PurchaseOrderId is null)
        {
            if (document.Lines.Any(x => x.PurchaseOrderLineId is not null))
            {
                throw new BusinessRuleException(
                    $"Chứng từ {document.DocumentNo} có dòng gắn đơn mua nhưng không gắn đơn mua.");
            }

            return null;
        }

        if (document.Type != StockDocumentType.Receipt)
        {
            throw new BusinessRuleException("Chỉ phiếu nhập kho được gắn với đơn mua.");
        }

        await LockOrderAsync(document.PurchaseOrderId.Value);
        var order = await _db.PurchaseOrders
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == document.PurchaseOrderId.Value)
            ?? throw new BusinessRuleException("Không tìm thấy đơn mua của phiếu nhập.");

        if (!IsReceivable(order.Status))
        {
            throw new BusinessRuleException(
                $"Đơn mua {order.OrderNo} không còn ở trạng thái nhận hàng (đã duyệt/đang nhận), không thể xử lý phiếu {document.DocumentNo}.");
        }

        if (document.WarehouseId != order.WarehouseId || document.SupplierId != order.SupplierId)
        {
            throw new BusinessRuleException(
                $"Phiếu {document.DocumentNo} phải nhập đúng kho và nhà cung cấp của đơn mua {order.OrderNo}.");
        }

        var pending = await GetPendingQuantitiesAsync(order.Id, document.Id);
        foreach (var group in document.Lines.GroupBy(x => x.PurchaseOrderLineId))
        {
            if (group.Key is null)
            {
                throw new BusinessRuleException(
                    $"Phiếu {document.DocumentNo} sinh từ đơn mua không được có dòng ngoài đơn {order.OrderNo}.");
            }

            var orderLine = order.Lines.FirstOrDefault(x => x.Id == group.Key.Value)
                ?? throw new BusinessRuleException(
                    $"Phiếu {document.DocumentNo} có dòng không thuộc đơn mua {order.OrderNo}.");

            EnsureLineLocked(document, order, orderLine, group);

            var requested = group.Sum(x => x.Quantity);
            var remaining = Remaining(orderLine, pending.GetValueOrDefault(orderLine.Id));
            if (requested > remaining)
            {
                throw new BusinessRuleException(
                    $"Nhận vượt đơn mua {order.OrderNo} cho \"{orderLine.Item?.Name}\": còn lại được nhận " +
                    $"{remaining.ToString("N4", Vi)}, phiếu {document.DocumentNo} nhận {requested.ToString("N4", Vi)}. " +
                    "Không cho nhận vượt số đặt; phần giao dư lập đơn mua mới.");
            }
        }

        return order;
    }

    /// <summary>Cộng số đã nhận khi phiếu được ghi sổ và cập nhật trạng thái đơn.</summary>
    public static void ApplyPostedReceipt(PurchaseOrder order, StockDocument document)
    {
        foreach (var group in document.Lines.GroupBy(x => x.PurchaseOrderLineId!.Value))
        {
            var orderLine = order.Lines.First(x => x.Id == group.Key);
            orderLine.ReceivedQuantity += group.Sum(x => x.Quantity);
        }

        order.Status = order.Lines.All(x => x.ReceivedQuantity >= x.Quantity)
            ? PurchaseOrderStatus.Received
            : PurchaseOrderStatus.PartiallyReceived;
    }

    /// <summary>Còn lại được nhận của một dòng, không âm.</summary>
    public static decimal Remaining(PurchaseOrderLine line, decimal pendingQuantity) =>
        Math.Max(0m, line.Quantity - line.ReceivedQuantity - pendingQuantity);

    private static void EnsureLineLocked(StockDocument document, PurchaseOrder order, PurchaseOrderLine orderLine,
        IEnumerable<StockDocumentLine> lines)
    {
        foreach (var line in lines)
        {
            if (line.ItemId != orderLine.ItemId)
            {
                throw new BusinessRuleException(
                    $"Phiếu {document.DocumentNo}: vật tư phải đúng dòng đơn mua {order.OrderNo}.");
            }

            if (line.UnitCost != orderLine.UnitCost)
            {
                throw new BusinessRuleException(
                    $"Phiếu {document.DocumentNo}: đơn giá nhập phải bằng giá mua trên đơn {order.OrderNo} " +
                    $"({orderLine.UnitCost.ToString("N2", Vi)} đ).");
            }
        }
    }
}
