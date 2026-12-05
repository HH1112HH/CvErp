using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Hóa đơn GTGT/bán hàng. Mọi thông tin pháp lý của bên bán, bên mua và
/// hàng hóa được snapshot tại thời điểm phát hành; sửa danh mục sau đó
/// không làm thay đổi bản in của hóa đơn cũ.
/// </summary>
public class Invoice
{
    public int Id { get; set; }

    /// <summary>Mã nội bộ duy nhất, ví dụ AA/26E-0000001.</summary>
    public string InvoiceNo { get; set; } = string.Empty;

    /// <summary>Số hóa đơn tăng liên tục trong từng series.</summary>
    public int InvoiceNumber { get; set; }

    /// <summary>Series dùng để cấp số; mỗi series có dãy số riêng.</summary>
    public string Series { get; set; } = string.Empty;

    /// <summary>Ký hiệu in trên hóa đơn (mặc định bằng series).</summary>
    public string Symbol { get; set; } = string.Empty;

    /// <summary>Mẫu số hóa đơn, ví dụ 01GTKT0/001.</summary>
    public string FormNumber { get; set; } = string.Empty;

    public InvoiceType Type { get; set; } = InvoiceType.Vat;
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;
    public DateOnly InvoiceDate { get; set; }

    public int? SalesOrderId { get; set; }
    public SalesOrder? SalesOrder { get; set; }

    /// <summary>Hóa đơn bị thay thế (khi hóa đơn trước đã hủy); null với hóa đơn đầu tiên.</summary>
    public int? ReplacesInvoiceId { get; set; }
    public Invoice? ReplacesInvoice { get; set; }

    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public string SellerName { get; set; } = string.Empty;
    public string? SellerTaxCode { get; set; }
    public string? SellerAddress { get; set; }
    public string? SellerPhone { get; set; }
    public string? SellerBankName { get; set; }
    public string? SellerBankAccount { get; set; }
    public string? SellerRepresentativeName { get; set; }
    public string? SellerRepresentativeTitle { get; set; }

    public string BuyerName { get; set; } = string.Empty;
    public string? BuyerTaxCode { get; set; }
    public string? BuyerAddress { get; set; }
    public string? BuyerContactName { get; set; }
    public string? BuyerPhone { get; set; }
    public string? BuyerEmail { get; set; }

    public string PaymentMethod { get; set; } = "Chuyển khoản";
    public string Currency { get; set; } = "VND";
    public string? ContractNumber { get; set; }
    public string? Note { get; set; }

    public decimal Subtotal { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string? AmountInWords { get; set; }

    public string IssuedById { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public string? CancelledById { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    // ----- Hóa đơn điện tử (4.2, D056) -----

    public InvoiceKind Kind { get; set; } = InvoiceKind.Original;

    /// <summary>Chỉ khi <see cref="Kind"/> = Adjustment: điều chỉnh tăng hay giảm.</summary>
    public InvoiceAdjustmentDirection? AdjustmentDirection { get; set; }

    /// <summary>Hóa đơn gốc bị điều chỉnh/thay thế (HĐĐT). Hủy–lập lại ở chế độ in giấy vẫn dùng <see cref="ReplacesInvoiceId"/>.</summary>
    public int? RelatedInvoiceId { get; set; }
    public Invoice? RelatedInvoice { get; set; }

    public EInvoiceStatus EInvoiceStatus { get; set; } = EInvoiceStatus.NotApplicable;

    /// <summary>Khóa idempotency gửi sang nhà cung cấp; sinh một lần khi phát hành.</summary>
    public Guid? TransactionId { get; set; }

    public string? ProviderName { get; set; }
    public string? TaxAuthorityCode { get; set; }
    public DateTime? SignedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public int SendAttempts { get; set; }
    public string? LastError { get; set; }
    public DateTime? NextAttemptAt { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<InvoiceLine> Lines { get; set; } = new();
}

/// <summary>Dòng hàng hóa trên hóa đơn, giữ nguyên mã/tên/ĐVT tại thời điểm phát hành.</summary>
public class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int? ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}
