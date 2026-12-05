using System.Data;
using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.EInvoice;

/// <summary>Một dòng của hóa đơn điều chỉnh/thay thế, tham chiếu dòng hàng của hóa đơn gốc.</summary>
public sealed record InvoiceCorrectionLineInput(int OriginalLineId, decimal Quantity, decimal UnitPrice);

public sealed record InvoiceReplacementInput(DateOnly InvoiceDate, string? Reason, IReadOnlyList<InvoiceCorrectionLineInput> Lines);

public sealed record InvoiceAdjustmentInput(DateOnly InvoiceDate, InvoiceAdjustmentDirection Direction, string? Reason,
    IReadOnlyList<InvoiceCorrectionLineInput> Lines);

/// <summary>
/// Hóa đơn điều chỉnh / thay thế theo NĐ 70/2025 (4.2, D056) — thay cho hủy ở chế độ HĐĐT.
/// Chỉ áp dụng cho hóa đơn gốc đã được CQT cấp mã (Accepted). Mỗi hóa đơn gốc chỉ bị thay thế một lần;
/// hóa đơn điều chỉnh chỉ chứa phần chênh lệch và tổng sau điều chỉnh không được âm. Hóa đơn mới xếp hàng gửi
/// như hóa đơn gốc (không gọi nhà cung cấp trong transaction). Không tạo chứng từ kho (điều chỉnh chỉ về giá trị).
/// </summary>
public class InvoiceCorrectionService
{
    private const int MaxReasonLength = 300;

    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;
    private readonly AuditService _audit;
    private readonly CompanyProfileService _company;
    private readonly SalesService _sales;
    private readonly EInvoiceService _einvoice;

    public InvoiceCorrectionService(AppDbContext db, NumberSequenceService numbers, AuditService audit,
        CompanyProfileService company, SalesService sales, EInvoiceService einvoice)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _company = company;
        _sales = sales;
        _einvoice = einvoice;
    }

    public async Task<Invoice> ReplaceAsync(int originalId, InvoiceReplacementInput input, UserContext user)
    {
        var reason = RequireReason(input.Reason);
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var (series, number, provider) = await AllocateAsync(originalId, input.InvoiceDate);
        var original = await LoadOriginalAsync(originalId);
        await EnsureCorrectableAsync(original, input.InvoiceDate, series);

        if (await _db.Invoices.AnyAsync(x => x.RelatedInvoiceId == original.Id && x.Kind == InvoiceKind.Adjustment
                                             && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            // Thay thế hóa đơn đã có điều chỉnh sẽ cộng trùng phần điều chỉnh vào doanh thu: tiếp tục dùng điều chỉnh.
            throw new BusinessRuleException(
                $"Hóa đơn {original.InvoiceNo} đã có hóa đơn điều chỉnh; tiếp tục lập điều chỉnh thay vì thay thế.");
        }

        var lines = BuildLines(original, input.Lines, "thay thế");
        if (lines.Count == 0)
        {
            throw new BusinessRuleException("Hóa đơn thay thế phải có ít nhất một dòng hàng có số lượng và đơn giá.");
        }

        // Thay thế thường để sửa thông tin người mua/hàng hóa: người mua lấy theo danh mục hiện tại, người bán theo hồ sơ tại ngày lập.
        var profile = await _company.GetAtAsync(input.InvoiceDate) ?? await _company.GetCurrentAsync()
            ?? throw new BusinessRuleException("Chưa cấu hình hồ sơ công ty.");
        var invoice = NewInvoice(original, series, number, provider, input.InvoiceDate, InvoiceKind.Replacement, null, lines, user,
            $"Thay thế hóa đơn {original.InvoiceNo} (mã CQT {original.TaxAuthorityCode}). Lý do: {reason}");
        invoice.SellerName = profile.Name;
        invoice.SellerTaxCode = profile.TaxCode;
        invoice.SellerAddress = profile.Address;
        invoice.SellerPhone = profile.Phone;
        invoice.SellerBankName = profile.BankName;
        invoice.SellerBankAccount = profile.BankAccount;
        invoice.SellerRepresentativeName = profile.RepresentativeName;
        invoice.SellerRepresentativeTitle = profile.RepresentativeTitle;
        if (original.Customer is not null)
        {
            invoice.BuyerName = original.Customer.Name;
            invoice.BuyerTaxCode = original.Customer.TaxCode;
            invoice.BuyerAddress = original.Customer.Address;
            invoice.BuyerContactName = original.Customer.ContactName;
            invoice.BuyerPhone = original.Customer.Phone;
            invoice.BuyerEmail = original.Customer.Email;
        }

        return await SaveAsync(invoice, original, transaction, user, "REPLACE",
            $"Lập hóa đơn thay thế {invoice.InvoiceNo} cho {original.InvoiceNo}: {reason}");
    }

    public async Task<Invoice> AdjustAsync(int originalId, InvoiceAdjustmentInput input, UserContext user)
    {
        var reason = RequireReason(input.Reason);
        if (!Enum.IsDefined(input.Direction))
        {
            throw new BusinessRuleException("Chọn điều chỉnh tăng hoặc giảm.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var (series, number, provider) = await AllocateAsync(originalId, input.InvoiceDate);
        var original = await LoadOriginalAsync(originalId);
        await EnsureCorrectableAsync(original, input.InvoiceDate, series);

        var lines = BuildLines(original, input.Lines, "điều chỉnh");
        if (lines.Count == 0)
        {
            throw new BusinessRuleException("Hóa đơn điều chỉnh phải có ít nhất một dòng chênh lệch khác 0.");
        }

        var subtotal = lines.Sum(x => x.Amount);
        if (input.Direction == InvoiceAdjustmentDirection.Decrease)
        {
            var originalAmounts = original.Lines.GroupBy(x => x.ItemCode).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
            var overLine = lines.FirstOrDefault(x => x.Amount > originalAmounts.GetValueOrDefault(x.ItemCode));
            if (overLine is not null)
            {
                throw new BusinessRuleException(
                    $"Điều chỉnh giảm dòng {overLine.ItemCode} ({overLine.Amount:N0} đ) vượt thành tiền của dòng đó trên hóa đơn gốc.");
            }

            var remaining = await AdjustedSubtotalAsync(original);
            if (subtotal > remaining)
            {
                throw new BusinessRuleException(
                    $"Điều chỉnh giảm {subtotal:N0} đ vượt giá trị còn lại của hóa đơn {original.InvoiceNo} ({remaining:N0} đ, " +
                    "đã tính các hóa đơn điều chỉnh trước). Tổng sau điều chỉnh không được âm.");
            }
        }

        var directionText = input.Direction == InvoiceAdjustmentDirection.Increase ? "tăng" : "giảm";
        var invoice = NewInvoice(original, series, number, provider, input.InvoiceDate, InvoiceKind.Adjustment, input.Direction,
            lines, user, $"Điều chỉnh {directionText} hóa đơn {original.InvoiceNo} (mã CQT {original.TaxAuthorityCode}). Lý do: {reason}");
        return await SaveAsync(invoice, original, transaction, user, "ADJUST",
            $"Lập hóa đơn điều chỉnh {directionText} {invoice.InvoiceNo} cho {original.InvoiceNo}: {subtotal:N0} đ trước thuế. {reason}");
    }

    /// <summary>Giá trị trước thuế sau mọi điều chỉnh chưa bị từ chối của một hóa đơn gốc.</summary>
    public async Task<decimal> AdjustedSubtotalAsync(Invoice original)
    {
        var adjustments = await _db.Invoices.AsNoTracking()
            .Where(x => x.RelatedInvoiceId == original.Id && x.Kind == InvoiceKind.Adjustment
                        && x.EInvoiceStatus != EInvoiceStatus.Rejected)
            .Select(x => new { x.AdjustmentDirection, x.Subtotal })
            .ToListAsync();
        return original.Subtotal
               + adjustments.Where(x => x.AdjustmentDirection == InvoiceAdjustmentDirection.Increase).Sum(x => x.Subtotal)
               - adjustments.Where(x => x.AdjustmentDirection == InvoiceAdjustmentDirection.Decrease).Sum(x => x.Subtotal);
    }

    /// <summary>
    /// Cấp số TRƯỚC khi đọc/khóa hóa đơn (như phát hành, tránh deadlock khóa khoảng Serializable); transaction rollback
    /// thì số không mất.
    /// </summary>
    private async Task<(string Series, int Number, IEInvoiceProvider Provider)> AllocateAsync(int originalId, DateOnly invoiceDate)
    {
        if (!_einvoice.IsEnabled)
        {
            throw new BusinessRuleException(
                "Hóa đơn điều chỉnh/thay thế chỉ dùng ở chế độ hóa đơn điện tử. Chế độ in giấy mô phỏng dùng Hủy và phát hành lại.");
        }

        var provider = _einvoice.GetProvider();
        var type = await _db.Invoices.AsNoTracking().Where(x => x.Id == originalId).Select(x => (InvoiceType?)x.Type)
            .FirstOrDefaultAsync() ?? throw new BusinessRuleException("Không tìm thấy hóa đơn gốc.");
        var series = InvoiceSeries.ForDate(_einvoice.SymbolFor(type).Symbol, invoiceDate);
        var number = await _numbers.NextNumberAsync($"INV-{series}", invoiceDate);
        return (series, number, provider);
    }

    private async Task<Invoice> LoadOriginalAsync(int originalId)
    {
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM dbo.Invoices WITH (UPDLOCK, HOLDLOCK) WHERE Id = {originalId}");
        return await _db.Invoices
                   .Include(x => x.Lines)
                   .Include(x => x.Customer)
                   .FirstOrDefaultAsync(x => x.Id == originalId)
               ?? throw new BusinessRuleException("Không tìm thấy hóa đơn gốc.");
    }

    private async Task EnsureCorrectableAsync(Invoice original, DateOnly invoiceDate, string series)
    {
        if (original.Kind == InvoiceKind.Adjustment)
        {
            throw new BusinessRuleException("Không lập điều chỉnh/thay thế cho chính hóa đơn điều chỉnh; chọn hóa đơn gốc.");
        }

        if (original.Status != InvoiceStatus.Issued || original.EInvoiceStatus != EInvoiceStatus.Accepted)
        {
            throw new BusinessRuleException(
                $"Hóa đơn {original.InvoiceNo} chưa được cơ quan thuế cấp mã nên chưa phát sinh trên hệ thống thuế; " +
                "không lập điều chỉnh/thay thế được.");
        }

        if (await _db.Invoices.AnyAsync(x => x.RelatedInvoiceId == original.Id && x.Kind == InvoiceKind.Replacement
                                             && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            throw new BusinessRuleException($"Hóa đơn {original.InvoiceNo} đã có hóa đơn thay thế; mỗi hóa đơn chỉ bị thay thế một lần.");
        }

        if (invoiceDate < original.InvoiceDate)
        {
            throw new BusinessRuleException("Ngày hóa đơn điều chỉnh/thay thế không được trước ngày hóa đơn gốc.");
        }

        await _sales.EnsureInvoiceDateInSequenceAsync(series, invoiceDate);
    }

    private static List<InvoiceLine> BuildLines(Invoice original, IReadOnlyList<InvoiceCorrectionLineInput> inputs, string purpose)
    {
        var originalLines = original.Lines.ToDictionary(x => x.Id);
        var result = new List<InvoiceLine>();
        foreach (var input in inputs)
        {
            if (!originalLines.TryGetValue(input.OriginalLineId, out var source))
            {
                throw new BusinessRuleException($"Dòng hàng {purpose} không thuộc hóa đơn gốc {original.InvoiceNo}.");
            }

            if (input.Quantity < 0 || input.UnitPrice < 0)
            {
                throw new BusinessRuleException("Số lượng và đơn giá không được âm; chọn chiều tăng/giảm ở đầu phiếu.");
            }

            var quantity = decimal.Round(input.Quantity, 4);
            var unitPrice = decimal.Round(input.UnitPrice, 2);
            var amount = decimal.Round(quantity * unitPrice, 2);
            if (amount == 0)
            {
                continue;
            }

            if (result.Any(x => x.ItemCode == source.ItemCode))
            {
                throw new BusinessRuleException($"Mỗi mặt hàng chỉ nhập một dòng ({source.ItemCode}).");
            }

            result.Add(new InvoiceLine
            {
                ItemId = source.ItemId,
                ItemCode = source.ItemCode,
                ItemName = source.ItemName,
                Unit = source.Unit,
                Quantity = quantity,
                UnitPrice = unitPrice,
                Amount = amount
            });
        }

        return result;
    }

    private static Invoice NewInvoice(Invoice original, string series, int number, IEInvoiceProvider provider, DateOnly date,
        InvoiceKind kind, InvoiceAdjustmentDirection? direction, List<InvoiceLine> lines, UserContext user, string note)
    {
        var subtotal = lines.Sum(x => x.Amount);
        var taxAmount = decimal.Round(subtotal * original.TaxRate / 100m, 0, MidpointRounding.AwayFromZero);
        var total = subtotal + taxAmount;
        return new Invoice
        {
            InvoiceNo = $"{series}-{number:D8}",
            InvoiceNumber = number,
            Series = series,
            Symbol = series,
            FormNumber = original.FormNumber,
            Type = original.Type,
            Status = InvoiceStatus.Issued,
            InvoiceDate = date,
            SalesOrderId = original.SalesOrderId,
            CustomerId = original.CustomerId,
            Kind = kind,
            AdjustmentDirection = direction,
            RelatedInvoiceId = original.Id,
            EInvoiceStatus = EInvoiceStatus.Queued,
            TransactionId = Guid.NewGuid(),
            ProviderName = provider.Name,
            SellerName = original.SellerName,
            SellerTaxCode = original.SellerTaxCode,
            SellerAddress = original.SellerAddress,
            SellerPhone = original.SellerPhone,
            SellerBankName = original.SellerBankName,
            SellerBankAccount = original.SellerBankAccount,
            SellerRepresentativeName = original.SellerRepresentativeName,
            SellerRepresentativeTitle = original.SellerRepresentativeTitle,
            BuyerName = original.BuyerName,
            BuyerTaxCode = original.BuyerTaxCode,
            BuyerAddress = original.BuyerAddress,
            BuyerContactName = original.BuyerContactName,
            BuyerPhone = original.BuyerPhone,
            BuyerEmail = original.BuyerEmail,
            PaymentMethod = original.PaymentMethod,
            Currency = original.Currency,
            ContractNumber = original.ContractNumber,
            Note = note.Length <= 500 ? note : note[..500],
            Subtotal = subtotal,
            TaxRate = original.TaxRate,
            TaxAmount = taxAmount,
            TotalAmount = total,
            AmountInWords = VietnameseNumberToWords.Read(total),
            IssuedById = user.UserId,
            IssuedAt = DateTime.UtcNow,
            Lines = lines
        };
    }

    private async Task<Invoice> SaveAsync(Invoice invoice, Invoice original, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        UserContext user, string action, string description)
    {
        _db.Invoices.Add(invoice);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException?.Message.Contains("IX_Invoices_RelatedInvoiceId_Replacement") == true)
        {
            throw new BusinessRuleException($"Hóa đơn {original.InvoiceNo} vừa được lập hóa đơn thay thế ở phiên khác.");
        }

        await _audit.LogAsync(user, action, nameof(Invoice), invoice.Id.ToString(), description);
        await transaction.CommitAsync();
        return invoice;
    }

    private static string RequireReason(string? reason)
    {
        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new BusinessRuleException("Nhập lý do điều chỉnh/thay thế (sai sót gì trên hóa đơn gốc).");
        }

        return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
    }
}
