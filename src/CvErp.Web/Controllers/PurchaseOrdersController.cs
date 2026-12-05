using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Purchasing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>
/// Đơn mua hàng (3.6): lập từ đề xuất ROP hoặc thủ công, trình/duyệt theo hạn mức,
/// nhận hàng nhiều lần bằng phiếu nhập kho Nháp (vẫn phải duyệt và ghi sổ).
/// </summary>
public class PurchaseOrdersController : BaseController
{
    private const string BuyerRoles = "Administrator,Manager,Purchasing";
    private readonly AppDbContext _db;
    private readonly PurchaseOrderService _orders;

    public PurchaseOrdersController(AppDbContext db, PurchaseOrderService orders)
    {
        _db = db;
        _orders = orders;
    }

    public async Task<IActionResult> Index(string? search, PurchaseOrderStatus? status, int? supplierId,
        DateOnly? from, DateOnly? to, int page = 1)
    {
        var query = Filter(search, status, supplierId, from, to);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var open = query.Where(x => x.Status == PurchaseOrderStatus.Approved
                                    || x.Status == PurchaseOrderStatus.PartiallyReceived);

        return View(new PurchaseOrderListViewModel
        {
            Search = search,
            Status = status,
            SupplierId = supplierId,
            From = from,
            To = to,
            SupplierOptions = await ErpLookups.SupplierOptionsAsync(_db),
            Orders = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
                .ToPagedResultAsync(page, 15),
            OpenValue = await open.SelectMany(x => x.Lines)
                .SumAsync(x => (decimal?)((x.Quantity - x.ReceivedQuantity) * x.UnitCost)) ?? 0m,
            PendingApprovalCount = await query.CountAsync(x => x.Status == PurchaseOrderStatus.Submitted),
            OverdueCount = await open.CountAsync(x => x.ExpectedDate != null && x.ExpectedDate < today)
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var order = await _db.PurchaseOrders.AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        var receipts = await _db.StockDocuments.AsNoTracking()
            .Where(x => x.PurchaseOrderId == id)
            .OrderBy(x => x.DocumentDate).ThenBy(x => x.Id)
            .ToListAsync();

        return View(new PurchaseOrderDetailsViewModel
        {
            Order = order,
            Lines = await _orders.GetProgressAsync(order),
            Receipts = receipts,
            UserNames = await ErpLookups.UserNamesAsync(_db, new[]
            {
                order.CreatedById, order.SubmittedById, order.ApprovedById, order.ClosedById, order.CancelledById
            })
        });
    }

    [Authorize(Roles = BuyerRoles)]
    [HttpGet]
    public async Task<IActionResult> Create(int? itemId, decimal? quantity)
    {
        var model = new PurchaseOrderEditViewModel
        {
            ExpectedDate = DateOnly.FromDateTime(DateTime.Today).AddDays(14),
            WarehouseId = await DefaultWarehouseIdAsync(),
            Lines = new List<PurchaseOrderLineEditModel> { new() { Quantity = 1 } }
        };

        // Lập từ đề xuất ROP (trang chính sách tồn kho): điền sẵn vật tư, lượng đề xuất, NCC mặc định.
        if (itemId is not null && await _orders.GetReorderPrefillAsync(itemId.Value, quantity) is { } prefill)
        {
            model.SupplierId = prefill.SupplierId ?? 0;
            model.WarehouseId = prefill.WarehouseId ?? model.WarehouseId;
            model.Lines = new List<PurchaseOrderLineEditModel>
            {
                new() { ItemId = prefill.ItemId, Quantity = prefill.Quantity, UnitCost = prefill.UnitCost }
            };
            model.Note = "Lập từ đề xuất điểm đặt hàng (ROP)";
        }

        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = BuyerRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(PurchaseOrderEditViewModel model)
    {
        model.Lines ??= new List<PurchaseOrderLineEditModel>();
        if (ModelState.IsValid)
        {
            try
            {
                var order = await _orders.CreateAsync(ToInput(model), CurrentUser);
                Success($"Đã lập đơn mua {order.OrderNo} ở trạng thái Nháp.");
                return RedirectToAction(nameof(Details), new { id = order.Id });
            }
            catch (BusinessRuleException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = BuyerRoles)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var order = await _db.PurchaseOrders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (order is null)
        {
            return NotFound();
        }

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            Error("Chỉ đơn mua nháp mới được chỉnh sửa.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = new PurchaseOrderEditViewModel
        {
            Id = order.Id,
            OrderNo = order.OrderNo,
            OrderDate = order.OrderDate,
            ExpectedDate = order.ExpectedDate,
            SupplierId = order.SupplierId,
            WarehouseId = order.WarehouseId,
            Note = order.Note,
            Lines = order.Lines.Select(x => new PurchaseOrderLineEditModel
            {
                ItemId = x.ItemId,
                Quantity = x.Quantity,
                UnitCost = x.UnitCost,
                Note = x.Note
            }).ToList()
        };
        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = BuyerRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, PurchaseOrderEditViewModel model)
    {
        model.Id = id;
        model.Lines ??= new List<PurchaseOrderLineEditModel>();
        if (ModelState.IsValid)
        {
            try
            {
                var order = await _orders.UpdateAsync(id, ToInput(model), CurrentUser);
                Success($"Đã cập nhật đơn mua {order.OrderNo}.");
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (BusinessRuleException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = BuyerRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Submit(int id) =>
        RunAsync(id, () => _orders.SubmitAsync(id, CurrentUser), "Đã trình duyệt đơn mua.");

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Approve(int id) =>
        RunAsync(id, () => _orders.ApproveAsync(id, CurrentUser), "Đã phê duyệt đơn mua. Kho có thể nhận hàng theo đơn.");

    [Authorize(Roles = BuyerRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Close(int id) =>
        RunAsync(id, () => _orders.CloseAsync(id, CurrentUser), "Đã đóng đơn mua; phần chưa nhận không còn là hàng đang đặt.");

    [Authorize(Roles = BuyerRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Cancel(int id, string? reason) =>
        RunAsync(id, () => _orders.CancelAsync(id, reason, CurrentUser), "Đã hủy đơn mua.");

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpGet]
    public async Task<IActionResult> Receive(int id)
    {
        var model = new PurchaseReceiveViewModel { PurchaseOrderId = id };
        if (!await FillReceiveAsync(model, useRemainingAsDefault: true))
        {
            return NotFound();
        }

        return View(model);
    }

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(int id, PurchaseReceiveViewModel model)
    {
        model.PurchaseOrderId = id;
        model.Lines ??= new List<PurchaseReceiveLineModel>();
        if (ModelState.IsValid)
        {
            try
            {
                var input = new PurchaseReceiptInput(model.ReceiptDate, model.Note, model.Lines
                    .Select(x => new PurchaseReceiptLineInput(x.PurchaseOrderLineId, x.Quantity, x.LotNumber, x.ExpiryDate))
                    .ToList());
                var document = await _orders.CreateReceiptAsync(id, input, CurrentUser);
                Success($"Đã tạo phiếu nhập {document.DocumentNo} (Nháp) theo đơn mua. Trình duyệt và ghi sổ để cập nhật số đã nhận.");
                return RedirectToAction("Details", "StockDocuments", new { id = document.Id });
            }
            catch (BusinessRuleException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        if (!await FillReceiveAsync(model, useRemainingAsDefault: false))
        {
            return NotFound();
        }

        return View(model);
    }

    public async Task<IActionResult> Export(string? search, PurchaseOrderStatus? status, int? supplierId,
        DateOnly? from, DateOnly? to)
    {
        var rows = await Filter(search, status, supplierId, from, to)
            .Include(x => x.Lines)
            .OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
            .Take(5000).ToListAsync();
        return Csv.Export($"don-mua-hang-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[]
            {
                "Số đơn", "Ngày đặt", "Ngày dự kiến", "Nhà cung cấp", "Kho nhận", "Trạng thái", "Số dòng",
                "SL đặt", "SL đã nhận", "Giá trị đơn", "Ghi chú"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.OrderNo, x.OrderDate, x.ExpectedDate, x.Supplier?.Name ?? "", x.Warehouse?.Name ?? "",
                UiText.PurchaseOrderStatusLabel(x.Status), x.Lines.Count, x.Lines.Sum(l => l.Quantity),
                x.Lines.Sum(l => l.ReceivedQuantity), x.TotalAmount, x.Note ?? ""
            }));
    }

    private IQueryable<PurchaseOrder> Filter(string? search, PurchaseOrderStatus? status, int? supplierId,
        DateOnly? from, DateOnly? to)
    {
        var query = _db.PurchaseOrders.AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.OrderNo.Contains(keyword)
                                     || (x.Supplier != null && x.Supplier.Name.Contains(keyword))
                                     || (x.Note != null && x.Note.Contains(keyword)));
        }

        if (status is not null) query = query.Where(x => x.Status == status);
        if (supplierId is not null) query = query.Where(x => x.SupplierId == supplierId);
        if (from is not null) query = query.Where(x => x.OrderDate >= from);
        if (to is not null) query = query.Where(x => x.OrderDate <= to);
        return query;
    }

    private async Task<IActionResult> RunAsync(int id, Func<Task> action, string successMessage)
    {
        try
        {
            await action();
            Success(successMessage);
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Nạp lại thông tin hiển thị của form nhận hàng từ server; không tin dữ liệu client gửi.</summary>
    private async Task<bool> FillReceiveAsync(PurchaseReceiveViewModel model, bool useRemainingAsDefault)
    {
        var order = await _db.PurchaseOrders.AsNoTracking()
            .Include(x => x.Supplier)
            .Include(x => x.Warehouse)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == model.PurchaseOrderId);
        if (order is null)
        {
            return false;
        }

        model.OrderNo = order.OrderNo;
        model.SupplierName = order.Supplier?.Name ?? string.Empty;
        model.WarehouseName = order.Warehouse?.Name ?? string.Empty;
        if (!PurchaseReceiptPolicy.IsReceivable(order.Status))
        {
            ModelState.AddModelError(string.Empty,
                $"Đơn mua đang ở trạng thái \"{UiText.PurchaseOrderStatusLabel(order.Status)}\", không nhận hàng được.");
        }

        var posted = model.Lines.GroupBy(x => x.PurchaseOrderLineId).ToDictionary(g => g.Key, g => g.First());
        model.Lines = (await _orders.GetProgressAsync(order)).Select(progress =>
        {
            posted.TryGetValue(progress.Line.Id, out var sent);
            return new PurchaseReceiveLineModel
            {
                PurchaseOrderLineId = progress.Line.Id,
                Quantity = useRemainingAsDefault ? progress.RemainingQuantity : sent?.Quantity ?? 0m,
                LotNumber = sent?.LotNumber,
                ExpiryDate = sent?.ExpiryDate,
                ItemCode = progress.Line.Item?.Code ?? string.Empty,
                ItemName = progress.Line.Item?.Name ?? string.Empty,
                Unit = progress.Line.Item?.Unit ?? string.Empty,
                IsLotTracked = progress.Line.Item?.IsLotTracked == true,
                OrderedQuantity = progress.Line.Quantity,
                ReceivedQuantity = progress.Line.ReceivedQuantity,
                PendingQuantity = progress.PendingQuantity,
                RemainingQuantity = progress.RemainingQuantity,
                UnitCost = progress.Line.UnitCost
            };
        }).ToList();
        return true;
    }

    private async Task<int> DefaultWarehouseIdAsync() =>
        await _db.Warehouses.Where(x => x.IsActive).OrderBy(x => x.Code)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync() ?? 0;

    private async Task FillOptionsAsync(PurchaseOrderEditViewModel model)
    {
        model.SupplierOptions = await ErpLookups.SupplierOptionsAsync(_db, true, model.SupplierId);
        model.WarehouseOptions = await ErpLookups.WarehouseOptionsAsync(_db, true, model.WarehouseId);
        model.ItemOptions = await ErpLookups.ItemOptionsAsync(_db, true, ItemType.RawMaterial);
    }

    private static PurchaseOrderInput ToInput(PurchaseOrderEditViewModel model) => new(
        model.OrderDate,
        model.ExpectedDate,
        model.SupplierId,
        model.WarehouseId,
        model.Note,
        model.Lines.Select(x => new PurchaseOrderLineInput(x.ItemId, x.Quantity, x.UnitCost, x.Note)).ToList());
}
