using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

/// <summary>Lưu trữ đối chiếu chứng từ theo loại/năm/trạng thái/bản scan.</summary>
public class ArchiveController : BaseController
{
    private readonly ArchiveService _archive;

    public ArchiveController(ArchiveService archive)
    {
        _archive = archive;
    }

    public async Task<IActionResult> Index(string? type, int? year, int? status, string? scan, string? search,
        int page = 1)
    {
        var filter = new ArchiveFilter
        {
            Type = type,
            Year = year,
            Status = status,
            Search = search,
            HasSignatureScan = scan switch
            {
                "yes" => true,
                "no" => false,
                _ => null
            }
        };

        var result = await _archive.QueryAsync(filter, page, 20);
        return View(new ArchiveListViewModel
        {
            Type = type,
            Year = year,
            Status = status,
            Scan = scan,
            Search = search,
            Years = await _archive.GetYearsAsync(),
            Page = Math.Max(1, page),
            TotalCount = result.TotalCount,
            ScannedCount = result.ScannedCount,
            TotalAmount = result.TotalAmount,
            Rows = result.Rows
        });
    }

    public async Task<IActionResult> Export(string? type, int? year, int? status, string? scan, string? search)
    {
        var rows = await _archive.ExportAsync(new ArchiveFilter
        {
            Type = type,
            Year = year,
            Status = status,
            Search = search,
            HasSignatureScan = scan switch
            {
                "yes" => true,
                "no" => false,
                _ => null
            }
        });

        return Csv.Export($"luu-tru-chung-tu-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            new[]
            {
                "Loại chứng từ", "Số chứng từ", "Ngày", "Kho", "Đối tượng", "Trạng thái",
                "Giá trị", "Số tệp", "Bản scan ký", "Ngày tạo"
            },
            rows.Select(x => (IReadOnlyList<object?>)new object?[]
            {
                x.KindLabel, x.DocumentNo, x.DocumentDate, x.WarehouseName ?? "", x.PartnerName ?? "",
                x.StatusLabel, x.TotalAmount, x.AttachmentCount, x.HasSignatureScan, x.CreatedAt
            }));
    }

    public IActionResult StatusOptions() => Ok(Enum.GetValues<DocumentStatus>());
}
