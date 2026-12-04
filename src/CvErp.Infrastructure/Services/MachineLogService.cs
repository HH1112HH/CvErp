using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

public sealed record MachineStopInput(MachineStopReason Reason, int Minutes, string? Note = null);

public sealed record MachineShiftLogInput(
    int MachineId,
    DateOnly LogDate,
    int Shift,
    int PlannedMinutes,
    decimal OutputQuantity,
    decimal DefectQuantity,
    string? Note,
    IReadOnlyList<MachineStopInput> Stops);

/// <summary>
/// Ghi/xóa nhật ký ca máy cho OEE (3.4). Kiểm tra: máy đang hoạt động, ngày thuộc kỳ ghi sổ đang mở,
/// không trùng máy + ngày + ca, tổng phút dừng ≤ thời gian kế hoạch, phế phẩm ≤ sản lượng và
/// performance không vượt <see cref="OeeMath.MaxPlausiblePerformance"/> (thường là nhập sai).
/// </summary>
public class MachineLogService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public MachineLogService(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<MachineShiftLog> CreateAsync(MachineShiftLogInput input, UserContext user,
        CancellationToken cancellationToken = default)
    {
        var machine = await _db.Machines.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == input.MachineId, cancellationToken)
            ?? throw new BusinessRuleException("Không tìm thấy máy.");
        if (!machine.IsActive)
        {
            throw new BusinessRuleException($"Máy {machine.Code} đã ngừng sử dụng, không ghi nhật ký được.");
        }

        var stops = (input.Stops ?? Array.Empty<MachineStopInput>()).Where(x => x.Minutes != 0).ToList();
        Validate(input, stops, machine.RatedOutputPerHour, machine.Code);
        PostingPeriodPolicy.EnsurePostable(input.LogDate, $"nhật ký ca {input.Shift} máy {machine.Code}");

        if (await _db.MachineShiftLogs.AnyAsync(x => x.MachineId == input.MachineId && x.LogDate == input.LogDate
                && x.Shift == input.Shift, cancellationToken))
        {
            throw new BusinessRuleException(
                $"Máy {machine.Code} đã có nhật ký ca {input.Shift} ngày {input.LogDate:dd/MM/yyyy}.");
        }

        var log = new MachineShiftLog
        {
            MachineId = machine.Id,
            LogDate = input.LogDate,
            Shift = input.Shift,
            PlannedMinutes = input.PlannedMinutes,
            OutputQuantity = input.OutputQuantity,
            DefectQuantity = input.DefectQuantity,
            RatedOutputPerHour = machine.RatedOutputPerHour,
            Note = Clean(input.Note),
            CreatedById = user.UserId,
            CreatedAt = DateTime.UtcNow,
            Stops = stops.Select(x => new MachineStop { Reason = x.Reason, Minutes = x.Minutes, Note = Clean(x.Note) })
                .ToList()
        };

        _db.MachineShiftLogs.Add(log);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Chỉ lỗi trùng unique index (máy + ngày + ca) mới là "người khác vừa nhập"; lỗi khác ném tiếp.
            _db.ChangeTracker.Clear();
            throw new BusinessRuleException(
                $"Không lưu được nhật ký ca {input.Shift} máy {machine.Code} ngày {input.LogDate:dd/MM/yyyy} " +
                "(có thể vừa được người khác nhập).");
        }

        var totals = OeeMath.ForShift(log.PlannedMinutes, stops.Sum(x => x.Minutes), log.OutputQuantity,
            log.DefectQuantity, log.RatedOutputPerHour);
        await _audit.LogAsync(user, "CREATE", nameof(MachineShiftLog), log.Id.ToString(),
            $"Nhật ký ca {log.Shift} máy {machine.Code} ngày {log.LogDate:dd/MM/yyyy}: OEE {totals.OeePct:0.0}%");
        return log;
    }

    public async Task DeleteAsync(int id, UserContext user, CancellationToken cancellationToken = default)
    {
        var log = await _db.MachineShiftLogs.Include(x => x.Machine)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new BusinessRuleException("Không tìm thấy nhật ký ca.");
        var code = log.Machine?.Code ?? log.MachineId.ToString();
        PostingPeriodPolicy.EnsurePostable(log.LogDate, $"xóa nhật ký ca {log.Shift} máy {code}");

        _db.MachineShiftLogs.Remove(log);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.LogAsync(user, "DELETE", nameof(MachineShiftLog), id.ToString(),
            $"Xóa nhật ký ca {log.Shift} máy {code} ngày {log.LogDate:dd/MM/yyyy}");
    }

    /// <summary>Kiểm tra số liệu một ca; ném <see cref="BusinessRuleException"/> với thông báo tiếng Việt.</summary>
    public static void Validate(MachineShiftLogInput input, IReadOnlyList<MachineStopInput> stops,
        decimal ratedOutputPerHour, string machineCode)
    {
        if (input.Shift is < 1 or > OeeMath.ShiftCount)
        {
            throw new BusinessRuleException("Ca phải từ 1 đến 3.");
        }

        if (input.PlannedMinutes is < 1 or > OeeMath.ShiftMinutes)
        {
            throw new BusinessRuleException($"Thời gian kế hoạch phải từ 1 đến {OeeMath.ShiftMinutes} phút.");
        }

        if (input.OutputQuantity < 0 || input.DefectQuantity < 0)
        {
            throw new BusinessRuleException("Sản lượng và phế phẩm không được âm.");
        }

        if (input.DefectQuantity > input.OutputQuantity)
        {
            throw new BusinessRuleException("Phế phẩm không được lớn hơn tổng sản lượng của ca.");
        }

        if (stops.Any(x => x.Minutes < 0))
        {
            throw new BusinessRuleException("Số phút dừng máy phải lớn hơn 0.");
        }

        if (stops.Any(x => !Enum.IsDefined(x.Reason)))
        {
            throw new BusinessRuleException("Nguyên nhân dừng máy không hợp lệ.");
        }

        var stopMinutes = stops.Sum(x => x.Minutes);
        if (stopMinutes > input.PlannedMinutes)
        {
            throw new BusinessRuleException(
                $"Tổng thời gian dừng ({stopMinutes} phút) vượt thời gian kế hoạch ({input.PlannedMinutes} phút).");
        }

        var totals = OeeMath.ForShift(input.PlannedMinutes, stopMinutes, input.OutputQuantity, input.DefectQuantity,
            ratedOutputPerHour);
        if (totals.RunMinutes == 0 && input.OutputQuantity > 0)
        {
            throw new BusinessRuleException("Máy dừng cả ca nhưng vẫn ghi sản lượng — kiểm tra lại phút dừng.");
        }

        if (totals.IdealOutputQuantity > 0 && totals.Performance > OeeMath.MaxPlausiblePerformance)
        {
            throw new BusinessRuleException(
                $"Sản lượng {input.OutputQuantity:N0} vượt {OeeMath.MaxPlausiblePerformance:P0} công suất lý tưởng " +
                $"({totals.IdealOutputQuantity:N0} trong {totals.RunMinutes:0} phút chạy) của máy {machineCode}. " +
                "Kiểm tra sản lượng, phút dừng hoặc công suất định mức.");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
