using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.MasterData;
using CvErp.Web.ViewModels.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

public class ItemsController : BaseController
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public ItemsController(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IActionResult> Index(string? search, ItemType? type, string? category, bool? active, int page = 1)
    {
        var query = _db.Items.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.Code.Contains(keyword) || x.Name.Contains(keyword));
        }

        if (type is not null)
        {
            query = query.Where(x => x.Type == type);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(x => x.Category == category);
        }

        if (active is not null)
        {
            query = query.Where(x => x.IsActive == active);
        }

        var model = new ItemListViewModel
        {
            Search = search,
            Type = type,
            Category = category,
            Active = active,
            Categories = await _db.Items.AsNoTracking()
                .Where(x => x.Category != "")
                .Select(x => x.Category)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync(),
            Items = await query.OrderBy(x => x.Code).ToPagedResultAsync(page, 15)
        };

        return View(model);
    }

    /// <summary>Phiếu nhãn QR để in dán lên vật tư / kệ kho.</summary>
    [HttpGet]
    public async Task<IActionResult> Labels(string? ids, string? search, ItemType? type, string? category, int copies = 1)
    {
        copies = Math.Clamp(copies, 1, 10);
        var idList = (ids ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => int.TryParse(value, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .Take(100)
            .ToList();

        var query = _db.Items.AsNoTracking().AsQueryable();
        if (idList.Count > 0)
        {
            query = query.Where(x => idList.Contains(x.Id));
        }
        else
        {
            query = query.Where(x => x.IsActive);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var keyword = search.Trim();
                query = query.Where(x => x.Code.Contains(keyword) || x.Name.Contains(keyword));
            }

            if (type is not null)
            {
                query = query.Where(x => x.Type == type);
            }

            if (!string.IsNullOrWhiteSpace(category))
            {
                query = query.Where(x => x.Category == category);
            }
        }

        var items = await query.OrderBy(x => x.Code).Take(100).ToListAsync();
        var labels = items
            .SelectMany(item =>
            {
                var qrSvg = ItemQr.BuildSvg(item.Code);
                return Enumerable.Range(0, copies).Select(_ => new ItemLabelRow(
                    item.Id,
                    item.Code,
                    item.Name,
                    item.Unit,
                    item.Category,
                    ItemQr.BuildPayload(item.Code),
                    qrSvg));
            })
            .ToList();

        return View(new ItemLabelsViewModel
        {
            Ids = ids,
            Search = search,
            Type = type,
            Category = category,
            Copies = copies,
            Labels = labels
        });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public async Task<IActionResult> Create() => View(await WithSuppliersAsync(new ItemEditViewModel()));

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ItemEditViewModel model)
    {
        if (await _db.Items.AnyAsync(x => x.Code == model.Code.Trim()))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã vật tư đã tồn tại.");
        }

        await ValidateDefaultSupplierAsync(model);
        if (!ModelState.IsValid)
        {
            return View(await WithSuppliersAsync(model));
        }

        var item = new Item
        {
            Code = model.Code.Trim().ToUpperInvariant(),
            Name = model.Name.Trim(),
            Unit = model.Unit.Trim(),
            Category = model.Category.Trim(),
            Type = model.Type,
            MinStock = model.MinStock,
            StandardCost = model.StandardCost,
            LeadTimeDays = model.LeadTimeDays,
            OrderingCost = model.OrderingCost,
            HoldingCostRatePct = model.HoldingCostRatePct,
            IsActive = model.IsActive,
            IsLotTracked = model.IsLotTracked,
            DefaultSupplierId = model.Type == ItemType.RawMaterial ? model.DefaultSupplierId : null,
            CreatedAt = DateTime.UtcNow
        };

        _db.Items.Add(item);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(CurrentUser, "CREATE", nameof(Item), item.Id.ToString(),
            $"Tạo vật tư {item.Code} - {item.Name}");

        Success($"Đã thêm vật tư {item.Code}.");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (item is null)
        {
            return NotFound();
        }

        return View(await WithSuppliersAsync(new ItemEditViewModel
        {
            Id = item.Id,
            Code = item.Code,
            Name = item.Name,
            Unit = item.Unit,
            Category = item.Category,
            Type = item.Type,
            MinStock = item.MinStock,
            StandardCost = item.StandardCost,
            LeadTimeDays = item.LeadTimeDays,
            OrderingCost = item.OrderingCost,
            HoldingCostRatePct = item.HoldingCostRatePct,
            IsActive = item.IsActive,
            IsLotTracked = item.IsLotTracked,
            DefaultSupplierId = item.DefaultSupplierId
        }));
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ItemEditViewModel model)
    {
        var item = await _db.Items.FirstOrDefaultAsync(x => x.Id == id);
        if (item is null)
        {
            return NotFound();
        }

        if (await _db.Items.AnyAsync(x => x.Code == model.Code.Trim() && x.Id != id))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã vật tư đã được dùng bởi vật tư khác.");
        }

        await ValidateDefaultSupplierAsync(model);
        if (!ModelState.IsValid)
        {
            model.Id = id;
            return View(await WithSuppliersAsync(model));
        }

        item.Code = model.Code.Trim().ToUpperInvariant();
        item.Name = model.Name.Trim();
        item.Unit = model.Unit.Trim();
        item.Category = model.Category.Trim();
        item.Type = model.Type;
        item.MinStock = model.MinStock;
        item.StandardCost = model.StandardCost;
        item.LeadTimeDays = model.LeadTimeDays;
        item.OrderingCost = model.OrderingCost;
        item.HoldingCostRatePct = model.HoldingCostRatePct;
        item.IsActive = model.IsActive;
        item.IsLotTracked = model.IsLotTracked;
        item.DefaultSupplierId = model.Type == ItemType.RawMaterial ? model.DefaultSupplierId : null;

        await _db.SaveChangesAsync();
        await _audit.LogAsync(CurrentUser, "UPDATE", nameof(Item), item.Id.ToString(),
            $"Cập nhật vật tư {item.Code} - {item.Name}");

        Success($"Đã cập nhật vật tư {item.Code}.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<ItemEditViewModel> WithSuppliersAsync(ItemEditViewModel model)
    {
        model.SupplierOptions = await ErpLookups.SupplierOptionsAsync(_db, true, model.DefaultSupplierId);
        return model;
    }

    private async Task ValidateDefaultSupplierAsync(ItemEditViewModel model)
    {
        if (model.DefaultSupplierId is not null
            && !await _db.Suppliers.AnyAsync(x => x.Id == model.DefaultSupplierId && x.IsActive))
        {
            ModelState.AddModelError(nameof(model.DefaultSupplierId), "Nhà cung cấp mặc định không hợp lệ.");
        }
    }
}
