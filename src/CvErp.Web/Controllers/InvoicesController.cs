using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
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

    public InvoicesController(AppDbContext db, SalesService sales, AttachmentService attachments)
    {
        _db = db;
        _sales = sales;
        _attachments = attachments;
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

        var issued = query.Where(x => x.Status == InvoiceStatus.Issued);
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
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (invoice is null)
        {
            return NotFound();
        }

        var users = await ErpLookups.UserNamesAsync(_db, new[] { invoice.IssuedById, invoice.CancelledById });
        return View(new InvoiceDetailsViewModel
        {
            Invoice = invoice,
            SalesOrder = invoice.SalesOrder,
            ReplacedInvoice = invoice.ReplacesInvoice,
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
                "Tiền hàng", "Thuế GTGT", "Tổng thanh toán", "Trạng thái", "Đơn bán", "Ghi chú"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.InvoiceNo, x.Series, x.FormNumber, x.InvoiceDate, UiText.InvoiceTypeLabel(x.Type),
                x.BuyerName, x.BuyerTaxCode ?? "", x.Subtotal, x.TaxAmount, x.TotalAmount,
                UiText.InvoiceStatusLabel(x.Status), x.SalesOrder?.OrderNo ?? "", x.Note ?? ""
            }));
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

        if (await _db.Invoices.AnyAsync(x => x.SalesOrderId == orderId && x.Status == InvoiceStatus.Issued))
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
