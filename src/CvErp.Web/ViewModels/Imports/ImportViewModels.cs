using System.ComponentModel.DataAnnotations;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CvErp.Web.ViewModels.Imports;

public sealed class ImportHomeViewModel
{
    public bool CanImportItems { get; init; }
    public bool CanImportReceipt { get; init; }
}

public sealed class ItemImportViewModel
{
    [Required(ErrorMessage = "Vui lòng chọn file Excel.")]
    [Display(Name = "File Excel (.xlsx)")]
    public IFormFile? File { get; set; }

    [Display(Name = "Cập nhật nếu mã vật tư đã tồn tại")]
    public bool UpdateExisting { get; set; }

    public List<ImportRowError> Errors { get; set; } = new();
}

public sealed class ReceiptImportViewModel
{
    [Required(ErrorMessage = "Vui lòng chọn file Excel.")]
    [Display(Name = "File Excel (.xlsx)")]
    public IFormFile? File { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày chứng từ.")]
    [Display(Name = "Ngày chứng từ")]
    public DateOnly DocumentDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn kho nhập.")]
    [Display(Name = "Kho nhập")]
    public int WarehouseId { get; set; }

    [Display(Name = "Nhà cung cấp")]
    public int? SupplierId { get; set; }

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public List<SelectListItem> WarehouseOptions { get; set; } = new();
    public List<SelectListItem> SupplierOptions { get; set; } = new();
    public List<ImportRowError> Errors { get; set; } = new();
}
