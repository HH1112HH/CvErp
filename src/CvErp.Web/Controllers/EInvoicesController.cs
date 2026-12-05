using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.EInvoice;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Common;
using CvErp.Web.ViewModels.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Web.Controllers;

/// <summary>Theo dõi trạng thái gửi hóa đơn điện tử (4.2): hàng đợi, lỗi, mã CQT; chạy gửi ngay; xuất CSV.</summary>
public class EInvoicesController : BaseController
{
    private readonly AppDbContext _db;
    private readonly EInvoiceService _einvoice;

    public EInvoicesController(AppDbContext db, EInvoiceService einvoice)
    {
        _db = db;
        _einvoice = einvoice;
    }

    public async Task<IActionResult> Index(EInvoiceStatus? status, int page = 1)
    {
        var counts = await _db.Invoices.AsNoTracking()
            .Where(x => x.EInvoiceStatus != EInvoiceStatus.NotApplicable)
            .GroupBy(x => x.EInvoiceStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count);

        return View(new EInvoiceTrackingViewModel
        {
            Status = status,
            ProviderName = _einvoice.ProviderName,
            IsEnabled = _einvoice.IsEnabled,
            Counts = counts,
            Invoices = await Filter(status)
                .OrderBy(x => x.EInvoiceStatus == EInvoiceStatus.Accepted)
                .ThenByDescending(x => x.Id)
                .ToPagedResultAsync(page, 20)
        });
    }

    /// <summary>Chạy ngay một lượt gửi các hóa đơn đến hạn (thay vì chờ job nền).</summary>
    [Authorize(Roles = "Administrator,Manager,Sales")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Dispatch()
    {
        try
        {
            var result = await _einvoice.DispatchDueAsync(HttpContext.RequestAborted);
            Success(result.Processed == 0
                ? "Không có hóa đơn đến hạn gửi."
                : $"Đã xử lý {result.Processed} hóa đơn: {result.Accepted} được cấp mã, {result.Rejected} bị từ chối, " +
                  $"{result.Retrying} chờ gửi lại, {result.Failed} gửi lỗi.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Export(EInvoiceStatus? status)
    {
        var rows = await Filter(status).OrderByDescending(x => x.Id).Take(5000).ToListAsync();
        return Csv.Export($"hddt-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[]
            {
                "Số hóa đơn", "Ngày", "Loại", "Hóa đơn gốc", "Bên mua", "Tổng thanh toán", "Trạng thái HĐĐT", "Mã CQT",
                "Số lần gửi", "Gửi lại lúc", "Lỗi gần nhất", "Mã giao dịch"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.InvoiceNo, x.InvoiceDate, UiText.InvoiceKindLabel(x.Kind, x.AdjustmentDirection), x.RelatedInvoice?.InvoiceNo ?? "",
                x.BuyerName, x.TotalAmount, UiText.EInvoiceStatusLabel(x.EInvoiceStatus), x.TaxAuthorityCode ?? "",
                x.SendAttempts, x.NextAttemptAt, x.LastError ?? "", x.TransactionId?.ToString() ?? ""
            }));
    }

    private IQueryable<Domain.Entities.Invoice> Filter(EInvoiceStatus? status)
    {
        var query = _db.Invoices.AsNoTracking()
            .Include(x => x.RelatedInvoice)
            .Where(x => x.EInvoiceStatus != EInvoiceStatus.NotApplicable);
        return status is null ? query : query.Where(x => x.EInvoiceStatus == status);
    }
}
