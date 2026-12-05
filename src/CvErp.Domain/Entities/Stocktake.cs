using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Phiếu kiểm kê kho theo lô (3.7). Mốc chốt là cuối ngày <see cref="StocktakeDate"/>: tồn sổ được
/// tính lại tại mốc này lúc ghi sổ, chênh lệch sinh bút toán AdjustmentIn/Out ghi ngày kiểm kê.
/// Dùng chung vòng trạng thái <see cref="DocumentStatus"/> với chứng từ kho.
/// </summary>
public class Stocktake
{
    public int Id { get; set; }
    public string StocktakeNo { get; set; } = string.Empty;
    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public DateOnly StocktakeDate { get; set; }

    public int WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }

    public string? Note { get; set; }

    /// <summary>Giá trị xét hạn mức lúc duyệt: Σ |chênh lệch| × giá vốn bình quân (không bù trừ tăng/giảm).</summary>
    public decimal ApprovalAmount { get; set; }

    public string CreatedById { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? SubmittedById { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string? ApprovedById { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? PostedById { get; set; }
    public DateTime? PostedAt { get; set; }
    public string? CancelledById { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<StocktakeLine> Lines { get; set; } = new();
}

public class StocktakeLine
{
    public int Id { get; set; }
    public int StocktakeId { get; set; }
    public Stocktake? Stocktake { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }

    /// <summary>Lô kiểm; <c>null</c> = vật tư không quản lý lô, hoặc phần tồn không lô của vật tư theo lô.</summary>
    public int? LotId { get; set; }
    public ItemLot? Lot { get; set; }

    /// <summary>Tồn sổ tại mốc ngày kiểm kê; lúc ghi sổ được tính lại và ghi đè bằng giá trị đã dùng.</summary>
    public decimal BookQuantity { get; set; }

    /// <summary>Số đếm thực tế; <c>null</c> = chưa đếm (không được trình duyệt).</summary>
    public decimal? CountedQuantity { get; set; }

    /// <summary>Đếm − tồn sổ (server tính).</summary>
    public decimal Difference { get; set; }

    /// <summary>Giá vốn dùng xét hạn mức lúc duyệt; lúc ghi sổ là đơn giá thực ghi bút toán.</summary>
    public decimal UnitCost { get; set; }

    public string? Note { get; set; }
}
