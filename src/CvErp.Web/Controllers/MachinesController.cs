using CvErp.Domain.Entities;
using CvErp.Domain.Manufacturing;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Danh mục máy/tổ máy cho OEE (3.4).</summary>
public class MachinesController : BaseController
{
    private const int RecentDays = 30;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public MachinesController(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IActionResult> Index(string? search, bool? active)
    {
        var query = _db.Machines.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.Code.Contains(keyword) || x.Name.Contains(keyword) || x.Area.Contains(keyword));
        }

        if (active is not null)
        {
            query = query.Where(x => x.IsActive == active);
        }

        var machines = await query.OrderBy(x => x.Code).ToListAsync();
        var ids = machines.Select(x => x.Id).ToList();
        var since = DateOnly.FromDateTime(DateTime.Today).AddDays(-RecentDays);
        var stats = await _db.MachineShiftLogs.AsNoTracking()
            .Where(x => ids.Contains(x.MachineId))
            .GroupBy(x => x.MachineId)
            .Select(g => new { MachineId = g.Key, Count = g.Count(), Last = g.Max(x => x.LogDate) })
            .ToDictionaryAsync(x => x.MachineId);
        var recent = await _db.MachineShiftLogs.AsNoTracking()
            .Where(x => ids.Contains(x.MachineId) && x.LogDate >= since)
            .Select(x => new
            {
                x.MachineId,
                x.PlannedMinutes,
                Stop = x.Stops.Sum(s => s.Minutes),
                x.OutputQuantity,
                x.DefectQuantity,
                x.RatedOutputPerHour
            })
            .ToListAsync();

        return View(new MachineListViewModel
        {
            Search = search,
            Active = active,
            Machines = machines.Select(machine =>
            {
                stats.TryGetValue(machine.Id, out var stat);
                var totals = OeeTotals.Sum(recent.Where(x => x.MachineId == machine.Id)
                    .Select(x => OeeMath.ForShift(x.PlannedMinutes, x.Stop, x.OutputQuantity, x.DefectQuantity,
                        x.RatedOutputPerHour)));
                return new MachineListRow(machine, stat?.Count ?? 0, stat?.Last, totals);
            }).ToList()
        });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public IActionResult Create() => View(new MachineEditViewModel());

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MachineEditViewModel model)
    {
        var code = model.Code.Trim().ToUpperInvariant();
        if (await _db.Machines.AnyAsync(x => x.Code == code))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã máy đã tồn tại.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var machine = new Machine
        {
            Code = code,
            Name = model.Name.Trim(),
            Area = model.Area?.Trim() ?? string.Empty,
            RatedOutputPerHour = model.RatedOutputPerHour,
            Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim(),
            IsActive = model.IsActive,
            CreatedAt = DateTime.UtcNow
        };
        _db.Machines.Add(machine);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(CurrentUser, "CREATE", nameof(Machine), machine.Id.ToString(),
            $"Tạo máy {machine.Code} - {machine.Name}, công suất {machine.RatedOutputPerHour:N1} kg/giờ");

        Success($"Đã thêm máy {machine.Code}.");
        return RedirectToAction(nameof(Index));
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var machine = await _db.Machines.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (machine is null)
        {
            return NotFound();
        }

        return View(new MachineEditViewModel
        {
            Id = machine.Id,
            Code = machine.Code,
            Name = machine.Name,
            Area = machine.Area,
            RatedOutputPerHour = machine.RatedOutputPerHour,
            Note = machine.Note,
            IsActive = machine.IsActive
        });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, MachineEditViewModel model)
    {
        var machine = await _db.Machines.FirstOrDefaultAsync(x => x.Id == id);
        if (machine is null)
        {
            return NotFound();
        }

        var code = model.Code.Trim().ToUpperInvariant();
        if (await _db.Machines.AnyAsync(x => x.Code == code && x.Id != id))
        {
            ModelState.AddModelError(nameof(model.Code), "Mã máy đã được dùng bởi máy khác.");
        }

        if (!ModelState.IsValid)
        {
            model.Id = id;
            return View(model);
        }

        var oldRate = machine.RatedOutputPerHour;
        machine.Code = code;
        machine.Name = model.Name.Trim();
        machine.Area = model.Area?.Trim() ?? string.Empty;
        machine.RatedOutputPerHour = model.RatedOutputPerHour;
        machine.Note = string.IsNullOrWhiteSpace(model.Note) ? null : model.Note.Trim();
        machine.IsActive = model.IsActive;
        await _db.SaveChangesAsync();

        var rateNote = oldRate == machine.RatedOutputPerHour
            ? string.Empty
            : $", công suất {oldRate:N1} → {machine.RatedOutputPerHour:N1} kg/giờ (chỉ áp dụng cho nhật ký mới)";
        await _audit.LogAsync(CurrentUser, "UPDATE", nameof(Machine), machine.Id.ToString(),
            $"Cập nhật máy {machine.Code} - {machine.Name}{rateNote}");

        Success($"Đã cập nhật máy {machine.Code}.");
        return RedirectToAction(nameof(Index));
    }
}
