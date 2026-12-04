using CvErp.Domain.Constants;
using CvErp.Domain.Manufacturing;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Nhật ký ca máy: sản lượng, phế phẩm, phút dừng theo nguyên nhân — nguồn dữ liệu OEE (3.4).</summary>
public class MachineLogsController : BaseController
{
    private const string EditorRoles = "Administrator,Manager,Production";
    private readonly AppDbContext _db;
    private readonly MachineLogService _logs;

    public MachineLogsController(AppDbContext db, MachineLogService logs)
    {
        _db = db;
        _logs = logs;
    }

    public async Task<IActionResult> Index(int? machineId, DateOnly? from, DateOnly? to, int page = 1)
    {
        var (start, end) = ResolveRange(from, to, 1);
        var query = _db.MachineShiftLogs.AsNoTracking()
            .Where(x => x.LogDate >= start && x.LogDate <= end);
        if (machineId is not null)
        {
            query = query.Where(x => x.MachineId == machineId);
        }

        var totals = await query
            .Select(x => new
            {
                x.PlannedMinutes,
                Stop = x.Stops.Sum(s => s.Minutes),
                x.OutputQuantity,
                x.DefectQuantity,
                x.RatedOutputPerHour
            })
            .ToListAsync();

        var logs = await query
            .Include(x => x.Machine)
            .Include(x => x.Stops)
            .AsSplitQuery()
            .OrderByDescending(x => x.LogDate).ThenByDescending(x => x.Shift).ThenBy(x => x.Machine!.Code)
            .ToPagedResultAsync(page, 25);

        return View(new MachineLogListViewModel
        {
            MachineId = machineId,
            From = start,
            To = end,
            Machines = await MachineOptionsAsync(machineId, activeOnly: false),
            Logs = logs,
            Total = OeeTotals.Sum(totals.Select(x =>
                OeeMath.ForShift(x.PlannedMinutes, x.Stop, x.OutputQuantity, x.DefectQuantity, x.RatedOutputPerHour))),
            CanCreate = IsAdmin || IsManager || User.IsInRole(AppRoles.Production),
            CanDelete = CanApprove
        });
    }

    [Authorize(Roles = EditorRoles)]
    [HttpGet]
    public async Task<IActionResult> Create(int? machineId)
    {
        var model = new MachineLogCreateViewModel { MachineId = machineId ?? 0 };
        await FillLookupsAsync(model);
        return View(model);
    }

    [Authorize(Roles = EditorRoles)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MachineLogCreateViewModel model)
    {
        if (ModelState.IsValid)
        {
            var input = new MachineShiftLogInput(model.MachineId, model.LogDate, model.Shift, model.PlannedMinutes,
                model.OutputQuantity, model.DefectQuantity, model.Note,
                model.Stops.Where(x => x.Minutes is > 0)
                    .Select(x => new MachineStopInput(x.Reason, x.Minutes!.Value, x.Note))
                    .ToList());
            try
            {
                var log = await _logs.CreateAsync(input, CurrentUser);
                Success($"Đã ghi nhật ký ca {log.Shift} ngày {log.LogDate:dd/MM/yyyy}.");
                return RedirectToAction(nameof(Index), new { machineId = log.MachineId });
            }
            catch (BusinessRuleException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
            }
        }

        await FillLookupsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? returnUrl)
    {
        try
        {
            await _logs.DeleteAsync(id, CurrentUser);
            Success("Đã xóa nhật ký ca.");
        }
        catch (BusinessRuleException ex)
        {
            Error(ex.Message);
        }

        return LocalRedirectOr(returnUrl);
    }

    private async Task FillLookupsAsync(MachineLogCreateViewModel model)
    {
        model.EnsureStopLines();
        model.Machines = await MachineOptionsAsync(model.MachineId, activeOnly: true);
        model.MachineRates = await _db.Machines.AsNoTracking()
            .Where(x => x.IsActive)
            .ToDictionaryAsync(x => x.Id, x => x.RatedOutputPerHour);
    }

    private async Task<List<SelectListItem>> MachineOptionsAsync(int? selected, bool activeOnly)
    {
        var query = _db.Machines.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        return await query.OrderBy(x => x.Code)
            .Select(x => new SelectListItem(x.Code + " — " + x.Name, x.Id.ToString(), x.Id == selected))
            .ToListAsync();
    }
}
