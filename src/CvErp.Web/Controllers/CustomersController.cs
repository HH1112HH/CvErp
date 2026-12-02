using CvErp.Domain.Entities;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Danh mục khách hàng mua thành phẩm.</summary>
public class CustomersController : BaseController
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public CustomersController(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IActionResult> Index(string? search, bool? active, int page = 1)
    {
        var query = _db.Customers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.Code.Contains(keyword)
                                     || x.Name.Contains(keyword)
                                     || (x.TaxCode != null && x.TaxCode.Contains(keyword))
                                     || (x.Phone != null && x.Phone.Contains(keyword)));
        }

        if (active is not null)
        {
            query = query.Where(x => x.IsActive == active);
        }

        return View(new CustomerListViewModel
        {
            Search = search,
            Active = active,
            Customers = await query.OrderBy(x => x.Code).ToPagedResultAsync(page, 15)
        });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpGet]
    public IActionResult Create() => View(new CustomerEditViewModel());

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CustomerEditViewModel model)
    {
        var code = (model.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (await _db.Customers.AnyAsync(x => x.Code == code))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã khách hàng đã tồn tại.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var customer = new Customer
        {
            Code = code,
            Name = model.Name.Trim(),
            TaxCode = Clean(model.TaxCode),
            Address = Clean(model.Address),
            ContactName = Clean(model.ContactName),
            Phone = Clean(model.Phone),
            Email = Clean(model.Email),
            Note = Clean(model.Note),
            IsActive = model.IsActive,
            CreatedAt = DateTime.UtcNow
        };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(CurrentUser, "CREATE", nameof(Customer), customer.Id.ToString(),
            $"Tạo khách hàng {customer.Code} - {customer.Name}");

        Success($"Đã thêm khách hàng {customer.Code}.");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (customer is null)
        {
            return NotFound();
        }

        return View(new CustomerEditViewModel
        {
            Id = customer.Id,
            Code = customer.Code,
            Name = customer.Name,
            TaxCode = customer.TaxCode,
            Address = customer.Address,
            ContactName = customer.ContactName,
            Phone = customer.Phone,
            Email = customer.Email,
            Note = customer.Note,
            IsActive = customer.IsActive
        });
    }

    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, CustomerEditViewModel model)
    {
        var customer = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
        if (customer is null)
        {
            return NotFound();
        }

        var code = (model.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (await _db.Customers.AnyAsync(x => x.Code == code && x.Id != id))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã khách hàng đã được dùng bởi khách hàng khác.");
        }

        if (!ModelState.IsValid)
        {
            model.Id = id;
            return View(model);
        }

        customer.Code = code;
        customer.Name = model.Name.Trim();
        customer.TaxCode = Clean(model.TaxCode);
        customer.Address = Clean(model.Address);
        customer.ContactName = Clean(model.ContactName);
        customer.Phone = Clean(model.Phone);
        customer.Email = Clean(model.Email);
        customer.Note = Clean(model.Note);
        customer.IsActive = model.IsActive;

        await _db.SaveChangesAsync();
        await _audit.LogAsync(CurrentUser, "UPDATE", nameof(Customer), customer.Id.ToString(),
            $"Cập nhật khách hàng {customer.Code} - {customer.Name}");

        Success($"Đã cập nhật khách hàng {customer.Code}.");
        return RedirectToAction(nameof(Index));
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
