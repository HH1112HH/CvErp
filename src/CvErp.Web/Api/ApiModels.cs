using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Enums;

namespace CvErp.Web.Api;

// DTO của API v1: record bất biến, không trả entity EF (tránh vòng tham chiếu, overposting, lộ cột nội bộ).
// Enum trả dạng chuỗi (JsonStringEnumConverter) để client không phụ thuộc giá trị số.

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public const int MaxPageSize = 100;
    private const int MaxPage = 100_000; // chặn tràn số (page - 1) * pageSize

    public static (int Page, int PageSize) Normalize(int page, int pageSize) =>
        (Math.Clamp(page, 1, MaxPage), Math.Clamp(pageSize, 1, MaxPageSize));
}

public sealed record TokenRequest([Required] string Username, [Required] string Password);

public sealed record RefreshRequest([Required] string RefreshToken);

public sealed record MeResponse(string UserId, string UserName, string FullName, IReadOnlyList<string> Roles);

public sealed record CancelRequest([MaxLength(500)] string? Reason);

public sealed record ItemDto(int Id, string Code, string Name, string Unit, string Category, ItemType Type,
    decimal MinStock, decimal StandardCost, bool IsLotTracked, bool IsActive);

public sealed record WarehouseDto(int Id, string Code, string Name, string Location, bool IsActive);

public sealed record PartnerDto(int Id, string Code, string Name, string? TaxCode, string? Phone, string? Email,
    string? Address, bool IsActive);

public sealed record StockBalanceDto(int ItemId, string ItemCode, string ItemName, string Unit, int WarehouseId,
    string WarehouseCode, decimal Quantity);

public sealed record StockDocumentSummaryDto(int Id, string DocumentNo, StockDocumentType Type, DocumentStatus Status,
    DateOnly DocumentDate, string WarehouseCode, string? DestinationWarehouseCode, string? SupplierName,
    decimal TotalAmount, int? PurchaseOrderId);

public sealed record StockDocumentLineDto(int Id, int ItemId, string ItemCode, string ItemName, decimal Quantity,
    decimal UnitCost, decimal Amount, string? LotNumber);

public sealed record StockDocumentDto(StockDocumentSummaryDto Header, string? Note, IReadOnlyList<StockDocumentLineDto> Lines,
    DateTime CreatedAt, DateTime? SubmittedAt, DateTime? ApprovedAt, DateTime? PostedAt, DateTime? CancelledAt,
    string? CancelReason);

public sealed record PurchaseOrderSummaryDto(int Id, string OrderNo, PurchaseOrderStatus Status, DateOnly OrderDate,
    DateOnly? ExpectedDate, string SupplierName, string WarehouseCode, decimal TotalAmount);

public sealed record PurchaseOrderLineDto(int Id, int ItemId, string ItemCode, string ItemName, decimal Quantity,
    decimal ReceivedQuantity, decimal PendingReceiptQuantity, decimal RemainingQuantity, decimal UnitCost, decimal Amount);

public sealed record PurchaseOrderDto(PurchaseOrderSummaryDto Header, string? Note, decimal ApprovalAmount,
    IReadOnlyList<PurchaseOrderLineDto> Lines);

/// <summary>Một chứng từ đang chờ duyệt. <see cref="IsOwnDocument"/> = người gọi là người lập/trình → không được duyệt (maker ≠ checker).</summary>
public sealed record ApprovalItemDto(string Kind, int Id, string Number, DateOnly Date, decimal Amount, string Description,
    DateTime? SubmittedAt, bool IsOwnDocument, string ApprovePath);

public sealed record ActionResultDto(int Id, string Status, string Message, bool? MissingSignatureScan = null);

public sealed record DashboardDto(decimal TotalStockValue, int ItemCount, int RawMaterialCount, int LowStockCount,
    IReadOnlyList<DashboardWarehouseDto> StockByWarehouse, IReadOnlyList<DashboardLowStockDto> LowStock,
    int PendingApprovalCount, int UnreadNotificationCount);

public sealed record DashboardWarehouseDto(string WarehouseName, decimal Quantity, decimal Value);

public sealed record DashboardLowStockDto(int ItemId, string Code, string Name, string Unit, decimal OnHand,
    decimal MinStock, decimal Shortage);

public sealed record NotificationDto(int Id, string Title, string Message, NotificationCategory Category,
    NotificationSeverity Severity, string? LinkUrl, DateTime CreatedAt, bool IsActive, bool IsRead);
