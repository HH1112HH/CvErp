using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CvErp.Infrastructure.Services;

/// <summary>Kết quả phê duyệt: cảnh báo nếu chưa có bản scan bản giấy đã ký.</summary>
public sealed record ApprovalResult(bool HasSignatureScan)
{
    public bool MissingSignatureScan => !HasSignatureScan;
}

/// <summary>
/// Điều khiển luồng duyệt chứng từ: Nháp → Chờ duyệt → Đã duyệt → Ghi sổ.
/// Quy tắc (D029, D043):
/// - Người phê duyệt phải khác người trình duyệt và người tạo (maker ≠ checker).
/// - Phê duyệt theo hạn mức giá trị của vai trò (bảng <c>ApprovalLimits</c>); chứng từ xuất,
///   điều chuyển, cấp phát được định giá lại theo giá vốn bình quân trước khi so hạn mức.
/// - Submit/Approve chạy trong transaction; xử lý trùng được chặn bằng RowVersion.
/// </summary>
public class WorkflowService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly InventoryCostingService _costing;
    private readonly ApprovalLimitPolicy _limits;
    private readonly PurchaseReceiptPolicy _purchaseReceipts;

    public WorkflowService(AppDbContext db, AuditService audit, InventoryCostingService costing,
        ApprovalLimitPolicy limits, PurchaseReceiptPolicy purchaseReceipts)
    {
        _db = db;
        _audit = audit;
        _costing = costing;
        _limits = limits;
        _purchaseReceipts = purchaseReceipts;
    }

    public async Task SubmitStockDocumentAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var document = await _db.StockDocuments.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy chứng từ kho.");

        if (document.Status != DocumentStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ chứng từ nháp mới được trình duyệt.");
        }

        // Chặn sớm khi còn Nháp để người lập sửa được ngày; ghi sổ sẽ kiểm tra lại.
        PostingPeriodPolicy.EnsurePostable(document.DocumentDate, $"chứng từ {document.DocumentNo}");

        document.Status = DocumentStatus.Submitted;
        document.SubmittedById = user.UserId;
        document.SubmittedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "SUBMIT", nameof(StockDocument), document.Id.ToString(),
            $"Trình duyệt chứng từ {document.DocumentNo}");
    }

    public async Task<ApprovalResult> ApproveStockDocumentAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var document = await _db.StockDocuments
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy chứng từ kho.");

        if (document.Status != DocumentStatus.Submitted)
        {
            throw new BusinessRuleException("Chỉ chứng từ đang chờ duyệt mới được phê duyệt.");
        }

        EnsureDifferentApprover(document.CreatedById, document.SubmittedById, user, $"chứng từ {document.DocumentNo}");

        if (document.Type != StockDocumentType.Receipt)
        {
            // Phiếu nhập giữ đơn giá mua; phiếu xuất/điều chuyển duyệt trên giá trị server định giá.
            var unitCosts = await _costing.GetIssueUnitCostsAsync(document.WarehouseId,
                document.Lines.Select(x => (x.ItemId, x.Item?.StandardCost ?? 0m)));
            foreach (var line in document.Lines)
            {
                line.UnitCost = unitCosts[line.ItemId];
                line.Amount = decimal.Round(line.Quantity * line.UnitCost, 4);
            }

            document.TotalAmount = document.Lines.Sum(x => x.Amount);
        }
        else
        {
            // Phiếu nhập từ đơn mua: khớp kho/NCC/vật tư/đơn giá và không vượt phần còn lại (D055).
            await _purchaseReceipts.EnsureReceiptMatchesOrderAsync(document);
        }

        await _limits.EnsureWithinLimitAsync(user.Roles, document.TotalAmount, $"chứng từ {document.DocumentNo}");

        var hasSignatureScan = await HasSignatureScanAsync(AttachmentDocumentType.StockDocument, id);

        document.Status = DocumentStatus.Approved;
        document.ApprovedById = user.UserId;
        document.ApprovedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "APPROVE", nameof(StockDocument), document.Id.ToString(),
            $"Phê duyệt chứng từ {document.DocumentNo}{ApprovalSuffix(hasSignatureScan)}");
        return new ApprovalResult(hasSignatureScan);
    }

    public async Task CancelStockDocumentAsync(int id, string? reason, UserContext user)
    {
        var document = await _db.StockDocuments.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy chứng từ kho.");

        if (document.Status == DocumentStatus.Posted)
        {
            throw new BusinessRuleException("Chứng từ đã ghi sổ, không thể hủy.");
        }

        if (document.Status == DocumentStatus.Cancelled)
        {
            throw new BusinessRuleException("Chứng từ đã được hủy trước đó.");
        }

        document.Status = DocumentStatus.Cancelled;
        document.CancelledById = user.UserId;
        document.CancelledAt = DateTime.UtcNow;
        document.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();

        await SaveAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(StockDocument), document.Id.ToString(),
            $"Hủy chứng từ {document.DocumentNo}: {document.CancelReason}");
    }

    public async Task SubmitMaterialIssueAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var issue = await _db.MaterialIssues.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu cấp phát.");

        if (issue.Status != DocumentStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ phiếu nháp mới được trình duyệt.");
        }

        PostingPeriodPolicy.EnsurePostable(issue.IssueDate, $"phiếu cấp phát {issue.IssueNo}");

        issue.Status = DocumentStatus.Submitted;
        issue.SubmittedById = user.UserId;
        issue.SubmittedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "SUBMIT", nameof(MaterialIssue), issue.Id.ToString(),
            $"Trình duyệt phiếu cấp phát {issue.IssueNo}");
    }

    public async Task<ApprovalResult> ApproveMaterialIssueAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var issue = await _db.MaterialIssues
            .Include(x => x.Lines).ThenInclude(x => x.Item)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu cấp phát.");

        if (issue.Status != DocumentStatus.Submitted)
        {
            throw new BusinessRuleException("Chỉ phiếu đang chờ duyệt mới được phê duyệt.");
        }

        EnsureDifferentApprover(issue.CreatedById, issue.SubmittedById, user, $"phiếu cấp phát {issue.IssueNo}");

        var unitCosts = await _costing.GetIssueUnitCostsAsync(issue.WarehouseId,
            issue.Lines.Select(x => (x.ItemId, x.Item?.StandardCost ?? 0m)));
        foreach (var line in issue.Lines)
        {
            line.UnitCost = unitCosts[line.ItemId];
            line.Amount = decimal.Round(line.Quantity * line.UnitCost, 4);
        }

        issue.TotalAmount = issue.Lines.Sum(x => x.Amount);
        await _limits.EnsureWithinLimitAsync(user.Roles, issue.TotalAmount, $"phiếu cấp phát {issue.IssueNo}");

        var hasSignatureScan = await HasSignatureScanAsync(AttachmentDocumentType.MaterialIssue, id);

        issue.Status = DocumentStatus.Approved;
        issue.ApprovedById = user.UserId;
        issue.ApprovedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "APPROVE", nameof(MaterialIssue), issue.Id.ToString(),
            $"Phê duyệt phiếu cấp phát {issue.IssueNo}{ApprovalSuffix(hasSignatureScan)}");
        return new ApprovalResult(hasSignatureScan);
    }

    public async Task CancelMaterialIssueAsync(int id, string? reason, UserContext user)
    {
        var issue = await _db.MaterialIssues.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy phiếu cấp phát.");

        if (issue.Status == DocumentStatus.Posted)
        {
            throw new BusinessRuleException("Phiếu cấp phát đã ghi sổ, không thể hủy.");
        }

        if (issue.Status == DocumentStatus.Cancelled)
        {
            throw new BusinessRuleException("Phiếu cấp phát đã được hủy trước đó.");
        }

        issue.Status = DocumentStatus.Cancelled;
        issue.CancelledById = user.UserId;
        issue.CancelledAt = DateTime.UtcNow;
        issue.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();

        await SaveAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(MaterialIssue), issue.Id.ToString(),
            $"Hủy phiếu cấp phát {issue.IssueNo}: {issue.CancelReason}");
    }

    public async Task SubmitProductionOrderAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        if (order.Status != ProductionOrderStatus.Draft)
        {
            throw new BusinessRuleException("Chỉ lệnh sản xuất nháp mới được trình duyệt.");
        }

        order.Status = ProductionOrderStatus.Submitted;
        order.SubmittedById = user.UserId;
        order.SubmittedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "SUBMIT", nameof(ProductionOrder), order.Id.ToString(),
            $"Trình duyệt lệnh sản xuất {order.OrderNo}");
    }

    public async Task<ApprovalResult> ApproveProductionOrderAsync(int id, UserContext user)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        if (order.Status != ProductionOrderStatus.Submitted)
        {
            throw new BusinessRuleException("Chỉ lệnh đang chờ duyệt mới được phê duyệt.");
        }

        EnsureDifferentApprover(order.CreatedById, order.SubmittedById, user, $"lệnh sản xuất {order.OrderNo}");
        await _limits.EnsureWithinLimitAsync(user.Roles, order.StandardMaterialCost, $"lệnh sản xuất {order.OrderNo}");

        var hasSignatureScan = await HasSignatureScanAsync(AttachmentDocumentType.ProductionOrder, id);

        order.Status = ProductionOrderStatus.Approved;
        order.ApprovedById = user.UserId;
        order.ApprovedAt = DateTime.UtcNow;

        await CommitWorkflowAsync(transaction, user, "APPROVE", nameof(ProductionOrder), order.Id.ToString(),
            $"Phê duyệt lệnh sản xuất {order.OrderNo}{ApprovalSuffix(hasSignatureScan)}");
        return new ApprovalResult(hasSignatureScan);
    }

    public async Task CancelProductionOrderAsync(int id, string? reason, UserContext user)
    {
        var order = await _db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new BusinessRuleException("Không tìm thấy lệnh sản xuất.");

        if (order.Status is ProductionOrderStatus.InProgress or ProductionOrderStatus.Completed)
        {
            throw new BusinessRuleException("Lệnh đang sản xuất hoặc đã hoàn thành, không thể hủy.");
        }

        if (order.Status == ProductionOrderStatus.Cancelled)
        {
            throw new BusinessRuleException("Lệnh sản xuất đã được hủy trước đó.");
        }

        order.Status = ProductionOrderStatus.Cancelled;
        order.CancelledById = user.UserId;
        order.CancelledAt = DateTime.UtcNow;
        order.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Không có lý do" : reason.Trim();

        await SaveAsync();
        await _audit.LogAsync(user, "CANCEL", nameof(ProductionOrder), order.Id.ToString(),
            $"Hủy lệnh sản xuất {order.OrderNo}: {order.CancelReason}");
    }

    /// <summary>Ghi thay đổi + audit log trong transaction; chặn xử lý trùng bằng RowVersion.</summary>
    private async Task CommitWorkflowAsync(IDbContextTransaction transaction, UserContext user,
        string action, string entityName, string entityId, string description)
    {
        try
        {
            await _audit.LogAsync(user, action, entityName, entityId, description);
            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Chứng từ vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
    }

    /// <summary>
    /// Quy tắc maker ≠ checker: người phê duyệt không được là người trình duyệt,
    /// cũng không được là người tạo chứng từ (kể cả khi người khác bấm trình).
    /// </summary>
    internal static void EnsureDifferentApprover(string? createdById, string? submittedById,
        UserContext approver, string reference)
    {
        if (SameUser(submittedById, approver.UserId))
        {
            throw new BusinessRuleException(
                $"Không thể phê duyệt {reference}: người phê duyệt phải khác người trình duyệt (tách bạch người tạo và người duyệt).");
        }

        if (SameUser(createdById, approver.UserId))
        {
            throw new BusinessRuleException(
                $"Không thể phê duyệt {reference}: người phê duyệt phải khác người tạo chứng từ.");
        }
    }

    private static bool SameUser(string? userId, string approverId) =>
        !string.IsNullOrEmpty(userId) && string.Equals(userId, approverId, StringComparison.OrdinalIgnoreCase);

    private Task<bool> HasSignatureScanAsync(AttachmentDocumentType documentType, int documentId) =>
        _db.DocumentAttachments.AsNoTracking()
            .AnyAsync(x => x.DocumentType == documentType && x.DocumentId == documentId && x.IsSignatureScan);

    private static string ApprovalSuffix(bool hasSignatureScan) =>
        hasSignatureScan ? " · đã có bản scan ký" : " · chưa có bản scan ký";

    private async Task SaveAsync()
    {
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException("Chứng từ vừa được người khác xử lý. Vui lòng tải lại trang.");
        }
    }
}
