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

/// <summary>Đơn bán thành phẩm: lập, xác nhận sinh phiếu xuất kho, xuất hóa đơn.</summary>
public class SalesOrdersController : BaseController
{
    private readonly AppDbContext _db;
    private readonly SalesService _sales;
    private readonly AttachmentService _attachments;

    public SalesOrdersController(AppDbContext db, SalesService sales, AttachmentService attachments)
    {
        _db = db;
        _sales = sales;
        _attachments = attachments;
    }

    public async Task<IActionResult> Index(string? search, SalesOrderStatus? status, int? customerId,
        DateOnly? from, DateOnly? to, int page = 1)
    {
        var query = _db.SalesOrders.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Warehouse)
            .Include(x => x.Invoices)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.OrderNo.Contains(keyword)
                                     || (x.Customer != null && x.Customer.Name.Contains(keyword))
                                     || (x.Note != null && x.Note.Contains(keyword)));
        }

        if (status is not null)
        {
            query = query.Where(x => x.Status == status);
        }

        if (customerId is not null)
        {
            query = query.Where(x => x.CustomerId == customerId);
        }

        if (from is not null)
        {
            query = query.Where(x => x.OrderDate >= from);
        }

        if (to is not null)
        {
            query = query.Where(x => x.OrderDate <= to);
        }

        var summary = await query.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Sum(x => x.Status == SalesOrderStatus.Cancelled ? 0 : x.GrandTotal),
            Draft = g.Count(x => x.Status == SalesOrderStatus.Draft),
            Invoiced = g.Count(x => x.Status == SalesOrderStatus.Invoiced)
        }).FirstOrDefaultAsync();

        return View(new SalesOrderListViewModel
        {
            Search = search,
            Status = status,
            CustomerId = customerId,
            From = from,
            To = to,
            CustomerOptions = await ErpLookups.CustomerOptionsAsync(_db),
            Orders = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
                .ToPagedResultAsync(page, 15),
            TotalValue = summary?.Total ?? 0,
            DraftCount = summary?.Draft ?? 0,
            InvoicedCount = summary?.Invoiced ?? 0
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var order = await _db.SalesOrders.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Warehouse)
            .Include(x => x.StockDocument).ThenInclude(x => x!.Lines)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Invoices)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        var users = await ErpLookups.UserNamesAsync(_db, new[]
        {
            order.CreatedById, order.ConfirmedById, order.CancelledById, order.StockDocument?.CreatedById
        });

        return View(new SalesOrderDetailsViewModel
        {
            Order = order,
            StockDocument = order.StockDocument,
            Invoices = order.Invoices.OrderByDescending(x => x.Id).ToList(),
            UserNames = users,
            Attachments = await _attachments.ListAsync(AttachmentDocumentType.SalesOrder, id)
        });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var model = new SalesOrderEditViewModel
        {
            CustomerId = (await _db.Customers.Where(x => x.IsActive).OrderBy(x => x.Code)
                .Select(x => (int?)x.Id).FirstOrDefaultAsync()) ?? 0,
            WarehouseId = (await _db.Warehouses.Where(x => x.IsActive).OrderBy(x => x.Code)
                .Select(x => (int?)x.Id).FirstOrDefaultAsync()) ?? 0,
            Lines = new List<SalesOrderLineEditModel> { new() { Quantity = 1 } }
        };
        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SalesOrderEditViewModel model)
    {
        model.Lines ??= new List<SalesOrderLineEditModel>();
        if (!ModelState.IsValid)
        {
            await FillOptionsAsync(model);
            return View(model);
        }

        try
        {
            var order = await _sales.CreateOrderAsync(ToInput(model), CurrentUser);
            Success($"Đã lập đơn bán {order.OrderNo} ở trạng thái Nháp.");
            return RedirectToAction(nameof(Details), new { id = order.Id });
        }
        catch (BusinessRuleException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            await FillOptionsAsync(model);
            return View(model);
        }
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var order = await _db.SalesOrders.AsNoTracking()
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != SalesOrderStatus.Draft)
        {
            Error("Chỉ đơn bán nháp mới được chỉnh sửa.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = new SalesOrderEditViewModel
        {
            Id = order.Id,
            OrderNo = order.OrderNo,
            OrderDate = order.OrderDate,
            CustomerId = order.CustomerId,
            WarehouseId = order.WarehouseId,
            TaxRate = order.TaxRate,
            PaymentMethod = order.PaymentMethod,
            Note = order.Note,
            Lines = order.Lines.Select(x => new SalesOrderLineEditModel
            {
                ItemId = x.ItemId,
                Quantity = x.Quantity,
                UnitPrice = x.UnitPrice,
                Note = x.Note
            }).ToList()
        };
        if (model.Lines.Count == 0)
        {
            model.Lines.Add(new SalesOrderLineEditModel { Quantity = 1 });
        }

        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, SalesOrderEditViewModel model)
    {
        model.Id = id;
        model.Lines ??= new List<SalesOrderLineEditModel>();
        if (!ModelState.IsValid)
        {
            await FillOptionsAsync(model);
            return View(model);
        }

        try
        {
            var order = await _sales.UpdateOrderAsync(id, ToInput(model), CurrentUser);
            Success($"Đã cập nhật đơn bán {order.OrderNo}.");
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (BusinessRuleException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            await FillOptionsAsync(model);
            return View(model);
        }
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int id)
    {
        try
        {
            var order = await _sales.ConfirmOrderAsync(id, CurrentUser);
            Success($"Đã xác nhận đơn {order.OrderNo} và sinh phiếu xuất kho {order.StockDocument?.DocumentNo}. " +
                    "Thủ kho trình duyệt và ghi sổ trước khi xuất hóa đơn.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecreateIssue(int id)
    {
        try
        {
            var order = await _sales.RecreateStockIssueAsync(id, CurrentUser);
            Success($"Đã tạo lại phiếu xuất kho {order.StockDocument?.DocumentNo} cho đơn {order.OrderNo}.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        try
        {
            await _sales.CancelOrderAsync(id, reason, CurrentUser);
            Success("Đã hủy đơn bán.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    public async Task<IActionResult> Export(string? search, SalesOrderStatus? status, int? customerId,
        DateOnly? from, DateOnly? to)
    {
        var query = _db.SalesOrders.AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Warehouse)
            .Include(x => x.Invoices)
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.OrderNo.Contains(keyword)
                                     || (x.Customer != null && x.Customer.Name.Contains(keyword)));
        }

        if (status is not null) query = query.Where(x => x.Status == status);
        if (customerId is not null) query = query.Where(x => x.CustomerId == customerId);
        if (from is not null) query = query.Where(x => x.OrderDate >= from);
        if (to is not null) query = query.Where(x => x.OrderDate <= to);

        var rows = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
            .Take(5000).ToListAsync();
        return Csv.Export($"don-ban-hang-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[]
            {
                "Số đơn", "Ngày", "Khách hàng", "Kho xuất", "Trạng thái", "Tiền hàng", "Thuế GTGT",
                "Tổng thanh toán", "Hóa đơn", "Ghi chú"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.OrderNo, x.OrderDate, x.Customer?.Name ?? "", x.Warehouse?.Name ?? "",
                UiText.SalesOrderStatusLabel(x.Status), x.TotalAmount, x.TaxAmount, x.GrandTotal,
                x.Invoices.OrderByDescending(i => i.Id).FirstOrDefault(SalesOrderDetailsViewModel.IsActiveInvoice)?.InvoiceNo ?? "",
                x.Note ?? ""
            }));
    }

    private async Task FillOptionsAsync(SalesOrderEditViewModel model)
    {
        model.CustomerOptions = await ErpLookups.CustomerOptionsAsync(_db, true, model.CustomerId);
        model.WarehouseOptions = await ErpLookups.WarehouseOptionsAsync(_db, true, model.WarehouseId);
        model.ItemOptions = await ErpLookups.ItemOptionsAsync(_db, true, ItemType.FinishedGood);
    }

    private static SalesOrderInput ToInput(SalesOrderEditViewModel model) => new(
        model.OrderDate,
        model.CustomerId,
        model.WarehouseId,
        model.TaxRate,
        model.PaymentMethod,
        model.Note,
        model.Lines.Select(x => new SalesOrderLineInput(x.ItemId, x.Quantity, x.UnitPrice, x.Note)).ToList());
}
