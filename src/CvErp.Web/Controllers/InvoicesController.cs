using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.EInvoice;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Hóa đơn GTGT/bán hàng: cấp số liên tục theo series, snapshot và in A4.</summary>
public class InvoicesController : BaseController
{
    private readonly AppDbContext _db;
    private readonly SalesService _sales;
    private readonly AttachmentService _attachments;
    private readonly EInvoiceService _einvoice;
    private readonly InvoiceCorrectionService _corrections;

    public InvoicesController(AppDbContext db, SalesService sales, AttachmentService attachments,
        EInvoiceService einvoice, InvoiceCorrectionService corrections)
    {
        _db = db;
        _sales = sales;
        _attachments = attachments;
        _einvoice = einvoice;
        _corrections = corrections;
    }

    public async Task<IActionResult> Index(string? search, InvoiceStatus? status, InvoiceType? type,
        DateOnly? from, DateOnly? to, int page = 1)
    {
        var query = _db.Invoices.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.SalesOrder)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.InvoiceNo.Contains(keyword)
                                     || x.Series.Contains(keyword)
                                     || x.BuyerName.Contains(keyword)
                                     || (x.SalesOrder != null && x.SalesOrder.OrderNo.Contains(keyword)));
        }

        if (status is not null) query = query.Where(x => x.Status == status);
        if (type is not null) query = query.Where(x => x.Type == type);
        if (from is not null) query = query.Where(x => x.InvoiceDate >= from);
        if (to is not null) query = query.Where(x => x.InvoiceDate <= to);

        // Doanh thu: bỏ hóa đơn bị CQT từ chối và hóa đơn điều chỉnh (thống kê doanh thu ròng xem vw_SalesRevenue).
        var issued = query.Where(x => x.Status == InvoiceStatus.Issued && x.EInvoiceStatus != EInvoiceStatus.Rejected
                                      && x.Kind != InvoiceKind.Adjustment
                                      && !_db.Invoices.Any(r => r.RelatedInvoiceId == x.Id && r.Kind == InvoiceKind.Replacement
                                                                && r.EInvoiceStatus != EInvoiceStatus.Rejected));
        return View(new InvoiceListViewModel
        {
            Search = search,
            Status = status,
            Type = type,
            From = from,
            To = to,
            IssuedRevenue = await issued.SumAsync(x => (decimal?)x.TotalAmount) ?? 0m,
            TaxAmount = await issued.SumAsync(x => (decimal?)x.TaxAmount) ?? 0m,
            IssuedCount = await issued.CountAsync(),
            CancelledCount = await query.CountAsync(x => x.Status == InvoiceStatus.Cancelled),
            Invoices = await query.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id)
                .ToPagedResultAsync(page, 15)
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var invoice = await _db.Invoices.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.SalesOrder)
            .Include(x => x.ReplacesInvoice)
            .Include(x => x.RelatedInvoice)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (invoice is null)
        {
            return NotFound();
        }

        var corrections = await _db.Invoices.AsNoTracking()
            .Where(x => x.RelatedInvoiceId == id)
            .OrderBy(x => x.Id)
            .ToListAsync();

        var users = await ErpLookups.UserNamesAsync(_db, new[] { invoice.IssuedById, invoice.CancelledById });
        return View(new InvoiceDetailsViewModel
        {
            Invoice = invoice,
            SalesOrder = invoice.SalesOrder,
            ReplacedInvoice = invoice.ReplacesInvoice,
            Corrections = corrections,
            UserNames = users,
            Attachments = await _attachments.ListAsync(AttachmentDocumentType.Invoice, id)
        });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpGet]
    public async Task<IActionResult> Create(int orderId)
    {
        var model = await LoadOrderAsync(orderId);
        if (model is null)
        {
            return RedirectToAction("Details", "SalesOrders", new { id = orderId });
        }

        return View(model);
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(InvoiceCreateViewModel model)
    {
        var order = await LoadOrderAsync(model.SalesOrderId);
        if (order is null)
        {
            return RedirectToAction("Details", "SalesOrders", new { id = model.SalesOrderId });
        }

        if (!ModelState.IsValid)
        {
            model.OrderNo = order.OrderNo;
            model.CustomerName = order.CustomerName;
            model.OrderDate = order.OrderDate;
            model.StockDocumentNo = order.StockDocumentNo;
            model.Lines = order.Lines;
            model.Subtotal = order.Subtotal;
            model.TaxRate = order.TaxRate;
            model.TaxAmount = order.TaxAmount;
            model.TotalAmount = order.TotalAmount;
            return View(model);
        }

        try
        {
            var invoice = await _sales.IssueInvoiceAsync(model.SalesOrderId, new InvoiceInput(
                model.InvoiceDate, model.Type, model.PaymentMethod, model.ContractNumber, model.Note), CurrentUser);
            Success($"Đã phát hành hóa đơn {invoice.InvoiceNo}. Số hóa đơn được cấp tự động và không dùng lại.");
            return RedirectToAction(nameof(Details), new { id = invoice.Id });
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
            return RedirectToAction("Details", "SalesOrders", new { id = model.SalesOrderId });
        }
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        try
        {
            await _sales.CancelInvoiceAsync(id, reason, CurrentUser);
            Success("Đã hủy hóa đơn. Số đã cấp được giữ lại; có thể phát hành hóa đơn thay thế cho đơn bán.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Gửi ngay hóa đơn điện tử đang chờ/gửi lỗi (bỏ qua lịch gửi lại).</summary>
    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendNow(int id)
    {
        try
        {
            var status = await _einvoice.SendNowAsync(id, CurrentUser);
            if (status == EInvoiceStatus.Accepted)
            {
                Success("Hóa đơn đã được cơ quan thuế cấp mã.");
            }
            else
            {
                Error($"Hóa đơn chưa được cấp mã: {UiText.EInvoiceStatusLabel(status)}. Xem lỗi gần nhất trong mục Hóa đơn điện tử.");
            }
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public Task<IActionResult> Replace(int id) => CorrectionFormAsync(id, isReplacement: true);

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public Task<IActionResult> Adjust(int id) => CorrectionFormAsync(id, isReplacement: false);

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Replace(InvoiceCorrectionViewModel model) => SaveCorrectionAsync(model, isReplacement: true);

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Adjust(InvoiceCorrectionViewModel model) => SaveCorrectionAsync(model, isReplacement: false);

    public async Task<IActionResult> Export(string? search, InvoiceStatus? status, InvoiceType? type,
        DateOnly? from, DateOnly? to)
    {
        var query = _db.Invoices.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.SalesOrder)
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.InvoiceNo.Contains(keyword)
                                     || x.Series.Contains(keyword)
                                     || x.BuyerName.Contains(keyword)
                                     || (x.SalesOrder != null && x.SalesOrder.OrderNo.Contains(keyword)));
        }

        if (status is not null) query = query.Where(x => x.Status == status);
        if (type is not null) query = query.Where(x => x.Type == type);
        if (from is not null) query = query.Where(x => x.InvoiceDate >= from);
        if (to is not null) query = query.Where(x => x.InvoiceDate <= to);

        var rows = await query.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id)
            .Take(5000).ToListAsync();
        return Csv.Export($"hoa-don-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[]
            {
                "Số hóa đơn", "Ký hiệu", "Mẫu số", "Ngày", "Loại", "Bên mua", "MST bên mua",
                "Tiền hàng", "Thuế GTGT", "Tổng thanh toán", "Trạng thái", "Loại", "Trạng thái HĐĐT", "Mã CQT",
                "Đơn bán", "Ghi chú"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.InvoiceNo, x.Series, x.FormNumber, x.InvoiceDate, UiText.InvoiceTypeLabel(x.Type),
                x.BuyerName, x.BuyerTaxCode ?? "", x.Subtotal, x.TaxAmount, x.TotalAmount,
                UiText.InvoiceStatusLabel(x.Status), UiText.InvoiceKindLabel(x.Kind, x.AdjustmentDirection),
                UiText.EInvoiceStatusLabel(x.EInvoiceStatus), x.TaxAuthorityCode ?? "", x.SalesOrder?.OrderNo ?? "", x.Note ?? ""
            }));
    }

    private async Task<IActionResult> CorrectionFormAsync(int id, bool isReplacement)
    {
        var model = await LoadCorrectionAsync(id, isReplacement);
        return model is null ? RedirectToAction(nameof(Details), new { id }) : View("Correct", model);
    }

    private async Task<IActionResult> SaveCorrectionAsync(InvoiceCorrectionViewModel model, bool isReplacement)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var lines = model.Lines.Select(x => new InvoiceCorrectionLineInput(x.OriginalLineId, x.Quantity, x.UnitPrice)).ToList();
                var invoice = isReplacement
                    ? await _corrections.ReplaceAsync(model.OriginalId, new InvoiceReplacementInput(model.InvoiceDate, model.Reason, lines), CurrentUser)
                    : await _corrections.AdjustAsync(model.OriginalId,
                        new InvoiceAdjustmentInput(model.InvoiceDate, model.Direction, model.Reason, lines), CurrentUser);
                Success($"Đã lập {UiText.InvoiceKindLabel(invoice.Kind, invoice.AdjustmentDirection).ToLowerInvariant()} {invoice.InvoiceNo}; hóa đơn đang chờ gửi nhà cung cấp HĐĐT.");
                return RedirectToAction(nameof(Details), new { id = invoice.Id });
            }
            catch (BusinessRuleException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        var fresh = await LoadCorrectionAsync(model.OriginalId, isReplacement);
        if (fresh is null)
        {
            return RedirectToAction(nameof(Details), new { id = model.OriginalId });
        }

        // Giữ số người dùng đã nhập, thông tin dòng gốc lấy lại từ server.
        var posted = model.Lines.ToDictionary(x => x.OriginalLineId);
        foreach (var line in fresh.Lines.Where(x => posted.ContainsKey(x.OriginalLineId)))
        {
            line.Quantity = posted[line.OriginalLineId].Quantity;
            line.UnitPrice = posted[line.OriginalLineId].UnitPrice;
        }

        fresh.InvoiceDate = model.InvoiceDate;
        fresh.Direction = model.Direction;
        fresh.Reason = model.Reason;
        return View("Correct", fresh);
    }

    private async Task<InvoiceCorrectionViewModel?> LoadCorrectionAsync(int id, bool isReplacement)
    {
        var invoice = await _db.Invoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (invoice is null)
        {
            Error("Không tìm thấy hóa đơn.");
            return null;
        }

        if (invoice.EInvoiceStatus != EInvoiceStatus.Accepted || invoice.Kind == InvoiceKind.Adjustment)
        {
            Error("Chỉ lập điều chỉnh/thay thế cho hóa đơn gốc hoặc thay thế đã được cơ quan thuế cấp mã.");
            return null;
        }

        return new InvoiceCorrectionViewModel
        {
            OriginalId = invoice.Id,
            OriginalNo = invoice.InvoiceNo,
            OriginalTaxAuthorityCode = invoice.TaxAuthorityCode,
            OriginalDate = invoice.InvoiceDate,
            BuyerName = invoice.BuyerName,
            TaxRate = invoice.TaxRate,
            OriginalSubtotal = invoice.Subtotal,
            AdjustedSubtotal = await _corrections.AdjustedSubtotalAsync(invoice),
            IsReplacement = isReplacement,
            Lines = invoice.Lines.OrderBy(x => x.ItemCode).Select(x => new InvoiceCorrectionLineModel
            {
                OriginalLineId = x.Id,
                ItemCode = x.ItemCode,
                ItemName = x.ItemName,
                Unit = x.Unit,
                OriginalQuantity = x.Quantity,
                OriginalUnitPrice = x.UnitPrice,
                Quantity = isReplacement ? x.Quantity : 0m,
                UnitPrice = isReplacement ? x.UnitPrice : 0m
            }).ToList()
        };
    }

    private async Task<InvoiceCreateViewModel?> LoadOrderAsync(int orderId)
    {
        var order = await _db.SalesOrders.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.StockDocument)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == orderId);
        if (order is null)
        {
            Error("Không tìm thấy đơn bán hàng.");
            return null;
        }

        if (order.Status != SalesOrderStatus.Confirmed)
        {
            Error("Chỉ đơn đã xác nhận mới được phát hành hóa đơn.");
            return null;
        }

        if (order.StockDocument is null || order.StockDocument.Status != DocumentStatus.Posted)
        {
            Error("Phiếu xuất bán chưa ghi sổ. Thủ kho phải ghi sổ phiếu xuất trước khi phát hành hóa đơn.");
            return null;
        }

        if (await _db.Invoices.AnyAsync(x => x.SalesOrderId == orderId && x.Status == InvoiceStatus.Issued
                                             && x.Kind == InvoiceKind.Original && x.EInvoiceStatus != EInvoiceStatus.Rejected))
        {
            Error("Đơn bán đã có hóa đơn hiệu lực.");
            return null;
        }

        return new InvoiceCreateViewModel
        {
            SalesOrderId = order.Id,
            OrderNo = order.OrderNo,
            CustomerName = order.Customer?.Name ?? string.Empty,
            OrderDate = order.OrderDate,
            StockDocumentNo = order.StockDocument.DocumentNo,
            InvoiceDate = DateOnly.FromDateTime(DateTime.Today),
            Type = InvoiceType.Vat,
            PaymentMethod = order.PaymentMethod,
            Subtotal = order.TotalAmount,
            TaxRate = order.TaxRate,
            TaxAmount = order.TaxAmount,
            TotalAmount = order.GrandTotal,
            Lines = order.Lines.OrderBy(x => x.Item?.Code).Select(x => new InvoicePreviewLine
            {
                ItemCode = x.Item?.Code ?? string.Empty,
                ItemName = x.Item?.Name ?? string.Empty,
                Unit = x.Item?.Unit ?? string.Empty,
                Quantity = x.Quantity,
                UnitPrice = x.UnitPrice,
                Amount = x.Amount
            }).ToList()
        };
    }
}
