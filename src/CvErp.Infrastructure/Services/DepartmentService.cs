using CvErp.Domain.Entities;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Phòng ban và lịch sử chức danh của người dùng theo thời gian.
/// Chứng từ in ra lấy đúng phòng ban/chức danh tại ngày lập.
/// </summary>
public class DepartmentService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public DepartmentService(AppDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public Task<List<Department>> GetDepartmentsAsync() =>
        _db.Departments.AsNoTracking()
            .OrderBy(x => x.Code)
            .ToListAsync();

    public Task<List<UserDepartment>> GetAssignmentsAsync(DateOnly date) =>
        _db.UserDepartments.AsNoTracking()
            .Include(x => x.User)
            .Include(x => x.Department)
            .Where(x => x.EffectiveFrom <= date && (x.EffectiveTo == null || date < x.EffectiveTo))
            .OrderBy(x => x.Department!.Name)
            .ThenBy(x => x.User!.FullName)
            .ToListAsync();

    public Task<List<UserDepartment>> GetUserHistoryAsync(string userId) =>
        _db.UserDepartments.AsNoTracking()
            .Include(x => x.Department)
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.EffectiveFrom)
            .ToListAsync();

    public Task<UserDepartment?> GetAssignmentAtAsync(string userId, DateOnly date) =>
        _db.UserDepartments.AsNoTracking()
            .Include(x => x.Department)
            .Where(x => x.UserId == userId
                        && x.EffectiveFrom <= date
                        && (x.EffectiveTo == null || date < x.EffectiveTo))
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();

    public async Task<Department> CreateDepartmentAsync(string code, string name, DateOnly effectiveFrom,
        UserContext user)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleException("Vui lòng nhập mã và tên phòng ban.");
        }

        code = code.Trim().ToUpperInvariant();
        if (await _db.Departments.AnyAsync(x => x.Code == code))
        {
            throw new BusinessRuleException($"Mã phòng ban {code} đã tồn tại.");
        }

        if (effectiveFrom == default)
        {
            effectiveFrom = DateOnly.FromDateTime(DateTime.Today);
        }

        var department = new Department
        {
            Code = code,
            Name = name.Trim(),
            EffectiveFrom = effectiveFrom,
            CreatedAt = DateTime.UtcNow
        };
        _db.Departments.Add(department);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CREATE", nameof(Department), department.Id.ToString(),
            $"Tạo phòng ban {department.Code} — {department.Name} hiệu lực từ {effectiveFrom:dd/MM/yyyy}");
        return department;
    }

    /// <summary>Đóng phòng ban: chấm dứt hiệu lực và đóng các phân công còn mở.</summary>
    public async Task CloseDepartmentAsync(int id, DateOnly effectiveTo, UserContext user)
    {
        var department = await _db.Departments.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phòng ban.");

        if (department.EffectiveTo is not null)
        {
            throw new BusinessRuleException("Phòng ban đã được đóng trước đó.");
        }

        if (effectiveTo <= department.EffectiveFrom)
        {
            throw new BusinessRuleException("Ngày kết thúc phải sau ngày bắt đầu hiệu lực.");
        }

        department.EffectiveTo = effectiveTo;

        var assignments = await _db.UserDepartments
            .Where(x => x.DepartmentId == id && x.EffectiveTo == null)
            .ToListAsync();
        foreach (var assignment in assignments)
        {
            assignment.EffectiveTo = effectiveTo;
        }

        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "UPDATE", nameof(Department), department.Id.ToString(),
            $"Đóng phòng ban {department.Code} từ {effectiveTo:dd/MM/yyyy}");
    }

    /// <summary>
    /// Gán người dùng vào phòng ban/chức danh. Phân công đang mở sẽ được đóng
    /// tại ngày hiệu lực mới; nếu đã có phân công bắt đầu cùng ngày thì cập nhật.
    /// </summary>
    public async Task<UserDepartment> AssignUserAsync(string userId, int departmentId, string jobTitle,
        DateOnly effectiveFrom, UserContext user)
    {
        if (string.IsNullOrWhiteSpace(jobTitle))
        {
            throw new BusinessRuleException("Vui lòng nhập chức danh.");
        }

        if (effectiveFrom == default)
        {
            effectiveFrom = DateOnly.FromDateTime(DateTime.Today);
        }

        var account = await _db.Users.FirstOrDefaultAsync(x => x.Id == userId)
            ?? throw new BusinessRuleException("Không tìm thấy người dùng.");

        var department = await _db.Departments.FirstOrDefaultAsync(x => x.Id == departmentId)
            ?? throw new BusinessRuleException("Không tìm thấy phòng ban.");
        if (department.EffectiveFrom > effectiveFrom
            || (department.EffectiveTo is not null && effectiveFrom >= department.EffectiveTo))
        {
            throw new BusinessRuleException("Phòng ban không hiệu lực tại ngày phân công.");
        }

        var openAssignments = await _db.UserDepartments
            .Where(x => x.UserId == userId && x.EffectiveTo == null)
            .OrderBy(x => x.EffectiveFrom)
            .ToListAsync();

        var sameDay = openAssignments.FirstOrDefault(x => x.EffectiveFrom == effectiveFrom);
        if (sameDay is not null)
        {
            sameDay.DepartmentId = departmentId;
            sameDay.JobTitle = jobTitle.Trim();
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "UPDATE", nameof(UserDepartment), sameDay.Id.ToString(),
                $"Cập nhật phân công {account.UserName}: {department.Name} — {sameDay.JobTitle}");
            return sameDay;
        }

        var latest = await _db.UserDepartments.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync();
        if (latest is not null && effectiveFrom <= latest.EffectiveFrom)
        {
            throw new BusinessRuleException(
                $"Ngày hiệu lực phải sau phân công gần nhất (từ {latest.EffectiveFrom:dd/MM/yyyy}). " +
                "Lịch sử chức danh chỉ được nối tiếp, không sửa lùi.");
        }

        foreach (var open in openAssignments.Where(x => x.EffectiveFrom < effectiveFrom))
        {
            open.EffectiveTo = effectiveFrom;
        }

        var assignment = new UserDepartment
        {
            UserId = userId,
            DepartmentId = departmentId,
            JobTitle = jobTitle.Trim(),
            EffectiveFrom = effectiveFrom,
            CreatedAt = DateTime.UtcNow
        };
        _db.UserDepartments.Add(assignment);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(user, "CREATE", nameof(UserDepartment), assignment.Id.ToString(),
            $"Phân công {account.UserName} vào {department.Name} — {assignment.JobTitle} từ {effectiveFrom:dd/MM/yyyy}");
        return assignment;
    }
}
