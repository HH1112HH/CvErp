using System.ComponentModel.DataAnnotations;
using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Web.ViewModels.Common;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CvErp.Web.ViewModels.Inventory;

public class StocktakeListViewModel
{
    public int? WarehouseId { get; set; }
    public DocumentStatus? Status { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<SelectListItem> WarehouseOptions { get; set; } = new();
    public PagedResult<Stocktake> Stocktakes { get; set; } = PagedResult<Stocktake>.Empty();
    public Dictionary<int, StocktakeListStats> Stats { get; set; } = new();
}

public sealed record StocktakeListStats(int LineCount, int CountedCount, int DiffCount, decimal AbsoluteValue);

public class StocktakeCreateViewModel
{
    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn kho kiểm kê.")]
    [Display(Name = "Kho kiểm kê")]
    public int WarehouseId { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn ngày kiểm kê.")]
    [Display(Name = "Ngày kiểm kê (mốc chốt tồn)")]
    public DateOnly StocktakeDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [StringLength(500)]
    [Display(Name = "Ghi chú")]
    public string? Note { get; set; }

    public List<SelectListItem> WarehouseOptions { get; set; } = new();
}

public class StocktakeDetailsViewModel
{
    public Stocktake Stocktake { get; set; } = null!;
    public Dictionary<string, string> UserNames { get; set; } = new();
    public int CountedCount => Stocktake.Lines.Count(x => x.CountedQuantity is not null);
    public int DiffCount => Stocktake.Lines.Count(x => x.CountedQuantity is not null && x.Difference != 0);
    public decimal IncreaseQuantity => Stocktake.Lines.Where(x => x.Difference > 0).Sum(x => x.Difference);
    public decimal DecreaseQuantity => Stocktake.Lines.Where(x => x.Difference < 0).Sum(x => -x.Difference);
}

public class StocktakeCountFormModel
{
    public List<StocktakeCountLineModel> Counts { get; set; } = new();
}

public class StocktakeCountLineModel
{
    public int LineId { get; set; }
    public decimal? CountedQuantity { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}
