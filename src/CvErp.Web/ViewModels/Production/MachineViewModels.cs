using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Domain.Manufacturing;
using CvErp.Web.ViewModels.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CvErp.Web.ViewModels.Production;

public class MachineListViewModel
{
    public string? Search { get; set; }
    public bool? Active { get; set; }
    public IReadOnlyList<MachineListRow> Machines { get; set; } = Array.Empty<MachineListRow>();
}

public sealed record MachineListRow(Machine Machine, int LogCount, DateOnly? LastLogDate, OeeTotals Last30Days);

public class MachineEditViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập mã máy.")]
    [StringLength(30)]
    [Display(Name = "Mã máy")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên máy.")]
    [StringLength(150)]
    [Display(Name = "Tên máy / tổ máy")]
    public string Name { get; set; } = string.Empty;

    [StringLength(100)]
    [Display(Name = "Khu vực / công đoạn")]
    public string Area { get; set; } = string.Empty;

    [Range(0.01, 100000, ErrorMessage = "Công suất định mức phải lớn hơn 0.")]
    [Display(Name = "Công suất định mức (kg/giờ)")]
    public decimal RatedOutputPerHour { get; set; }

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    [Display(Name = "Đang hoạt động")]
    public bool IsActive { get; set; } = true;

    public bool IsEdit => Id > 0;
}

public class MachineLogListViewModel
{
    public int? MachineId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public IEnumerable<SelectListItem> Machines { get; set; } = Array.Empty<SelectListItem>();
    public PagedResult<MachineShiftLog> Logs { get; set; } = PagedResult<MachineShiftLog>.Empty();
    public OeeTotals Total { get; set; } = OeeTotals.Empty;
    public bool CanCreate { get; set; }
    public bool CanDelete { get; set; }
}

public class MachineLogCreateViewModel
{
    public const int StopLineCount = 5;

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn máy.")]
    [Display(Name = "Máy")]
    public int MachineId { get; set; }

    [Display(Name = "Ngày")]
    public DateOnly LogDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(1, OeeMath.ShiftCount, ErrorMessage = "Ca phải từ 1 đến 3.")]
    [Display(Name = "Ca")]
    public int Shift { get; set; } = 1;

    [Range(1, OeeMath.ShiftMinutes, ErrorMessage = "Thời gian kế hoạch phải từ 1 đến 480 phút.")]
    [Display(Name = "Thời gian kế hoạch (phút)")]
    public int PlannedMinutes { get; set; } = OeeMath.DefaultPlannedMinutes;

    [Range(0, 10_000_000, ErrorMessage = "Sản lượng không hợp lệ.")]
    [Display(Name = "Sản lượng ca (kg, gồm phế phẩm)")]
    public decimal OutputQuantity { get; set; }

    [Range(0, 10_000_000, ErrorMessage = "Phế phẩm không hợp lệ.")]
    [Display(Name = "Phế phẩm (kg)")]
    public decimal DefectQuantity { get; set; }

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public List<MachineStopLineViewModel> Stops { get; set; } = new();

    public IEnumerable<SelectListItem> Machines { get; set; } = Array.Empty<SelectListItem>();

    /// <summary>Công suất định mức theo máy để form tính thử OEE ngay khi nhập.</summary>
    public IReadOnlyDictionary<int, decimal> MachineRates { get; set; } = new Dictionary<int, decimal>();

    public void EnsureStopLines()
    {
        while (Stops.Count < StopLineCount)
        {
            Stops.Add(new MachineStopLineViewModel());
        }
    }
}

public class MachineStopLineViewModel
{
    public MachineStopReason Reason { get; set; } = MachineStopReason.Breakdown;

    [Range(0, OeeMath.ShiftMinutes, ErrorMessage = "Số phút dừng không hợp lệ.")]
    public int? Minutes { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}
