using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Phòng ban và lịch sử chức danh của người dùng.</summary>
[Authorize(Roles = "Administrator")]
public class DepartmentsController : BaseController
{
    private readonly AppDbContext _db;
    private readonly DepartmentService _departments;

    public DepartmentsController(AppDbContext db, DepartmentService departments)
    {
        _db = db;
        _departments = departments;
    }

    public async Task<IActionResult> Index()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var users = await _db.Users.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.FullName)
            .Select(x => new { x.Id, x.FullName, x.UserName })
            .ToListAsync();

        var model = new DepartmentListViewModel
        {
            Departments = await _departments.GetDepartmentsAsync(),
            Assignments = await _departments.GetAssignmentsAsync(today),
            UserOptions = users.Select(x => new SelectListItem(
                string.IsNullOrWhiteSpace(x.FullName) ? x.UserName : $"{x.FullName} ({x.UserName})",
                x.Id)).ToList()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(DepartmentCreateModel model)
    {
        if (!ModelState.IsValid)
        {
            Error("Vui lòng nhập đủ mã và tên phòng ban.");
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await _departments.CreateDepartmentAsync(model.Code, model.Name, model.EffectiveFrom, CurrentUser);
            Success($"Đã tạo phòng ban {model.Code.Trim().ToUpperInvariant()}.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(UserDepartmentAssignModel model)
    {
        if (!ModelState.IsValid)
        {
            Error("Vui lòng chọn người dùng, phòng ban và nhập chức danh.");
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await _departments.AssignUserAsync(model.UserId, model.DepartmentId, model.JobTitle,
                model.EffectiveFrom, CurrentUser);
            Success("Đã ghi nhận phân công phòng ban/chức danh.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int id, DateOnly effectiveTo)
    {
        try
        {
            await _departments.CloseDepartmentAsync(id, effectiveTo, CurrentUser);
            Success("Đã đóng phòng ban và kết thúc các phân công liên quan.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Index));
    }
}
