using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CvErp.Web.ViewModels.Purchasing;

public class PurchaseOrderListViewModel
{
    public string? Search { get; set; }
    public PurchaseOrderStatus? Status { get; set; }
    public int? SupplierId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<SelectListItem> SupplierOptions { get; set; } = new();
    public PagedResult<PurchaseOrder> Orders { get; set; } = PagedResult<PurchaseOrder>.Empty();
    public decimal OpenValue { get; set; }
    public int PendingApprovalCount { get; set; }
    public int OverdueCount { get; set; }
}

public class PurchaseOrderEditViewModel
{
    public int Id { get; set; }
    public string? OrderNo { get; set; }
    public bool IsEdit => Id > 0;

    [Required(ErrorMessage = "Vui lòng chọn ngày đặt hàng.")]
    [Display(Name = "Ngày đặt hàng")]
    public DateOnly OrderDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Display(Name = "Ngày dự kiến nhận")]
    public DateOnly? ExpectedDate { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn nhà cung cấp.")]
    [Display(Name = "Nhà cung cấp")]
    public int SupplierId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn kho nhận.")]
    [Display(Name = "Kho nhận hàng")]
    public int WarehouseId { get; set; }

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public List<PurchaseOrderLineEditModel> Lines { get; set; } = new();
    public List<SelectListItem> SupplierOptions { get; set; } = new();
    public List<SelectListItem> WarehouseOptions { get; set; } = new();
    public List<SelectListItem> ItemOptions { get; set; } = new();
}

public class PurchaseOrderLineEditModel
{
    public int ItemId { get; set; }
    public decimal Quantity { get; set; } = 1;

    [Display(Name = "Đơn giá mua")]
    public decimal UnitCost { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}

public class PurchaseOrderDetailsViewModel
{
    public PurchaseOrder Order { get; set; } = null!;
    public List<PurchaseOrderLineProgress> Lines { get; set; } = new();
    public List<StockDocument> Receipts { get; set; } = new();
    public Dictionary<string, string> UserNames { get; set; } = new();
    public bool HasPendingReceipts => Receipts.Any(x => x.Status is not (DocumentStatus.Posted or DocumentStatus.Cancelled));
    public decimal OrderedQuantity => Lines.Sum(x => x.Line.Quantity);
    public decimal ReceivedQuantity => Lines.Sum(x => x.Line.ReceivedQuantity);
    public decimal ReceivedPct => OrderedQuantity > 0 ? ReceivedQuantity * 100m / OrderedQuantity : 0m;
}

public class PurchaseReceiveViewModel
{
    public int PurchaseOrderId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng chọn ngày nhận.")]
    [Display(Name = "Ngày nhận hàng")]
    public DateOnly ReceiptDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [StringLength(500)]
    [Display(Name = "Ghi chú phiếu nhập")]
    public string? Note { get; set; }

    public List<PurchaseReceiveLineModel> Lines { get; set; } = new();
}

public class PurchaseReceiveLineModel
{
    public int PurchaseOrderLineId { get; set; }
    public decimal Quantity { get; set; }

    [StringLength(50)]
    public string? LotNumber { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    // Thông tin hiển thị, nạp lại từ server khi render form (không tin giá trị client gửi).
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public bool IsLotTracked { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal PendingQuantity { get; set; }
    public decimal RemainingQuantity { get; set; }
    public decimal UnitCost { get; set; }
}
