using System.Data;
using CvErp.Domain.Documents;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.EInvoice;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record SalesOrderLineInput(int ItemId, decimal Quantity, decimal UnitPrice, string? Note);

public sealed record SalesOrderInput(DateOnly OrderDate, int CustomerId, int WarehouseId, decimal TaxRate,
    string? PaymentMethod, string? Note, IReadOnlyList<SalesOrderLineInput> Lines);

public sealed record InvoiceInput(DateOnly InvoiceDate, InvoiceType Type, string? PaymentMethod,
    string? ContractNumber, string? Note);

/// <summary>
/// Nghiệp vụ bán hàng: đơn bán, phiếu xuất bán tái dùng tồn kho/lô hiện có,
/// và hóa đơn GTGT/bán hàng theo Nghị định 123/2020/NĐ-CP.
/// Số hóa đơn tăng liên tục trong từng series, không dùng lại số của hóa đơn hủy.
/// </summary>
public class SalesService
{
    private readonly AppDbContext _db;
    private readonly NumberSequenceService _numbers;
    private readonly LotService _lots;
    private readonly AuditService _audit;
    private readonly CompanyProfileService _company;
    private readonly DocumentTemplateService _templates;
    private readonly EInvoiceService _einvoice;

    public SalesService(AppDbContext db, NumberSequenceService numbers, LotService lots,
        AuditService audit, CompanyProfileService company, DocumentTemplateService templates, EInvoiceService einvoice)
    {
        _einvoice = einvoice;
        _db = db;
        _numbers = numbers;
        _lots = lots;
        _audit = audit;
        _company = company;
        _templates = templates;
    }

    public async Task<SalesOrder> CreateOrderAsync(SalesOrderInput input, UserContext user)
    {
        var data = await NormalizeAsync(input);
        var order = new SalesOrder
        {
            OrderNo = await _numbers.NextAsync(DocumentPrefixes.SalesOrder, data.OrderDate),
            Status = SalesOrderStatus.Draft,
            OrderDate = data.OrderDate,
            CustomerId = data.CustomerId,
            WarehouseId = data.WarehouseId,
            TaxRate = data.TaxRate,
            PaymentMethod = data.PaymentMethod,
            Note = data.Note,
            TotalAmount = data.TotalAmount,
            TaxAmount = data.TaxAmount,
            GrandTotal = data.GrandTotal,
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        };
        foreach (var line in data.Lines)
        {
            order.Lines.Add(new SalesOrderLine
            {
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                Note = line.Note
            });
        }

        _db.SalesOrders.Add(order);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CREATE", nameof(SalesOrder), order.Id.ToString(),
            $"Tạo đơn bán {order.OrderNo} cho khách hàng {data.CustomerName}");

        return order;
    }

    public async Task<SalesOrder> UpdateOrderAsync(int id, SalesOrderInput input, UserContext user)
    {
        var order = await _db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn bán hàng.");

        if (order.Status != SalesOrderStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ đơn bán nháp mới được chỉnh sửa.");
        }

        var data = await NormalizeAsync(input);
        order.OrderDate = data.OrderDate;
        order.CustomerId = data.CustomerId;
        order.WarehouseId = data.WarehouseId;
        order.TaxRate = data.TaxRate;
        order.PaymentMethod = data.PaymentMethod;
        order.Note = data.Note;
        order.TotalAmount = data.TotalAmount;
        order.TaxAmount = data.TaxAmount;
        order.GrandTotal = data.GrandTotal;

        _db.SalesOrderLines.RemoveRange(order.Lines);
        order.Lines.Clear();
        foreach (var line in data.Lines)
        {
            order.Lines.Add(new SalesOrderLine
            {
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                Note = line.Note
            });
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn bán vừa được người khác xử lý. Vui lòng tải lại trang.");
        }

        await _audit.LogAsync(user, "UPDATE", nameof(SalesOrder), order.Id.ToString(),
            $"Cập nhật đơn bán {order.OrderNo}");
        return order;
    }

    /// <summary>
    /// Xác nhận đơn bán và sinh phiếu xuất kho Nháp để đi qua đúng luồng
    /// maker–checker của 2.7. Hàng quản lý lô được phân bổ FEFO tự động;
    /// nếu chưa đủ tồn lô, dòng thiếu được để trống lô để thủ kho bổ sung.
    /// </summary>
    public async Task<SalesOrder> ConfirmOrderAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var order = await _db.SalesOrders
            .Include(x => x.Customer)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.StockDocument)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn bán hàng.");

        if (order.Status != SalesOrderStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ đơn bán nháp mới được xác nhận.");
        }

        if (order.Lines.Count == 0)
        {
            throw new BusinessRuleException("Đơn bán chưa có dòng hàng hóa.");
        }

        var issue = await BuildIssueAsync(order, user);
        order.StockDocument = issue;
        order.Status = SalesOrderStatus.Confirmed;
        order.ConfirmedById = user.UserId;
        order.ConfirmedAt = DateTime.UtcNow;

        try
        {
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "CONFIRM", nameof(SalesOrder), order.Id.ToString(),
                $"Xác nhận đơn bán {order.OrderNo} · sinh phiếu xuất {issue.DocumentNo}");
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn bán vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new BusinessRuleException("Đơn bán vừa được xác nhận ở phiên khác. Vui lòng tải lại trang.");
        }

        return order;
    }

    /// <summary>
    /// Phiếu xuất bán sinh từ đơn bán chỉ được đổi lô/tách dòng: kho xuất và tổng số lượng
    /// từng mặt hàng phải giữ đúng như đơn bán, vì hóa đơn lập theo dòng đơn bán.
    /// Phiếu không gắn đơn bán thì không bị ràng buộc.
    /// </summary>
    public async Task EnsureLinkedIssueEditAllowedAsync(int stockDocumentId, int warehouseId,
        IEnumerable<(int ItemId, decimal Quantity)> lines)
    {
        var order = await _db.SalesOrders.AsNoTracking()
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.StockDocumentId == stockDocumentId
                                      && x.Status != SalesOrderStatus.Cancelled);
        if (order is null)
        {
            return;
        }

        if (warehouseId != order.WarehouseId)
        {
            throw new BusinessRuleException(
                $"Phiếu xuất thuộc đơn bán {order.OrderNo}: không được đổi kho xuất. Hãy hủy phiếu rồi tạo lại phiếu xuất từ đơn bán.");
        }

        EnsureQuantitiesMatchOrder(order, lines,
            $"Phiếu xuất thuộc đơn bán {order.OrderNo}: chỉ được đổi lô hoặc tách dòng, tổng số lượng từng mặt hàng phải đúng như đơn bán.");
    }

    /// <summary>
    /// Số hóa đơn cấp tăng dần theo series nên ngày hóa đơn cũng phải tăng dần:
    /// không lập hóa đơn ở tương lai, không lùi ngày trước hóa đơn mới nhất cùng series
    /// (tính cả hóa đơn đã hủy vì số của chúng vẫn giữ). Chạy trong transaction
    /// Serializable của <see cref="IssueInvoiceAsync"/> nên đọc MAX ổn định.
    /// </summary>
    internal async Task EnsureInvoiceDateInSequenceAsync(string series, DateOnly invoiceDate)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (invoiceDate > today)
        {
            throw new BusinessRuleException(
                $"Ngày hóa đơn {invoiceDate:dd/MM/yyyy} ở tương lai; chỉ được lập hóa đơn đến ngày {today:dd/MM/yyyy}.");
        }

        var latest = await _db.Invoices.AsNoTracking()
            .Where(x => x.Series == series)
            .MaxAsync(x => (DateOnly?)x.InvoiceDate);
        if (latest is not null && invoiceDate < latest.Value)
        {
            throw new BusinessRuleException(
                $"Ngày hóa đơn {invoiceDate:dd/MM/yyyy} sớm hơn hóa đơn gần nhất của ký hiệu {series} " +
                $"({latest.Value:dd/MM/yyyy}). Số hóa đơn tăng dần nên ngày hóa đơn không được lùi.");
        }
    }

    private static void EnsureQuantitiesMatchOrder(SalesOrder order,
        IEnumerable<(int ItemId, decimal Quantity)> lines, string message)
    {
        var expected = order.Lines.GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var actual = lines.GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var matches = expected.Count == actual.Count
                      && expected.All(x => actual.TryGetValue(x.Key, out var quantity) && quantity == x.Value);
        if (!matches)
        {
            throw new BusinessRuleException(message);
        }
    }

    /// <summary>Tạo lại phiếu xuất bán khi phiếu cũ đã bị hủy và đơn vẫn còn hiệu lực.</summary>
    public async Task<SalesOrder> RecreateStockIssueAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var order = await _db.SalesOrders
            .Include(x => x.Customer)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.StockDocument)
            .Include(x => x.Invoices)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn bán hàng.");

        if (order.Status != SalesOrderStatus.Confirmed)
        {
            throw new BusinessRuleException("Chỉ đơn đã xác nhận mới được tạo phiếu xuất bán.");
        }

        if (order.Invoices.Any(x => x.Status == InvoiceStatus.Issued && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            throw new BusinessRuleException("Đơn đã phát hành hóa đơn, không thể tạo lại phiếu xuất.");
        }

        if (order.StockDocument is not null && order.StockDocument.Status != DocumentStatus.Cancelled)
        {
            throw new BusinessRuleException("Đơn đã có phiếu xuất kho đang xử lý.");
        }

        var issue = await BuildIssueAsync(order, user);
        order.StockDocument = issue;

        try
        {
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "REISSUE", nameof(SalesOrder), order.Id.ToString(),
                $"Tạo lại phiếu xuất {issue.DocumentNo} cho đơn {order.OrderNo}");
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn bán vừa được người khác xử lý. Vui lòng tải lại trang.");
        }

        return order;
    }

    public async Task CancelOrderAsync(int id, string? reason, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var order = await _db.SalesOrders
            .Include(x => x.StockDocument)
            .Include(x => x.Invoices)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy đơn bán hàng.");

        if (order.Status is SalesOrderStatus.Invoiced or SalesOrderStatus.Cancelled)
        {
            throw new BusinessRuleException("Đơn đã phát hành hóa đơn hoặc đã hủy, không thể hủy.");
        }

        if (order.Invoices.Any(x => x.Status == InvoiceStatus.Issued && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            throw new BusinessRuleException("Đơn đã có hóa đơn hiệu lực, hãy hủy hóa đơn trước khi hủy đơn.");
        }

        if (order.StockDocument?.Status == DocumentStatus.Posted)
        {
            throw new BusinessRuleException("Hàng đã xuất kho, không thể hủy đơn bán. Phiên bản hiện tại chưa có luồng trả hàng bán; hàng trả về cần lập phiếu nhập kho riêng.");
        }

        if (order.StockDocument is not null && order.StockDocument.Status != DocumentStatus.Cancelled)
        {
            order.StockDocument.Status = DocumentStatus.Cancelled;
            order.StockDocument.CancelledById = user.UserId;
            order.StockDocument.CancelledAt = DateTime.UtcNow;
            order.StockDocument.CancelReason = "Hủy theo đơn bán " + order.OrderNo;
        }

        order.Status = SalesOrderStatus.Cancelled;
        order.CancelledById = user.UserId;
        order.CancelledAt = DateTime.UtcNow;
        order.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();

        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(SalesOrder), order.Id.ToString(),
            $"Hủy đơn bán {order.OrderNo}: {order.CancelReason}");
        await transaction.CommitAsync();
    }

    /// <summary>
    /// Phát hành hóa đơn GTGT/bán hàng. Chỉ cho phép khi phiếu xuất bán đã ghi sổ;
    /// mọi thông tin bên bán, bên mua và hàng hóa được snapshot tại thời điểm phát hành.
    /// </summary>
    public async Task<Invoice> IssueInvoiceAsync(int salesOrderId, InvoiceInput input, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        var order = await _db.SalesOrders
            .Include(x => x.Customer)
            .Include(x => x.StockDocument).ThenInclude(x => x!.Lines)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == salesOrderId)
            ?? throw new BusinessRuleException("Không tìm thấy đơn bán hàng.");

        if (order.Status != SalesOrderStatus.Confirmed)
        {
            throw new BusinessRuleException("Chỉ đơn đã xác nhận mới được phát hành hóa đơn.");
        }

        if (order.StockDocument is null || order.StockDocument.Status != DocumentStatus.Posted)
        {
            throw new BusinessRuleException(
                "Phiếu xuất bán chưa được ghi sổ. Thủ kho phải ghi sổ phiếu xuất trước khi phát hành hóa đơn.");
        }

        // Hóa đơn lập theo dòng đơn bán, nên số lượng thực xuất phải khớp đơn.
        EnsureQuantitiesMatchOrder(order,
            order.StockDocument.Lines.Select(x => (x.ItemId, x.Quantity)),
            $"Số lượng đã xuất trên phiếu {order.StockDocument.DocumentNo} lệch với đơn bán {order.OrderNo}. " +
            "Không thể phát hành hóa đơn theo đơn bán khi hàng chưa xuất đủ.");

        var type = input.Type == InvoiceType.Sales ? InvoiceType.Sales : InvoiceType.Vat;
        var kind = type == InvoiceType.Vat ? DocumentTemplateKind.InvoiceVat : DocumentTemplateKind.InvoiceSales;
        var template = await _templates.ResolveForPrintAsync(kind, null);
        var content = DocumentTemplateJson.Read(template);
        var formNumber = content.Header.FormNumber
                         ?? (type == InvoiceType.Vat ? "01GTKT0/001" : "02GTTT0/001");
        var electronic = _einvoice.IsEnabled;
        IEInvoiceProvider? provider = electronic ? _einvoice.GetProvider() : null;

        var invoiceDate = input.InvoiceDate == default ? DateOnly.FromDateTime(DateTime.Today) : input.InvoiceDate;
        if (invoiceDate < order.OrderDate)
        {
            throw new BusinessRuleException("Ngày hóa đơn không được trước ngày đơn bán.");
        }

        if (electronic && DateOnly.FromDateTime(DateTime.Today) > EInvoiceService.SigningDeadline(invoiceDate))
        {
            throw new BusinessRuleException(
                $"Hóa đơn điện tử ngày {invoiceDate:dd/MM/yyyy} đã quá hạn ký số (chậm nhất {EInvoiceService.SigningDeadline(invoiceDate):dd/MM/yyyy}, " +
                "01 ngày làm việc — NĐ 70/2025). Chọn ngày hóa đơn hợp lệ.");
        }

        // Ký hiệu mang năm của ngày hóa đơn (AA/26E → AA/27E): bộ đếm số bắt đầu lại mỗi năm,
        // còn unique index là (Series, InvoiceNumber) — D046.
        var symbol = string.IsNullOrWhiteSpace(content.Header.Symbol)
            ? (type == InvoiceType.Vat ? "AA/26E" : "BA/26E")
            : content.Header.Symbol!;
        if (electronic)
        {
            // HĐĐT (4.2): mẫu số 1 ký tự + ký hiệu 6 ký tự TT 78, không dùng mẫu in giấy mô phỏng TT 39.
            (formNumber, symbol) = _einvoice.SymbolFor(type);
        }

        var series = InvoiceSeries.ForDate(symbol, invoiceDate);

        // Cấp số TRƯỚC mọi lần đọc bảng Invoices: khóa dòng NumberSequences tuần tự hóa các phiên
        // cùng series trước khi có khóa khoảng Serializable nào trên Invoices. Đọc trước (khóa khoảng
        // chia sẻ) rồi cùng INSERT có thể deadlock. Nếu kiểm tra sau đó thất bại, transaction
        // rollback nên số vừa cấp không bị mất.
        var number = await _numbers.NextNumberAsync($"INV-{series}", invoiceDate);

        if (await _db.Invoices.AnyAsync(x => x.SalesOrderId == salesOrderId && x.Status == InvoiceStatus.Issued
                                             && x.Kind == InvoiceKind.Original && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            throw new BusinessRuleException("Đơn bán đã được phát hành hóa đơn hiệu lực.");
        }

        await EnsureInvoiceDateInSequenceAsync(series, invoiceDate);

        var profile = await _company.GetAtAsync(invoiceDate)
                      ?? await _company.GetCurrentAsync()
                      ?? throw new BusinessRuleException(
                          "Chưa cấu hình hồ sơ công ty. Vào Hệ thống → Hồ sơ công ty trước khi phát hành hóa đơn.");
        // TT 78: số hóa đơn tối đa 8 chữ số; in giấy mô phỏng giữ 7 chữ số như dữ liệu lịch sử.
        var invoiceNo = electronic ? $"{series}-{number:D8}" : $"{series}-{number:D7}";
        var subtotal = order.Lines.Sum(x => x.Amount);
        var taxRate = type == InvoiceType.Vat ? order.TaxRate : 0m;
        var taxAmount = decimal.Round(subtotal * taxRate / 100m, 0, MidpointRounding.AwayFromZero);
        var total = subtotal + taxAmount;
        var previous = await _db.Invoices.AsNoTracking()
            .Where(x => x.SalesOrderId == order.Id)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        var invoice = new Invoice
        {
            InvoiceNo = invoiceNo,
            InvoiceNumber = number,
            Series = series,
            Symbol = series,
            FormNumber = formNumber,
            Type = type,
            Status = InvoiceStatus.Issued,
            InvoiceDate = invoiceDate,
            SalesOrderId = order.Id,
            ReplacesInvoiceId = previous is not null
                                && (previous.Status == InvoiceStatus.Cancelled || previous.EInvoiceStatus == EInvoiceStatus.Rejected)
                ? previous.Id
                : null,
            Kind = InvoiceKind.Original,
            EInvoiceStatus = electronic ? EInvoiceStatus.Queued : EInvoiceStatus.NotApplicable,
            TransactionId = electronic ? Guid.NewGuid() : null,
            ProviderName = provider?.Name,
            CustomerId = order.CustomerId,
            SellerName = profile.Name,
            SellerTaxCode = profile.TaxCode,
            SellerAddress = profile.Address,
            SellerPhone = profile.Phone,
            SellerBankName = profile.BankName,
            SellerBankAccount = profile.BankAccount,
            SellerRepresentativeName = profile.RepresentativeName,
            SellerRepresentativeTitle = profile.RepresentativeTitle,
            BuyerName = order.Customer?.Name ?? string.Empty,
            BuyerTaxCode = order.Customer?.TaxCode,
            BuyerAddress = order.Customer?.Address,
            BuyerContactName = order.Customer?.ContactName,
            BuyerPhone = order.Customer?.Phone,
            BuyerEmail = order.Customer?.Email,
            PaymentMethod = Clean(input.PaymentMethod) ?? order.PaymentMethod,
            Currency = "VND",
            ContractNumber = Clean(input.ContractNumber),
            Note = Clean(input.Note),
            Subtotal = subtotal,
            TaxRate = taxRate,
            TaxAmount = taxAmount,
            TotalAmount = total,
            AmountInWords = VietnameseNumberToWords.Read(total),
            IssuedById = user.UserId,
            IssuedAt = DateTime.UtcNow
        };

        foreach (var line in order.Lines.OrderBy(x => x.Item?.Code))
        {
            invoice.Lines.Add(new InvoiceLine
            {
                ItemId = line.ItemId,
                ItemCode = line.Item?.Code ?? string.Empty,
                ItemName = line.Item?.Name ?? string.Empty,
                Unit = line.Item?.Unit ?? string.Empty,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = line.Amount,
                Note = line.Note
            });
        }

        _db.Invoices.Add(invoice);
        order.Status = SalesOrderStatus.Invoiced;

        try
        {
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "ISSUE", nameof(Invoice), invoice.Id.ToString(),
                $"Phát hành hóa đơn {invoice.InvoiceNo} cho đơn {order.OrderNo} · {invoice.TotalAmount:N0} đ" +
                (electronic ? $" · xếp hàng gửi HĐĐT ({provider!.Name})" : string.Empty));
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Đơn bán vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            throw new BusinessRuleException("Đơn bán vừa được phát hành hóa đơn ở phiên khác. Vui lòng tải lại trang.");
        }

        return invoice;
    }

    /// <summary>
    /// Hủy hóa đơn: giữ nguyên số đã cấp, mở lại đơn để có thể phát hành hóa đơn thay thế.
    /// </summary>
    public async Task CancelInvoiceAsync(int id, string? reason, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var invoice = await _db.Invoices
            .Include(x => x.SalesOrder)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy hóa đơn.");

        if (invoice.Status == InvoiceStatus.Cancelled)
        {
            throw new BusinessRuleException("Hóa đơn đã được hủy trước đó.");
        }

        if (invoice.EInvoiceStatus != EInvoiceStatus.NotApplicable)
        {
            // NĐ 70/2025 bỏ hủy hóa đơn điện tử có sai sót: chỉ còn điều chỉnh hoặc thay thế.
            throw new BusinessRuleException(
                $"Hóa đơn điện tử {invoice.InvoiceNo} không được hủy (NĐ 70/2025). Dùng hóa đơn điều chỉnh hoặc thay thế; " +
                "hóa đơn bị cơ quan thuế từ chối thì lập hóa đơn mới cho đơn bán.");
        }

        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledById = user.UserId;
        invoice.CancelledAt = DateTime.UtcNow;
        invoice.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();

        if (invoice.SalesOrder is not null)
        {
            invoice.SalesOrder.Status = SalesOrderStatus.Confirmed;
        }

        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(Invoice), invoice.Id.ToString(),
            $"Hủy hóa đơn {invoice.InvoiceNo}: {invoice.CancelReason}. Số hóa đơn được giữ, không cấp lại.");
        await transaction.CommitAsync();
    }

    private async Task<StockDocument> BuildIssueAsync(SalesOrder order, UserContext user)
    {
        // Phiếu xuất mang ngày đơn bán: chặn ngay khi xác nhận đơn (đơn còn Nháp, sửa được ngày)
        // và khi tạo lại phiếu xuất, thay vì để lỗi kỳ khóa hiện ra ở bước trình phiếu.
        // Kiểm tra trước khi cấp số phiếu để không tiêu số cho phiếu không ghi sổ được.
        PostingPeriodPolicy.EnsurePostable(order.OrderDate, $"phiếu xuất cho đơn bán {order.OrderNo}");

        var issue = new StockDocument
        {
            DocumentNo = await _numbers.NextAsync(DocumentPrefixes.Issue, order.OrderDate),
            Type = StockDocumentType.Issue,
            Status = DocumentStatus.Draft,
            DocumentDate = order.OrderDate,
            WarehouseId = order.WarehouseId,
            Note = $"Xuất bán theo đơn {order.OrderNo} · {order.Customer?.Name}",
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var line in order.Lines.OrderBy(x => x.Item?.Code))
        {
            var item = line.Item
                ?? throw new BusinessRuleException("Dòng đơn bán thiếu thông tin hàng hóa.");
            if (!item.IsLotTracked)
            {
                AddIssueLine(issue, line, null, null);
                continue;
            }

            var remaining = line.Quantity;
            var lots = await _lots.GetAvailableLotsAsync(item.Id, order.WarehouseId);
            foreach (var lot in lots)
            {
                if (remaining <= 0)
                {
                    break;
                }

                var quantity = Math.Min(remaining, lot.Quantity);
                if (quantity <= 0)
                {
                    continue;
                }

                AddIssueLine(issue, line, quantity, lot.LotId);
                remaining -= quantity;
            }

            if (remaining > 0)
            {
                AddIssueLine(issue, line, remaining, null,
                    "Chưa đủ tồn lô — thủ kho bổ sung lô trước khi ghi sổ");
            }
        }

        issue.TotalAmount = issue.Lines.Sum(x => x.Amount);
        _db.StockDocuments.Add(issue);
        return issue;
    }

    private static void AddIssueLine(StockDocument issue, SalesOrderLine line, decimal? quantity, int? lotId,
        string? note = null)
    {
        var qty = quantity ?? line.Quantity;
        var unitCost = line.Item?.StandardCost ?? 0m;
        issue.Lines.Add(new StockDocumentLine
        {
            ItemId = line.ItemId,
            Quantity = qty,
            UnitCost = unitCost,
            Amount = decimal.Round(qty * unitCost, 4),
            LotId = lotId,
            Note = note ?? line.Note
        });
    }

    private async Task<NormalizedSalesOrder> NormalizeAsync(SalesOrderInput input)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.CustomerId)
            ?? throw new BusinessRuleException("Khách hàng không hợp lệ.");
        if (!customer.IsActive)
        {
            throw new BusinessRuleException($"Khách hàng {customer.Code} đã ngừng hoạt động.");
        }

        if (!await _db.Warehouses.AnyAsync(x => x.Id == input.WarehouseId))
        {
            throw new BusinessRuleException("Kho xuất bán không hợp lệ.");
        }

        if (input.TaxRate is < 0 or > 100)
        {
            throw new BusinessRuleException("Thuế suất phải nằm trong khoảng 0–100%.");
        }

        var lines = input.Lines.Where(x => x.ItemId > 0 || x.Quantity != 0 || x.UnitPrice != 0).ToList();
        if (lines.Count == 0)
        {
            throw new BusinessRuleException("Đơn bán phải có ít nhất một dòng hàng hóa.");
        }

        var duplicates = lines.GroupBy(x => x.ItemId).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new BusinessRuleException("Mỗi thành phẩm chỉ được xuất hiện một lần trong đơn bán.");
        }

        var itemIds = lines.Select(x => x.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        var normalizedLines = new List<NormalizedSalesLine>();
        foreach (var line in lines)
        {
            if (!items.TryGetValue(line.ItemId, out var item))
            {
                throw new BusinessRuleException("Có dòng hàng hóa không hợp lệ.");
            }

            if (item.Type != ItemType.FinishedGood)
            {
                throw new BusinessRuleException($"\"{item.Name}\" không phải thành phẩm — chỉ bán thành phẩm.");
            }

            if (line.Quantity <= 0)
            {
                throw new BusinessRuleException($"Số lượng của \"{item.Name}\" phải lớn hơn 0.");
            }

            if (line.UnitPrice <= 0)
            {
                throw new BusinessRuleException($"Đơn giá bán của \"{item.Name}\" phải lớn hơn 0.");
            }

            var quantity = decimal.Round(line.Quantity, 4);
            var unitPrice = decimal.Round(line.UnitPrice, 2);
            normalizedLines.Add(new NormalizedSalesLine(item.Id, quantity, unitPrice,
                decimal.Round(quantity * unitPrice, 2), Clean(line.Note), item.Name));
        }

        var subtotal = normalizedLines.Sum(x => x.Amount);
        var taxAmount = decimal.Round(subtotal * input.TaxRate / 100m, 0, MidpointRounding.AwayFromZero);
        return new NormalizedSalesOrder(
            input.OrderDate == default ? DateOnly.FromDateTime(DateTime.Today) : input.OrderDate,
            customer.Id, input.WarehouseId, input.TaxRate,
            Clean(input.PaymentMethod) ?? "Chuyển khoản", Clean(input.Note),
            subtotal, taxAmount, subtotal + taxAmount, customer.Name, normalizedLines);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true
        || exception.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record NormalizedSalesOrder(DateOnly OrderDate, int CustomerId, int WarehouseId, decimal TaxRate,
        string PaymentMethod, string? Note, decimal TotalAmount, decimal TaxAmount, decimal GrandTotal,
        string CustomerName, List<NormalizedSalesLine> Lines);

    private sealed record NormalizedSalesLine(int ItemId, decimal Quantity, decimal UnitPrice, decimal Amount,
        string? Note, string ItemName);
}
