using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.EInvoice;

public sealed record EInvoiceDispatchResult(int Processed, int Accepted, int Rejected, int Retrying, int Failed);

internal enum EInvoiceOutcome
{
    Skipped,
    Accepted,
    Pending,
    Rejected,
    Retrying,
    Failed
}

/// <summary>
/// Gửi hóa đơn điện tử (4.2, D056). Phát hành chỉ xếp hàng (<see cref="EInvoiceStatus.Queued"/>), không gọi nhà cung cấp
/// trong transaction phát hành. Mỗi lượt gửi: nhận việc bằng RowVersion → nếu đã từng gửi thì <b>tra trạng thái trước</b>
/// (chống trùng khi timeout sau khi nhà cung cấp đã nhận) → gửi → ghi kết quả. Lỗi tạm thời gửi lại theo backoff
/// 1 → 5 → 15 phút, quá <see cref="EInvoiceOptions.MaxAttempts"/> lần thì "Gửi lỗi" + thông báo.
/// </summary>
public class EInvoiceService
{
    private static readonly UserContext SystemUser = new("system", "Hệ thống HĐĐT");
    private static readonly TimeSpan[] Backoff = { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15) };
    private const int DispatchBatchSize = 50;

    private readonly AppDbContext _db;
    private readonly EInvoiceOptions _options;
    private readonly MockEInvoiceProvider _mock;
    private readonly AuditService _audit;

    public EInvoiceService(AppDbContext db, EInvoiceOptions options, MockEInvoiceProvider mock, AuditService audit)
    {
        _db = db;
        _options = options;
        _mock = mock;
        _audit = audit;
    }

    public bool IsEnabled => _options.IsEnabled;

    public string ProviderName => _options.Provider;

    /// <summary>Nhà cung cấp đang cấu hình; tên chưa được cài đặt thì báo rõ (giống trợ lý 3.5).</summary>
    public IEInvoiceProvider GetProvider() =>
        string.Equals(_options.Provider, EInvoiceOptions.MockProvider, StringComparison.OrdinalIgnoreCase)
            ? _mock
            : throw new BusinessRuleException(
                $"Nhà cung cấp hóa đơn điện tử '{_options.Provider}' chưa được cài đặt trong bản này (chưa kết nối nhà cung cấp thật). " +
                "Dùng EInvoice:Provider = Mock để chạy giả lập hoặc None để giữ hóa đơn in giấy mô phỏng.");

    /// <summary>Mẫu số và ký hiệu TT 78 cho hóa đơn điện tử theo loại.</summary>
    public (string FormNumber, string Symbol) SymbolFor(InvoiceType type) =>
        type == InvoiceType.Sales
            ? (_options.SalesFormNumber, _options.SalesSymbol)
            : (_options.VatFormNumber, _options.VatSymbol);

    /// <summary>
    /// Hạn ký số: không quá 01 ngày làm việc sau ngày lập (NĐ 70/2025). Ngày làm việc bỏ thứ Bảy, Chủ nhật;
    /// chưa có lịch nghỉ lễ.
    /// </summary>
    public static DateOnly SigningDeadline(DateOnly invoiceDate)
    {
        var next = invoiceDate.AddDays(1);
        while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            next = next.AddDays(1);
        }

        return next;
    }

    /// <summary>Job nền: xử lý hóa đơn chờ gửi đến hạn và hóa đơn "Đang gửi" quá hạn chờ.</summary>
    public async Task<EInvoiceDispatchResult> DispatchDueAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
        {
            return new EInvoiceDispatchResult(0, 0, 0, 0, 0);
        }

        var now = DateTime.UtcNow;
        var ids = await _db.Invoices.AsNoTracking()
            .Where(x => (x.EInvoiceStatus == EInvoiceStatus.Queued || x.EInvoiceStatus == EInvoiceStatus.Sending)
                        && (x.NextAttemptAt == null || x.NextAttemptAt <= now))
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .Take(DispatchBatchSize)
            .ToListAsync(cancellationToken);

        var outcomes = new List<EInvoiceOutcome>();
        foreach (var id in ids)
        {
            outcomes.Add(await ProcessAsync(id, manual: false, SystemUser, cancellationToken));
            _db.ChangeTracker.Clear();
        }

        return new EInvoiceDispatchResult(
            outcomes.Count(x => x != EInvoiceOutcome.Skipped),
            outcomes.Count(x => x == EInvoiceOutcome.Accepted),
            outcomes.Count(x => x == EInvoiceOutcome.Rejected),
            outcomes.Count(x => x is EInvoiceOutcome.Retrying or EInvoiceOutcome.Pending),
            outcomes.Count(x => x == EInvoiceOutcome.Failed));
    }

    /// <summary>Nút "Gửi ngay": gửi bỏ qua lịch backoff; hóa đơn "Gửi lỗi" được mở lại một lượt.</summary>
    public async Task<EInvoiceStatus> SendNowAsync(int id, UserContext user, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new BusinessRuleException("Không tìm thấy hóa đơn.");
        if (invoice.EInvoiceStatus is not (EInvoiceStatus.Queued or EInvoiceStatus.Sending or EInvoiceStatus.Failed))
        {
            throw new BusinessRuleException(invoice.EInvoiceStatus switch
            {
                EInvoiceStatus.NotApplicable => "Hóa đơn in giấy mô phỏng, không gửi nhà cung cấp HĐĐT.",
                EInvoiceStatus.Accepted => "Hóa đơn đã được cơ quan thuế cấp mã.",
                _ => "Hóa đơn đã bị từ chối; lập hóa đơn mới cho đơn bán thay vì gửi lại."
            });
        }

        if (invoice.EInvoiceStatus == EInvoiceStatus.Sending && invoice.NextAttemptAt > DateTime.UtcNow)
        {
            // Job nền (hoặc phiên khác) đang gửi/chờ cấp mã: không chạy song song để tránh ghi đè kết quả.
            throw new BusinessRuleException(
                $"Hóa đơn {invoice.InvoiceNo} đang được gửi hoặc chờ cơ quan thuế cấp mã; thử lại sau {invoice.NextAttemptAt.Value.ToLocalTime():HH:mm:ss}.");
        }

        if (invoice.EInvoiceStatus == EInvoiceStatus.Failed)
        {
            invoice.EInvoiceStatus = EInvoiceStatus.Queued;
            invoice.NextAttemptAt = null;
            await SaveClaimAsync(invoice, cancellationToken);
            _db.ChangeTracker.Clear();
        }

        await ProcessAsync(id, manual: true, user, cancellationToken);
        return await _db.Invoices.AsNoTracking().Where(x => x.Id == id).Select(x => x.EInvoiceStatus)
            .SingleAsync(cancellationToken);
    }

    private async Task<EInvoiceOutcome> ProcessAsync(int id, bool manual, UserContext user, CancellationToken cancellationToken)
    {
        var invoice = await _db.Invoices
            .Include(x => x.Lines)
            .Include(x => x.RelatedInvoice)
            .Include(x => x.SalesOrder)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        var now = DateTime.UtcNow;
        if (invoice is null
            || invoice.EInvoiceStatus is not (EInvoiceStatus.Queued or EInvoiceStatus.Sending)
            || (!manual && invoice.NextAttemptAt > now))
        {
            return EInvoiceOutcome.Skipped;
        }

        var provider = GetProvider();
        var transactionId = invoice.TransactionId
            ?? throw new BusinessRuleException($"Hóa đơn {invoice.InvoiceNo} thiếu mã giao dịch gửi HĐĐT.");
        // Đã từng gọi SendAsync (SentAt ghi TRƯỚC khi gửi): có thể nhà cung cấp đã nhận → phải tra trạng thái trước.
        var alreadyTried = invoice.SentAt is not null;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var expired = today > SigningDeadline(invoice.InvoiceDate);

        if (!alreadyTried && expired)
        {
            try
            {
                return await RejectAsync(invoice, SigningExpiredMessage(invoice), user, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return EInvoiceOutcome.Skipped;
            }
        }

        // Nhận việc: chuyển "Đang gửi" và lưu ngay (RowVersion) để job nền và nút "Gửi ngay" không cùng gửi.
        invoice.EInvoiceStatus = EInvoiceStatus.Sending;
        invoice.NextAttemptAt = now.AddSeconds(Math.Max(1, _options.SendingTimeoutSeconds));
        invoice.ProviderName = provider.Name;
        if (!await SaveClaimAsync(invoice, cancellationToken))
        {
            return EInvoiceOutcome.Skipped;
        }

        try
        {
            EInvoiceProviderResult result;
            var sentThisRound = false;
            try
            {
                // Đã từng gửi (có thể timeout sau khi nhà cung cấp đã nhận): luôn tra trạng thái trước khi gửi lại.
                result = alreadyTried
                    ? await provider.GetStatusAsync(transactionId, cancellationToken)
                    : EInvoiceProviderResult.NotFound;
                if (result.Status == EInvoiceProviderStatus.NotFound)
                {
                    if (expired)
                    {
                        return await RejectAsync(invoice, SigningExpiredMessage(invoice), user, cancellationToken);
                    }

                    // Chỉ lần gọi SendAsync thật mới tính một lần gửi; tra trạng thái "đang chờ cấp mã" không tốn lượt.
                    invoice.SendAttempts++;
                    invoice.SentAt = DateTime.UtcNow;
                    if (!await SaveClaimAsync(invoice, cancellationToken))
                    {
                        return EInvoiceOutcome.Skipped;
                    }

                    sentThisRound = true;
                    result = await provider.SendAsync(BuildPayload(invoice, transactionId), cancellationToken);
                }
            }
            catch (Exception exception) when (IsTransient(exception, cancellationToken))
            {
                // Lỗi khi tra trạng thái (chưa gửi lượt này) cũng tính một lượt để không thử mãi khi mất kết nối.
                if (!sentThisRound)
                {
                    invoice.SendAttempts++;
                }

                return await RetryOrFailAsync(invoice, exception.Message, user, cancellationToken);
            }

            return result.Status switch
            {
                EInvoiceProviderStatus.Accepted when !string.IsNullOrWhiteSpace(result.TaxAuthorityCode) =>
                    await AcceptAsync(invoice, result.TaxAuthorityCode, user, cancellationToken),
                EInvoiceProviderStatus.Rejected => await RejectAsync(invoice, result.Reason ?? "Nhà cung cấp từ chối hóa đơn.", user, cancellationToken),
                // Accepted mà thiếu mã CQT: coi như chưa cấp mã, tra lại sau.
                _ => await PendingAsync(invoice, cancellationToken)
            };
        }
        catch (DbUpdateConcurrencyException)
        {
            // Phiên khác vừa ghi kết quả cho hóa đơn này; kết quả của phiên kia được giữ.
            return EInvoiceOutcome.Skipped;
        }
        catch (Exception exception) when (exception is not BusinessRuleException
                                          && !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // Lỗi không lường trước (dữ liệu, ánh xạ...): không để hóa đơn kẹt "Đang gửi" và chặn cả lô — tính như một lần thất bại.
            _db.ChangeTracker.Clear();
            var fresh = await _db.Invoices.Include(x => x.SalesOrder).FirstAsync(x => x.Id == id, cancellationToken);
            fresh.SendAttempts++;
            return await RetryOrFailAsync(fresh, $"Lỗi khi gửi: {exception.Message}", user, cancellationToken);
        }
    }

    private async Task<EInvoiceOutcome> AcceptAsync(Invoice invoice, string code, UserContext user, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        invoice.EInvoiceStatus = EInvoiceStatus.Accepted;
        invoice.TaxAuthorityCode = code;
        invoice.SignedAt ??= now;
        invoice.AcceptedAt = now;
        invoice.LastError = null;
        invoice.NextAttemptAt = null;
        await ResolveNotificationAsync(invoice.Id, now, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.LogAsync(user, "EINVOICE_ACCEPTED", nameof(Invoice), invoice.Id.ToString(),
            $"Hóa đơn {invoice.InvoiceNo} được cấp mã CQT {code} sau {invoice.SendAttempts} lượt gửi ({invoice.ProviderName})");
        return EInvoiceOutcome.Accepted;
    }

    private async Task<EInvoiceOutcome> PendingAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        invoice.EInvoiceStatus = EInvoiceStatus.Sending;
        invoice.LastError = "Nhà cung cấp đã nhận, đang chờ cơ quan thuế cấp mã.";
        invoice.NextAttemptAt = DateTime.UtcNow.AddSeconds(Math.Max(1, _options.PendingRecheckSeconds));
        await _db.SaveChangesAsync(cancellationToken);
        return EInvoiceOutcome.Pending;
    }

    /// <summary>Bị từ chối: không sửa hóa đơn đã gửi; hóa đơn gốc bị từ chối mở lại đơn bán để lập hóa đơn mới.</summary>
    private async Task<EInvoiceOutcome> RejectAsync(Invoice invoice, string reason, UserContext user, CancellationToken cancellationToken)
    {
        invoice.EInvoiceStatus = EInvoiceStatus.Rejected;
        invoice.LastError = reason;
        invoice.NextAttemptAt = null;
        if (invoice.Kind == InvoiceKind.Original && invoice.SalesOrder?.Status == SalesOrderStatus.Invoiced)
        {
            invoice.SalesOrder.Status = SalesOrderStatus.Confirmed;
        }

        await RaiseNotificationAsync(invoice, "Hóa đơn điện tử bị từ chối",
            $"{invoice.InvoiceNo}: {reason}", NotificationSeverity.Warning, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.LogAsync(user, "EINVOICE_REJECTED", nameof(Invoice), invoice.Id.ToString(),
            $"Hóa đơn {invoice.InvoiceNo} bị từ chối: {reason}");
        return EInvoiceOutcome.Rejected;
    }

    private async Task<EInvoiceOutcome> RetryOrFailAsync(Invoice invoice, string error, UserContext user, CancellationToken cancellationToken)
    {
        invoice.LastError = Truncate(error, 1000);
        if (invoice.SendAttempts >= Math.Max(1, _options.MaxAttempts))
        {
            invoice.EInvoiceStatus = EInvoiceStatus.Failed;
            invoice.NextAttemptAt = null;
            await RaiseNotificationAsync(invoice, "Gửi hóa đơn điện tử thất bại",
                $"{invoice.InvoiceNo}: đã gửi {invoice.SendAttempts} lần không thành công ({invoice.LastError}). Kiểm tra kết nối rồi bấm \"Gửi lại\".",
                NotificationSeverity.Critical, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            await _audit.LogAsync(user, "EINVOICE_FAILED", nameof(Invoice), invoice.Id.ToString(),
                $"Dừng gửi hóa đơn {invoice.InvoiceNo} sau {invoice.SendAttempts} lần: {invoice.LastError}");
            return EInvoiceOutcome.Failed;
        }

        // Có thể nhà cung cấp đã nhận: giữ SendAttempts > 0 để lượt sau tra trạng thái trước khi gửi lại.
        invoice.EInvoiceStatus = EInvoiceStatus.Queued;
        invoice.NextAttemptAt = DateTime.UtcNow + Backoff[Math.Min(invoice.SendAttempts, Backoff.Length) - 1];
        await _db.SaveChangesAsync(cancellationToken);
        return EInvoiceOutcome.Retrying;
    }

    private async Task<bool> SaveClaimAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private async Task RaiseNotificationAsync(Invoice invoice, string title, string message, NotificationSeverity severity,
        CancellationToken cancellationToken)
    {
        var key = DedupKey(invoice.Id);
        var existing = await _db.Notifications.FirstOrDefaultAsync(x => x.DedupKey == key && x.IsActive, cancellationToken);
        if (existing is not null)
        {
            existing.Title = title;
            existing.Message = Truncate(message, 500)!;
            existing.Severity = severity;
            return;
        }

        _db.Notifications.Add(new Notification
        {
            Title = title,
            Message = Truncate(message, 500)!,
            Category = NotificationCategory.EInvoice,
            Severity = severity,
            LinkUrl = $"/Invoices/Details/{invoice.Id}",
            DedupKey = key,
            CreatedAt = DateTime.UtcNow
        });
    }

    private async Task ResolveNotificationAsync(int invoiceId, DateTime now, CancellationToken cancellationToken)
    {
        var key = DedupKey(invoiceId);
        var open = await _db.Notifications.Where(x => x.DedupKey == key && x.IsActive).ToListAsync(cancellationToken);
        foreach (var notification in open)
        {
            notification.IsActive = false;
            notification.ResolvedAt = now;
        }
    }

    private static EInvoicePayload BuildPayload(Invoice invoice, Guid transactionId) => new(
        transactionId,
        invoice.InvoiceNo,
        invoice.FormNumber,
        invoice.Symbol,
        invoice.InvoiceNumber,
        invoice.InvoiceDate,
        invoice.Kind,
        invoice.AdjustmentDirection,
        invoice.RelatedInvoice?.InvoiceNo,
        invoice.RelatedInvoice?.TaxAuthorityCode,
        invoice.SellerTaxCode,
        invoice.BuyerName,
        invoice.BuyerTaxCode,
        invoice.Subtotal,
        invoice.TaxRate,
        invoice.TaxAmount,
        invoice.TotalAmount,
        invoice.Lines.Select(x => new EInvoicePayloadLine(x.ItemCode, x.ItemName, x.Unit, x.Quantity, x.UnitPrice, x.Amount))
            .ToList());

    private static bool IsTransient(Exception exception, CancellationToken cancellationToken) =>
        exception is EInvoiceTransientException or TimeoutException or HttpRequestException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static string SigningExpiredMessage(Invoice invoice) =>
        $"Quá hạn ký số: hóa đơn lập ngày {invoice.InvoiceDate:dd/MM/yyyy} phải ký và gửi chậm nhất " +
        $"{SigningDeadline(invoice.InvoiceDate):dd/MM/yyyy} (01 ngày làm việc, NĐ 70/2025). Lập hóa đơn mới với ngày hợp lệ.";

    private static string DedupKey(int invoiceId) => $"einvoice:invoice:{invoiceId}";

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
