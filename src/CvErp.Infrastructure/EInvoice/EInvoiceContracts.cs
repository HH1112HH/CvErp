using CvErp.Domain.Enums;

namespace CvErp.Infrastructure.EInvoice;

/// <summary>
/// Cấu hình hóa đơn điện tử (4.2, D056). <c>None</c> giữ chế độ in giấy mô phỏng của 2.9; <c>Mock</c> bật luồng
/// HĐĐT với nhà cung cấp giả lập. Nhà cung cấp thật (Misa/Viettel/VNPT...) chưa được cài đặt — tài khoản/API key
/// sau này lấy từ biến môi trường hoặc user-secrets, không để trong appsettings.
/// Đăng ký singleton (một thể hiện cho cả ứng dụng) để test có thể bật/tắt chế độ khi chạy.
/// </summary>
public sealed class EInvoiceOptions
{
    public const string SectionName = "EInvoice";
    public const string NoneProvider = "None";
    public const string MockProvider = "Mock";

    public string Provider { get; set; } = NoneProvider;

    /// <summary>Số lần gửi tối đa trước khi chuyển "Gửi lỗi" chờ người dùng gửi lại.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Chu kỳ job gửi nền (giây); 0 = tắt job nền (test gọi dispatcher trực tiếp).</summary>
    public int DispatchIntervalSeconds { get; set; } = 30;

    /// <summary>Quá thời gian này mà hóa đơn vẫn "Đang gửi" thì lượt sau tra trạng thái lại.</summary>
    public int SendingTimeoutSeconds { get; set; } = 120;

    /// <summary>Hóa đơn nhà cung cấp trả "đang chờ cấp mã": tra lại sau số giây này.</summary>
    public int PendingRecheckSeconds { get; set; } = 60;

    /// <summary>Mẫu số/ký hiệu theo TT 78: mẫu 1 ký tự, ký hiệu 6 ký tự (C = có mã, 2 số năm, T + 2 ký tự).</summary>
    public string VatFormNumber { get; set; } = "1";
    public string VatSymbol { get; set; } = "C26TAA";
    public string SalesFormNumber { get; set; } = "2";
    public string SalesSymbol { get; set; } = "C26TBA";

    public bool IsEnabled => !string.Equals(Provider, NoneProvider, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Điểm cắm nhà cung cấp HĐĐT. Nhà cung cấp thật chỉ cần cài đặt interface này.</summary>
public interface IEInvoiceProvider
{
    string Name { get; }

    /// <summary>
    /// Gửi hóa đơn; <see cref="EInvoicePayload.TransactionId"/> là khóa idempotency. Lỗi tạm thời (timeout, mạng)
    /// ném <see cref="EInvoiceTransientException"/> — có thể phía nhà cung cấp đã nhận, nên lần sau phải tra trạng thái trước.
    /// </summary>
    Task<EInvoiceProviderResult> SendAsync(EInvoicePayload payload, CancellationToken cancellationToken = default);

    Task<EInvoiceProviderResult> GetStatusAsync(Guid transactionId, CancellationToken cancellationToken = default);
}

public enum EInvoiceProviderStatus
{
    NotFound = 0,
    Pending = 1,
    Accepted = 2,
    Rejected = 3
}

public sealed record EInvoiceProviderResult(EInvoiceProviderStatus Status, string? TaxAuthorityCode = null, string? Reason = null)
{
    public static EInvoiceProviderResult NotFound { get; } = new(EInvoiceProviderStatus.NotFound);
    public static EInvoiceProviderResult Pending { get; } = new(EInvoiceProviderStatus.Pending);
    public static EInvoiceProviderResult Accepted(string code) => new(EInvoiceProviderStatus.Accepted, code);
    public static EInvoiceProviderResult Rejected(string reason) => new(EInvoiceProviderStatus.Rejected, Reason: reason);
}

public sealed record EInvoicePayloadLine(string ItemCode, string ItemName, string Unit, decimal Quantity, decimal UnitPrice,
    decimal Amount);

public sealed record EInvoicePayload(
    Guid TransactionId,
    string InvoiceNo,
    string FormNumber,
    string Symbol,
    int Number,
    DateOnly InvoiceDate,
    InvoiceKind Kind,
    InvoiceAdjustmentDirection? AdjustmentDirection,
    string? RelatedInvoiceNo,
    string? RelatedTaxAuthorityCode,
    string? SellerTaxCode,
    string BuyerName,
    string? BuyerTaxCode,
    decimal Subtotal,
    decimal TaxRate,
    decimal TaxAmount,
    decimal TotalAmount,
    IReadOnlyList<EInvoicePayloadLine> Lines);

/// <summary>Lỗi tạm thời khi gọi nhà cung cấp (timeout, mất kết nối): gửi lại theo backoff.</summary>
public sealed class EInvoiceTransientException : Exception
{
    public EInvoiceTransientException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
