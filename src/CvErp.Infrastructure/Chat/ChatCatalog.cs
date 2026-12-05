using CvErp.Domain.Constants;

namespace CvErp.Infrastructure.Chat;

public sealed record ChatViewInfo(string Name, string Description, IReadOnlyList<string> Roles);

/// <summary>
/// Danh sách trắng nguồn dữ liệu trợ lý được hỏi: chỉ 17 view báo cáo, mỗi view gắn vai trò được xem.
/// Bảng gốc (Items, InventoryTransactions, AspNetUsers...) không bao giờ nằm trong danh sách.
/// </summary>
public static class ChatCatalog
{
    private static readonly string[] Everyone =
    {
        AppRoles.Administrator, AppRoles.Manager, AppRoles.Warehouse, AppRoles.Production, AppRoles.Purchasing,
        AppRoles.Sales
    };

    private static string[] Roles(params string[] roles) =>
        new[] { AppRoles.Administrator, AppRoles.Manager }.Concat(roles).Distinct().ToArray();

    public static IReadOnlyList<ChatViewInfo> Views { get; } = new List<ChatViewInfo>
    {
        new("vw_InventoryOnHand", "Tồn kho hiện tại theo vật tư × kho, giá trị tồn, cờ dưới định mức (IsBelowMinStock)", Everyone),
        new("vw_StockMovement", "Nhập – xuất – tồn theo tháng, vật tư và kho", Roles(AppRoles.Warehouse, AppRoles.Purchasing)),
        new("vw_LotExpiry", "Tồn theo lô và hạn sử dụng, cờ quá hạn/sắp hết hạn", Roles(AppRoles.Warehouse, AppRoles.Production, AppRoles.Sales)),
        new("vw_InventoryAbcXyz", "Phân loại ABC-XYZ, tồn an toàn, điểm đặt hàng (ReorderPoint), EOQ, hàng đang đặt (OnOrderQuantity), lượng đề xuất đặt", Roles(AppRoles.Warehouse, AppRoles.Purchasing)),
        new("vw_PurchaseOrderStatus", "Tiến độ đơn mua hàng: NCC, số đặt/đã nhận/còn lại, % nhận, cờ quá hạn (IsOverdue)", Roles(AppRoles.Warehouse, AppRoles.Purchasing)),
        new("vw_StocktakeSummary", "Kiểm kê đã ghi sổ theo tháng × kho: số phiếu, dòng lệch, chênh lệch tăng/giảm (SL, giá trị), tỷ lệ khớp (AccuracyPct)", Roles(AppRoles.Warehouse)),
        new("vw_ProductionOrderProgress", "Tiến độ lệnh sản xuất, ngày đến hạn, cờ trễ hạn", Roles(AppRoles.Production, AppRoles.Warehouse)),
        new("vw_ProductionPerformance", "Hiệu quả lệnh sản xuất: hoàn thành, tỷ lệ lỗi, chi phí vật tư", Roles(AppRoles.Production)),
        new("vw_OutputMonthly", "Sản lượng tốt/lỗi theo tháng và sản phẩm, đơn giá thành", Roles(AppRoles.Production)),
        new("vw_QualityLotSpc", "SPC tỷ lệ lỗi từng lô, đường tâm, UCL/LCL, trạng thái (SpcStatus)", Roles(AppRoles.Production)),
        new("vw_MachineOeeMonthly", "OEE theo máy × tháng × ca: phút kế hoạch/chạy/dừng theo nguyên nhân, sản lượng, A/P/Q/OEE", Roles(AppRoles.Production)),
        new("vw_ForecastMonthly", "Dự báo sản lượng 6 tháng của lần chạy mới nhất và khoảng tin cậy", Roles(AppRoles.Production, AppRoles.Sales)),
        new("vw_SalesRevenue", "Doanh thu, thuế, số hóa đơn theo tháng và ký hiệu", Roles(AppRoles.Sales)),
        new("vw_SalesDemandMonthly", "Lượng bán, doanh thu theo tháng và mặt hàng", Roles(AppRoles.Sales, AppRoles.Production)),
        new("vw_MaterialCostVariance", "Chênh lệch chi phí vật tư định mức vs thực tế theo lệnh", Roles()),
        new("vw_ProductionCost", "Giá thành đầy đủ theo lệnh: vật tư, nhân công, khấu hao, chi phí chung", Roles()),
        new("vw_DocumentArchive", "Lưu trữ đối chiếu chứng từ, cờ có bản scan ký", Roles())
    };

    private static readonly HashSet<string> AllNames =
        new(Views.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);

    public static bool IsKnownView(string name) => AllNames.Contains(name);

    public static IReadOnlySet<string> AllowedViews(IEnumerable<string>? roles)
    {
        var roleSet = new HashSet<string>(roles ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return Views.Where(view => view.Roles.Any(roleSet.Contains))
            .Select(view => view.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
