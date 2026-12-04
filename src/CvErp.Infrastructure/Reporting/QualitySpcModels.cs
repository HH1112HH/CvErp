namespace CvErp.Infrastructure.Reporting;

/// <summary>
/// Một lô của view <c>vw_QualityLotSpc</c> (3.3): mỗi lệnh sản xuất hoàn thành là một lô,
/// cỡ mẫu n = sản lượng tốt + lỗi. Giới hạn kiểm soát theo Laney p′ tính riêng từng sản phẩm
/// trong cửa sổ 24 tháng; view là nguồn duy nhất cho trang web, CSV, cảnh báo và Power BI.
/// </summary>
public sealed class QualityLotSpcRow
{
    public int ProductionOrderId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public string? LotNumber { get; set; }
    public int ItemId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public DateOnly OutputDate { get; set; }
    public decimal GoodQuantity { get; set; }
    public decimal DefectQuantity { get; set; }
    public decimal InspectedQuantity { get; set; }
    public decimal DefectRatePct { get; set; }

    /// <summary>Thứ tự lô trong sản phẩm (theo ngày hoàn thành, rồi Id lệnh).</summary>
    public int LotSeq { get; set; }

    public int LotCount { get; set; }
    public decimal CenterLinePct { get; set; }

    /// <summary>Hệ số phân tán Laney: độ lệch chuẩn của z-score ước lượng từ moving range.</summary>
    public decimal? SigmaZ { get; set; }

    public decimal? ZScore { get; set; }
    public decimal? UclPct { get; set; }
    public decimal? LclPct { get; set; }
    public string SpcStatus { get; set; } = QualitySpcStatus.InControl;
}

/// <summary>Trạng thái lô do view trả về; giữ cùng chuỗi với SQL.</summary>
public static class QualitySpcStatus
{
    /// <summary>Số lô tối thiểu để ước lượng giới hạn kiểm soát (Phase I, 20–25 nhóm con).</summary>
    public const int MinLotsForLimits = 20;

    public const string AboveUcl = "Vượt UCL";
    public const string BelowLcl = "Dưới LCL";
    public const string InControl = "Trong kiểm soát";
    public const string NotEnoughLots = "Chưa đủ lô";
}

public sealed class QualitySpcProduct
{
    public int ItemId { get; init; }
    public string ProductCode { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public int LotCount { get; init; }
    public decimal CenterLinePct { get; init; }
    public decimal? SigmaZ { get; init; }
    public bool HasLimits { get; init; }
    public int AboveUclCount { get; init; }
    public int BelowLclCount { get; init; }
    public decimal InspectedQuantity { get; init; }
    public decimal DefectQuantity { get; init; }
    public QualityLotSpcRow? LastLot { get; init; }
    public List<QualityLotSpcRow> Points { get; init; } = new();
}

public sealed class QualitySpcOverview
{
    public bool ViewAvailable { get; init; }
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public int LotCount { get; init; }
    public decimal InspectedQuantity { get; init; }
    public decimal DefectQuantity { get; init; }
    public decimal OverallDefectRatePct { get; init; }
    public int AboveUclCount { get; init; }
    public int ProductsWithSignals { get; init; }
    public List<QualitySpcProduct> Products { get; init; } = new();

    /// <summary>Các lô ngoài giới hạn (vượt UCL hoặc dưới LCL), mới nhất trước.</summary>
    public List<QualityLotSpcRow> Signals { get; init; } = new();
}
