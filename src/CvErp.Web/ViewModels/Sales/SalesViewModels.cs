using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Web.ViewModels.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CvErp.Web.ViewModels.Sales;

public class CustomerListViewModel
{
    public string? Search { get; set; }
    public bool? Active { get; set; }
    public PagedResult<Customer> Customers { get; set; } = PagedResult<Customer>.Empty();
}

public class CustomerEditViewModel
{
    public int Id { get; set; }
    public bool IsEdit => Id > 0;

    [Required(ErrorMessage = "Vui lòng nhập mã khách hàng.")]
    [StringLength(30, ErrorMessage = "Mã tối đa 30 ký tự.")]
    [Display(Name = "Mã khách hàng")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên khách hàng.")]
    [StringLength(200, ErrorMessage = "Tên tối đa 200 ký tự.")]
    [Display(Name = "Tên khách hàng")]
    public string Name { get; set; } = string.Empty;

    [StringLength(30)]
    [Display(Name = "Mã số thuế")]
    public string? TaxCode { get; set; }

    [StringLength(300)]
    [Display(Name = "Địa chỉ")]
    public string? Address { get; set; }

    [StringLength(150)]
    [Display(Name = "Người liên hệ")]
    public string? ContactName { get; set; }

    [StringLength(30)]
    [Display(Name = "Điện thoại")]
    public string? Phone { get; set; }

    [StringLength(150)]
    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(300)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    [Display(Name = "Đang giao dịch")]
    public bool IsActive { get; set; } = true;
}

public class SalesOrderListViewModel
{
    public string? Search { get; set; }
    public SalesOrderStatus? Status { get; set; }
    public int? CustomerId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<SelectListItem> CustomerOptions { get; set; } = new();
    public PagedResult<SalesOrder> Orders { get; set; } = PagedResult<SalesOrder>.Empty();
    public decimal TotalValue { get; set; }
    public int DraftCount { get; set; }
    public int InvoicedCount { get; set; }
}

public class SalesOrderEditViewModel
{
    public int Id { get; set; }
    public string? OrderNo { get; set; }
    public bool IsEdit => Id > 0;

    [Required(ErrorMessage = "Vui lòng chọn ngày đơn bán.")]
    [Display(Name = "Ngày đơn bán")]
    public DateOnly OrderDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khách hàng.")]
    [Display(Name = "Khách hàng")]
    public int CustomerId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn kho xuất bán.")]
    [Display(Name = "Kho xuất bán")]
    public int WarehouseId { get; set; }

    [Range(0, 100, ErrorMessage = "Thuế suất phải trong khoảng 0–100%.")]
    [Display(Name = "Thuế GTGT (%)")]
    public decimal TaxRate { get; set; } = 10m;

    [StringLength(50)]
    [Display(Name = "Hình thức thanh toán")]
    public string PaymentMethod { get; set; } = "Chuyển khoản";

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public List<SalesOrderLineEditModel> Lines { get; set; } = new();
    public List<SelectListItem> CustomerOptions { get; set; } = new();
    public List<SelectListItem> WarehouseOptions { get; set; } = new();
    public List<SelectListItem> ItemOptions { get; set; } = new();
}

public class SalesOrderLineEditModel
{
    public int ItemId { get; set; }
    public decimal Quantity { get; set; } = 1;

    [Display(Name = "Đơn giá bán")]
    public decimal UnitPrice { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}

public class SalesOrderDetailsViewModel
{
    public SalesOrder Order { get; set; } = null!;
    public StockDocument? StockDocument { get; set; }
    public List<Invoice> Invoices { get; set; } = new();
    /// <summary>
    /// Hóa đơn hiệu lực của đơn: đã phát hành, không phải hóa đơn điều chỉnh, không bị CQT từ chối. Danh sách
    /// sắp Id giảm dần nên hóa đơn thay thế (nếu có) đứng trước hóa đơn gốc nó thay thế (4.2).
    /// </summary>
    public Invoice? ActiveInvoice => Invoices.FirstOrDefault(IsActiveInvoice);

    public static bool IsActiveInvoice(Invoice invoice) =>
        invoice.Status == InvoiceStatus.Issued && invoice.Kind != InvoiceKind.Adjustment
                                               && invoice.EInvoiceStatus != EInvoiceStatus.Rejected;
    public Dictionary<string, string> UserNames { get; set; } = new();
    public List<DocumentAttachment> Attachments { get; set; } = new();
}

public class InvoiceListViewModel
{
    public string? Search { get; set; }
    public InvoiceStatus? Status { get; set; }
    public InvoiceType? Type { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public PagedResult<Invoice> Invoices { get; set; } = PagedResult<Invoice>.Empty();
    public decimal IssuedRevenue { get; set; }
    public decimal TaxAmount { get; set; }
    public int IssuedCount { get; set; }
    public int CancelledCount { get; set; }
}

public class InvoiceCreateViewModel
{
    public int SalesOrderId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public DateOnly OrderDate { get; set; }
    public string? StockDocumentNo { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày hóa đơn.")]
    [Display(Name = "Ngày hóa đơn")]
    public DateOnly InvoiceDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Display(Name = "Loại hóa đơn")]
    public InvoiceType Type { get; set; } = InvoiceType.Vat;

    [StringLength(50)]
    [Display(Name = "Hình thức thanh toán")]
    public string PaymentMethod { get; set; } = "Chuyển khoản";

    [StringLength(50)]
    [Display(Name = "Số hợp đồng")]
    public string? ContractNumber { get; set; }

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public decimal Subtotal { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public List<InvoicePreviewLine> Lines { get; set; } = new();
}

public sealed class InvoicePreviewLine
{
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
}

public class InvoiceDetailsViewModel
{
    public Invoice Invoice { get; set; } = null!;
    public SalesOrder? SalesOrder { get; set; }
    public Invoice? ReplacedInvoice { get; set; }

    /// <summary>HĐĐT: hóa đơn điều chỉnh/thay thế lập cho hóa đơn này (kể cả bị từ chối).</summary>
    public List<Invoice> Corrections { get; set; } = new();

    /// <summary>Hóa đơn thay thế đang hiệu lực (không bị từ chối) của hóa đơn này.</summary>
    public Invoice? ReplacedBy => Corrections.FirstOrDefault(x => x.Kind == InvoiceKind.Replacement
                                                                  && x.EInvoiceStatus != EInvoiceStatus.Rejected);

    public bool IsElectronic => Invoice.EInvoiceStatus != EInvoiceStatus.NotApplicable;

    /// <summary>Giá trị trước thuế sau các điều chỉnh chưa bị từ chối.</summary>
    public decimal AdjustedSubtotal => Invoice.Subtotal
        + Corrections.Where(x => x.Kind == InvoiceKind.Adjustment && x.EInvoiceStatus != EInvoiceStatus.Rejected)
            .Sum(x => x.AdjustmentDirection == InvoiceAdjustmentDirection.Decrease ? -x.Subtotal : x.Subtotal);

    public bool CanCorrect => Invoice.EInvoiceStatus == EInvoiceStatus.Accepted && Invoice.Status == InvoiceStatus.Issued
                              && Invoice.Kind != InvoiceKind.Adjustment && ReplacedBy is null;

    /// <summary>Đã có điều chỉnh hiệu lực thì không thay thế nữa (tránh cộng trùng phần điều chỉnh) — tiếp tục điều chỉnh.</summary>
    public bool CanReplace => CanCorrect && !Corrections.Any(x => x.Kind == InvoiceKind.Adjustment
                                                               && x.EInvoiceStatus != EInvoiceStatus.Rejected);
    public Dictionary<string, string> UserNames { get; set; } = new();
    public List<DocumentAttachment> Attachments { get; set; } = new();
}

/// <summary>Form lập hóa đơn thay thế / điều chỉnh (4.2) cho một hóa đơn gốc đã được cấp mã.</summary>
public class InvoiceCorrectionViewModel
{
    public int OriginalId { get; set; }
    public string OriginalNo { get; set; } = string.Empty;
    public string? OriginalTaxAuthorityCode { get; set; }
    public DateOnly OriginalDate { get; set; }
    public string BuyerName { get; set; } = string.Empty;
    public decimal TaxRate { get; set; }
    public decimal OriginalSubtotal { get; set; }
    public decimal AdjustedSubtotal { get; set; }

    /// <summary>True = hóa đơn thay thế; false = hóa đơn điều chỉnh.</summary>
    public bool IsReplacement { get; set; }

    [Display(Name = "Chiều điều chỉnh")]
    public InvoiceAdjustmentDirection Direction { get; set; } = InvoiceAdjustmentDirection.Decrease;

    [Required(ErrorMessage = "Vui lòng chọn ngày hóa đơn.")]
    [Display(Name = "Ngày hóa đơn")]
    public DateOnly InvoiceDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Required(ErrorMessage = "Nhập lý do (sai sót gì trên hóa đơn gốc).")]
    [StringLength(300)]
    [Display(Name = "Lý do")]
    public string? Reason { get; set; }

    public List<InvoiceCorrectionLineModel> Lines { get; set; } = new();
}

public class InvoiceCorrectionLineModel
{
    public int OriginalLineId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal OriginalQuantity { get; set; }
    public decimal OriginalUnitPrice { get; set; }

    [Range(0, 1_000_000_000, ErrorMessage = "Số lượng không hợp lệ.")]
    public decimal Quantity { get; set; }

    [Range(0, 100_000_000_000, ErrorMessage = "Đơn giá không hợp lệ.")]
    public decimal UnitPrice { get; set; }
}

public class EInvoiceTrackingViewModel
{
    public EInvoiceStatus? Status { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public Dictionary<EInvoiceStatus, int> Counts { get; set; } = new();
    public PagedResult<Invoice> Invoices { get; set; } = PagedResult<Invoice>.Empty();
}
