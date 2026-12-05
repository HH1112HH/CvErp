using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace CvErp.Infrastructure.EInvoice;

/// <summary>Hành vi giả lập cho một lần gửi (theo thứ tự đã đặt bằng <see cref="MockEInvoiceProvider.Script"/>).</summary>
public enum MockEInvoiceBehavior
{
    /// <summary>Kiểm tra dữ liệu rồi cấp mã ngay (hoặc từ chối nếu dữ liệu sai).</summary>
    Normal = 0,

    /// <summary>Đã lưu và cấp mã phía nhà cung cấp nhưng ném timeout cho bên gọi.</summary>
    TimeoutAfterAccept = 1,

    /// <summary>Lỗi tạm thời trước khi nhà cung cấp nhận (mất kết nối).</summary>
    TransientFailure = 2,

    /// <summary>Nhận nhưng chưa cấp mã: trả Pending, lần tra cứu kế tiếp mới Accepted.</summary>
    DelayedCode = 3
}

/// <summary>
/// Nhà cung cấp HĐĐT giả lập, tất định để test (4.2). Lưu hóa đơn trong bộ nhớ theo <c>TransactionId</c>
/// (gửi lại cùng mã không sinh bản thứ hai), từ chối MST người mua sai định dạng hoặc tổng tiền âm.
/// Mã CQT giả lập = "M1" + 32 ký tự hex của TransactionId (34 ký tự như mã thật). Không gọi mạng.
/// </summary>
public sealed partial class MockEInvoiceProvider : IEInvoiceProvider
{
    private readonly ConcurrentDictionary<Guid, MockRecord> _records = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<MockEInvoiceBehavior>> _scripts = new();
    private readonly ConcurrentDictionary<Guid, int> _sendCalls = new();

    public string Name => EInvoiceOptions.MockProvider;

    /// <summary>Đặt trước hành vi cho các lần gửi kế tiếp của một giao dịch (hết kịch bản thì Normal).</summary>
    public void Script(Guid transactionId, params MockEInvoiceBehavior[] behaviors)
    {
        var queue = _scripts.GetOrAdd(transactionId, _ => new ConcurrentQueue<MockEInvoiceBehavior>());
        foreach (var behavior in behaviors)
        {
            queue.Enqueue(behavior);
        }
    }

    /// <summary>Số lần bên gọi đã gọi SendAsync cho giao dịch (để test chống gửi trùng).</summary>
    public int SendCalls(Guid transactionId) => _sendCalls.GetValueOrDefault(transactionId);

    /// <summary>Số hóa đơn phía nhà cung cấp đang giữ cho giao dịch (0 hoặc 1).</summary>
    public int StoredCount(Guid transactionId) => _records.ContainsKey(transactionId) ? 1 : 0;

    public Task<EInvoiceProviderResult> SendAsync(EInvoicePayload payload, CancellationToken cancellationToken = default)
    {
        _sendCalls.AddOrUpdate(payload.TransactionId, 1, (_, count) => count + 1);
        if (_records.TryGetValue(payload.TransactionId, out var existing))
        {
            // Idempotent: gửi lại cùng TransactionId trả kết quả đã có, không tạo hóa đơn thứ hai.
            return Task.FromResult(existing.ToResult());
        }

        var behavior = NextBehavior(payload.TransactionId);
        if (behavior == MockEInvoiceBehavior.TransientFailure)
        {
            throw new EInvoiceTransientException("Mất kết nối tới nhà cung cấp HĐĐT (giả lập).");
        }

        var reason = Validate(payload);
        var record = reason is not null
            ? new MockRecord(EInvoiceProviderStatus.Rejected, null, reason, 0)
            : behavior == MockEInvoiceBehavior.DelayedCode
                ? new MockRecord(EInvoiceProviderStatus.Pending, CodeFor(payload.TransactionId), null, 1)
                : new MockRecord(EInvoiceProviderStatus.Accepted, CodeFor(payload.TransactionId), null, 0);
        _records[payload.TransactionId] = record;

        if (behavior == MockEInvoiceBehavior.TimeoutAfterAccept)
        {
            throw new EInvoiceTransientException("Hết thời gian chờ phản hồi từ nhà cung cấp HĐĐT (giả lập, phía nhà cung cấp đã nhận).");
        }

        return Task.FromResult(record.ToResult());
    }

    public Task<EInvoiceProviderResult> GetStatusAsync(Guid transactionId, CancellationToken cancellationToken = default)
    {
        if (!_records.TryGetValue(transactionId, out var record))
        {
            return Task.FromResult(EInvoiceProviderResult.NotFound);
        }

        if (record.Status == EInvoiceProviderStatus.Pending)
        {
            // Mỗi lượt tra cứu giảm số lượt chờ; hết lượt chờ thì cấp mã (DelayedCode: Send trả Pending, lần tra cứu sau Accepted).
            var next = record.PendingChecksLeft <= 1
                ? record with { Status = EInvoiceProviderStatus.Accepted, PendingChecksLeft = 0 }
                : record with { PendingChecksLeft = record.PendingChecksLeft - 1 };
            _records[transactionId] = next;
            return Task.FromResult(next.ToResult());
        }

        return Task.FromResult(record.ToResult());
    }

    private MockEInvoiceBehavior NextBehavior(Guid transactionId) =>
        _scripts.TryGetValue(transactionId, out var queue) && queue.TryDequeue(out var behavior)
            ? behavior
            : MockEInvoiceBehavior.Normal;

    private static string? Validate(EInvoicePayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.BuyerTaxCode) && !TaxCodePattern().IsMatch(payload.BuyerTaxCode.Trim()))
        {
            return $"MST người mua \"{payload.BuyerTaxCode}\" không hợp lệ (cần 10 số hoặc 10 số-3 số).";
        }

        if (payload.TotalAmount < 0 || payload.Lines.Count == 0)
        {
            return "Hóa đơn không có dòng hàng hoặc tổng tiền âm.";
        }

        return null;
    }

    private static string CodeFor(Guid transactionId) => "M1" + transactionId.ToString("N").ToUpperInvariant();

    [GeneratedRegex(@"^\d{10}(-\d{3})?$")]
    private static partial Regex TaxCodePattern();

    private sealed record MockRecord(EInvoiceProviderStatus Status, string? Code, string? Reason, int PendingChecksLeft)
    {
        public EInvoiceProviderResult ToResult() => Status switch
        {
            EInvoiceProviderStatus.Accepted => EInvoiceProviderResult.Accepted(Code!),
            EInvoiceProviderStatus.Rejected => EInvoiceProviderResult.Rejected(Reason!),
            _ => EInvoiceProviderResult.Pending
        };
    }
}
