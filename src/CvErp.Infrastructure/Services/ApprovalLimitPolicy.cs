using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>Kết quả đối chiếu một giá trị với hạn mức duyệt của các vai trò.</summary>
public sealed record ApprovalLimitCheck(bool HasConfiguredRole, bool IsAllowed, decimal EffectiveLimit);

/// <summary>
/// Hạn mức duyệt theo vai trò (bảng <c>ApprovalLimits</c>). Dùng chung cho lúc
/// phê duyệt (<see cref="WorkflowService"/>) và lúc ghi sổ (<see cref="InventoryService"/>)
/// khi giá trị được định giá lại theo giá vốn bình quân.
/// Quy ước: chưa cấu hình dòng nào → không chặn; <c>MaxAmount &lt;= 0</c> → không giới hạn;
/// vai trò chưa cấu hình → bị chặn; nhiều vai trò → lấy hạn mức lớn nhất.
/// </summary>
public class ApprovalLimitPolicy
{
    private readonly AppDbContext _db;

    public ApprovalLimitPolicy(AppDbContext db)
    {
        _db = db;
    }

    public async Task<ApprovalLimitCheck> CheckAsync(IEnumerable<string>? roles, decimal amount)
    {
        var limits = await _db.ApprovalLimits.AsNoTracking()
            .Where(x => x.IsActive)
            .ToListAsync();

        if (limits.Count == 0)
        {
            return new ApprovalLimitCheck(HasConfiguredRole: true, IsAllowed: true, EffectiveLimit: 0m);
        }

        var roleList = (roles ?? Array.Empty<string>()).ToList();
        var matched = limits
            .Where(limit => roleList.Any(role =>
                string.Equals(limit.RoleName, role, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (matched.Count == 0)
        {
            return new ApprovalLimitCheck(HasConfiguredRole: false, IsAllowed: false, EffectiveLimit: 0m);
        }

        if (matched.Any(x => x.MaxAmount <= 0))
        {
            return new ApprovalLimitCheck(HasConfiguredRole: true, IsAllowed: true, EffectiveLimit: 0m);
        }

        var effective = matched.Max(x => x.MaxAmount);
        return new ApprovalLimitCheck(HasConfiguredRole: true, IsAllowed: amount <= effective, EffectiveLimit: effective);
    }

    /// <summary>Chặn phê duyệt khi giá trị vượt hạn mức của vai trò người duyệt.</summary>
    public async Task EnsureWithinLimitAsync(IEnumerable<string>? roles, decimal amount, string reference)
    {
        var check = await CheckAsync(roles, amount);
        if (!check.HasConfiguredRole)
        {
            throw new BusinessRuleException(
                $"Không thể phê duyệt {reference}: vai trò hiện tại chưa được cấu hình hạn mức duyệt.");
        }

        if (!check.IsAllowed)
        {
            throw new BusinessRuleException(
                $"Không thể phê duyệt {reference}: giá trị {amount:N0} đ vượt hạn mức duyệt của vai trò hiện tại ({check.EffectiveLimit:N0} đ). Cần chuyển người có thẩm quyền cao hơn.");
        }
    }

    /// <summary>
    /// Kiểm tra lại lúc ghi sổ: nếu giá trị sau định giá lại vượt hạn mức của người
    /// đã duyệt thì chặn, yêu cầu lập lại chứng từ để người có thẩm quyền duyệt.
    /// </summary>
    public async Task EnsureApproverStillCoversAsync(string approverId, decimal amount, string reference)
    {
        var roles = await (
            from userRole in _db.UserRoles.AsNoTracking()
            join role in _db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userRole.UserId == approverId && role.Name != null
            select role.Name!).ToListAsync();

        var check = await CheckAsync(roles, amount);
        if (!check.IsAllowed)
        {
            var limitText = check.HasConfiguredRole ? $"{check.EffectiveLimit:N0} đ" : "chưa cấu hình";
            throw new BusinessRuleException(
                $"Không thể ghi sổ {reference}: giá trị sau định giá lại theo giá vốn bình quân là {amount:N0} đ, " +
                $"vượt hạn mức duyệt của người đã duyệt ({limitText}). Hãy hủy và lập lại chứng từ để trình người có thẩm quyền cao hơn.");
        }
    }
}
