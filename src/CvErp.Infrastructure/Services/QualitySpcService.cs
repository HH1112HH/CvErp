using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Reporting;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Services;

/// <summary>
/// Đọc view <c>vw_QualityLotSpc</c> và nhóm theo sản phẩm cho trang SPC chất lượng 3.3.
/// Mọi phép tính giới hạn nằm trong view (cùng nguồn với Power BI và cảnh báo); service chỉ nhóm.
/// </summary>
public class QualitySpcService
{
    private readonly AppDbContext _db;

    public QualitySpcService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<QualitySpcOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-24);
        if (!await ViewExistsAsync(_db, cancellationToken))
        {
            return new QualitySpcOverview { ViewAvailable = false, From = from, To = today };
        }

        var rows = await _db.QualityLotSpcRows.AsNoTracking()
            .OrderBy(x => x.ProductCode)
            .ThenBy(x => x.LotSeq)
            .ToListAsync(cancellationToken);

        var products = rows
            .GroupBy(x => x.ItemId)
            .Select(BuildProduct)
            .OrderByDescending(x => x.AboveUclCount)
            .ThenBy(x => x.ProductCode, StringComparer.Ordinal)
            .ToList();

        var inspected = rows.Sum(x => x.InspectedQuantity);
        var defect = rows.Sum(x => x.DefectQuantity);
        return new QualitySpcOverview
        {
            ViewAvailable = true,
            From = from,
            To = today,
            LotCount = rows.Count,
            InspectedQuantity = inspected,
            DefectQuantity = defect,
            OverallDefectRatePct = inspected > 0 ? defect / inspected * 100 : 0,
            AboveUclCount = rows.Count(x => x.SpcStatus == QualitySpcStatus.AboveUcl),
            ProductsWithSignals = products.Count(x => x.AboveUclCount + x.BelowLclCount > 0),
            Products = products,
            Signals = rows
                .Where(x => x.SpcStatus is QualitySpcStatus.AboveUcl or QualitySpcStatus.BelowLcl)
                .OrderByDescending(x => x.OutputDate)
                .ThenByDescending(x => x.ProductionOrderId)
                .ToList()
        };
    }

    /// <summary>
    /// View do script báo cáo tạo (không do EF migration); thiếu view thì trang và lượt quét
    /// cảnh báo bỏ qua thay vì lỗi.
    /// </summary>
    internal static async Task<bool> ViewExistsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var exists = await db.Database.SqlQueryRaw<int>(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.vw_QualityLotSpc', N'V') IS NULL THEN 0 ELSE 1 END AS Value")
            .SingleAsync(cancellationToken);
        return exists == 1;
    }

    private static QualitySpcProduct BuildProduct(IGrouping<int, QualityLotSpcRow> group)
    {
        var points = group.OrderBy(x => x.LotSeq).ToList();
        var first = points[0];
        return new QualitySpcProduct
        {
            ItemId = group.Key,
            ProductCode = first.ProductCode,
            ProductName = first.ProductName,
            Unit = first.Unit,
            LotCount = first.LotCount,
            CenterLinePct = first.CenterLinePct,
            SigmaZ = first.SigmaZ,
            HasLimits = points.All(x => x.UclPct.HasValue),
            AboveUclCount = points.Count(x => x.SpcStatus == QualitySpcStatus.AboveUcl),
            BelowLclCount = points.Count(x => x.SpcStatus == QualitySpcStatus.BelowLcl),
            InspectedQuantity = points.Sum(x => x.InspectedQuantity),
            DefectQuantity = points.Sum(x => x.DefectQuantity),
            LastLot = points[^1],
            Points = points
        };
    }
}
