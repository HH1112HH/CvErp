using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>
/// Kiểm kê kho theo lô (3.7): thủ kho lập phiếu (nạp tồn sổ tại mốc), đếm, trình; quản lý duyệt;
/// thủ kho ghi sổ sinh bút toán điều chỉnh kèm lô.
/// </summary>
public class StocktakesController : BaseController
{
    private readonly AppDbContext _db;
    private readonly StocktakeService _stocktakes;

    public StocktakesController(AppDbContext db, StocktakeService stocktakes)
    {
        _db = db;
        _stocktakes = stocktakes;
    }

    public async Task<IActionResult> Index(int? warehouseId, DocumentStatus? status, DateOnly? from, DateOnly? to,
        int page = 1)
    {
        var paged = await Filter(warehouseId, status, from, to)
            .OrderByDescending(x => x.StocktakeDate).ThenByDescending(x => x.Id)
            .ToPagedResultAsync(page, 15);
        var ids = paged.Items.Select(x => x.Id).ToList();
        var stats = await _db.StocktakeLines.AsNoTracking()
            .Where(x => ids.Contains(x.StocktakeId))
            .GroupBy(x => x.StocktakeId)
            .Select(g => new
            {
                Id = g.Key,
                Lines = g.Count(),
                Counted = g.Count(x => x.CountedQuantity != null),
                Diff = g.Count(x => x.CountedQuantity != null && x.Difference != 0),
                Value = g.Sum(x => (x.Difference < 0 ? -x.Difference : x.Difference) * x.UnitCost)
            })
            .ToDictionaryAsync(x => x.Id, x => new StocktakeListStats(x.Lines, x.Counted, x.Diff, x.Value));

        return View(new StocktakeListViewModel
        {
            WarehouseId = warehouseId,
            Status = status,
            From = from,
            To = to,
            WarehouseOptions = await ErpLookups.WarehouseOptionsAsync(_db),
            Stocktakes = paged,
            Stats = stats
        });
    }

    public async Task<IActionResult> Details(int id)
    {
        var stocktake = await _db.Stocktakes.AsNoTracking()
            .Include(x => x.Warehouse)
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .Include(x => x.Lines).ThenInclude(x => x.Lot)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (stocktake is null)
        {
            return NotFound();
        }

        stocktake.Lines = stocktake.Lines
            .OrderBy(x => x.Item?.Code).ThenBy(x => x.Lot?.ExpiryDate ?? DateOnly.MaxValue).ThenBy(x => x.Lot?.LotNumber)
            .ToList();
        return View(new StocktakeDetailsViewModel
        {
            Stocktake = stocktake,
            UserNames = await ErpLookups.UserNamesAsync(_db, new[]
            {
                stocktake.CreatedById, stocktake.SubmittedById, stocktake.ApprovedById, stocktake.PostedById,
                stocktake.CancelledById
            })
        });
    }

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var model = new StocktakeCreateViewModel();
        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(StocktakeCreateViewModel model)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var stocktake = await _stocktakes.CreateAsync(model.WarehouseId, model.StocktakeDate, model.Note, CurrentUser);
                Success($"Đã lập phiếu kiểm kê {stocktake.StocktakeNo} với {stocktake.Lines.Count} dòng vật tư × lô. Nhập số đếm thực tế rồi trình duyệt.");
                return RedirectToAction(nameof(Details), new { id = stocktake.Id });
            }
            catch (BusinessRuleException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        await FillOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(ValueCountLimit = StocktakeService.MaxLines * 3 + 64)]
    public async Task<IActionResult> SaveCounts(int id, StocktakeCountFormModel model, bool submitAfterSave = false)
    {
        try
        {
            var counts = (model.Counts ?? new List<StocktakeCountLineModel>())
                .Select(x => new StocktakeCountInput(x.LineId, x.CountedQuantity, x.Note))
                .ToList();
            await _stocktakes.SaveCountsAsync(id, counts, CurrentUser);
            if (submitAfterSave)
            {
                await _stocktakes.SubmitAsync(id, CurrentUser);
                Success("Đã lưu số đếm và trình duyệt phiếu kiểm kê.");
            }
            else
            {
                Success("Đã lưu số đếm.");
            }
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Approve(int id) =>
        RunAsync(id, () => _stocktakes.ApproveAsync(id, CurrentUser), "Đã phê duyệt phiếu kiểm kê. Thủ kho có thể ghi sổ điều chỉnh.");

    [Authorize(Roles = "Administrator,Warehouse")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Post(int id) =>
        RunAsync(id, () => _stocktakes.PostAsync(id, CurrentUser), "Đã ghi sổ điều chỉnh tồn kho theo kiểm kê.");

    [Authorize(Roles = "Administrator,Manager,Warehouse")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Cancel(int id, string? reason) =>
        RunAsync(id, () => _stocktakes.CancelAsync(id, reason, CurrentUser), "Đã hủy phiếu kiểm kê.");

    public async Task<IActionResult> Export(int? warehouseId, DocumentStatus? status, DateOnly? from, DateOnly? to)
    {
        var rows = await Filter(warehouseId, status, from, to)
            .Include(x => x.Lines)
            .OrderByDescending(x => x.StocktakeDate).ThenByDescending(x => x.Id)
            .Take(2000).ToListAsync();
        return Csv.Export($"kiem-ke-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[] { "Số phiếu", "Ngày kiểm kê", "Kho", "Trạng thái", "Số dòng", "Dòng lệch", "Tăng (SL)", "Giảm (SL)", "Ghi chú" },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.StocktakeNo, x.StocktakeDate, x.Warehouse?.Name ?? "", UiText.StatusLabel(x.Status), x.Lines.Count,
                x.Lines.Count(l => l.CountedQuantity != null && l.Difference != 0),
                x.Lines.Where(l => l.Difference > 0).Sum(l => l.Difference),
                x.Lines.Where(l => l.Difference < 0).Sum(l => -l.Difference), x.Note ?? ""
            }));
    }

    private IQueryable<Stocktake> Filter(int? warehouseId, DocumentStatus? status, DateOnly? from, DateOnly? to)
    {
        var query = _db.Stocktakes.AsNoTracking().Include(x => x.Warehouse).AsQueryable();
        if (warehouseId is not null) query = query.Where(x => x.WarehouseId == warehouseId);
        if (status is not null) query = query.Where(x => x.Status == status);
        if (from is not null) query = query.Where(x => x.StocktakeDate >= from);
        if (to is not null) query = query.Where(x => x.StocktakeDate <= to);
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

    private async Task FillOptionsAsync(StocktakeCreateViewModel model)
    {
        model.WarehouseOptions = await ErpLookups.WarehouseOptionsAsync(_db, true, model.WarehouseId);
    }
}
