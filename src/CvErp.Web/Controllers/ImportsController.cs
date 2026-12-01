using CvErp.Domain.Constants;
using CvErp.Infrastructure.Data;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Imports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

[Authorize(Roles = "Administrator,Manager,Warehouse,Purchasing")]
public class ImportsController : BaseController
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly ExcelImportService _imports;
    private readonly AuditService _audit;
    private readonly AppDbContext _db;

    public ImportsController(ExcelImportService imports, AuditService audit, AppDbContext db)
    {
        _imports = imports;
        _audit = audit;
        _db = db;
    }

    public IActionResult Index()
    {
        return View(new ImportHomeViewModel
        {
            CanImportItems = IsAdmin || IsManager,
            CanImportReceipt = IsAdmin || User.IsInRole(AppRoles.Warehouse) || User.IsInRole(AppRoles.Purchasing)
        });
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public IActionResult Items() => View(new ItemImportViewModel());

    [Authorize(Roles = "Administrator,Manager")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Items(ItemImportViewModel model)
    {
        if (!ValidateExcelFile(model.File))
        {
            return View(model);
        }

        ItemImportResult result;
        try
        {
            await using var stream = model.File!.OpenReadStream();
            result = await _imports.ImportItemsAsync(stream, model.UpdateExisting);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ModelState.AddModelError(string.Empty, "Không đọc hoặc lưu được file Excel. Vui lòng kiểm tra file và thử lại.");
            return View(model);
        }

        if (result.HasErrors)
        {
            model.Errors = result.Errors.ToList();
            return View(model);
        }

        await _audit.LogAsync(CurrentUser, "IMPORT", "Item", null,
            $"Nhập Excel vật tư: tạo mới {result.Created}, cập nhật {result.Updated}");

        Success($"Đã nhập Excel vật tư: tạo mới {result.Created}, cập nhật {result.Updated}.");
        return RedirectToAction("Index", "Items");
    }

    [Authorize(Roles = "Administrator,Manager")]
    [HttpGet]
    public IActionResult TemplateItems()
        => File(_imports.BuildItemTemplate(), ExcelContentType, "mau-nhap-danh-muc-vat-tu.xlsx");

    [Authorize(Roles = "Administrator,Warehouse,Purchasing")]
    [HttpGet]
    public async Task<IActionResult> Receipt()
    {
        var model = new ReceiptImportViewModel();
        await FillReceiptOptionsAsync(model);
        return View(model);
    }

    [Authorize(Roles = "Administrator,Warehouse,Purchasing")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Receipt(ReceiptImportViewModel model)
    {
        if (!ValidateExcelFile(model.File))
        {
            await FillReceiptOptionsAsync(model);
            return View(model);
        }

        ReceiptImportResult result;
        try
        {
            await using var stream = model.File!.OpenReadStream();
            result = await _imports.ImportReceiptAsync(stream,
                new ReceiptImportRequest(model.DocumentDate, model.WarehouseId, model.SupplierId, model.Note),
                CurrentUser);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ModelState.AddModelError(string.Empty, "Không đọc hoặc lưu được file Excel. Vui lòng kiểm tra file và thử lại.");
            await FillReceiptOptionsAsync(model);
            return View(model);
        }

        if (result.HasErrors)
        {
            model.Errors = result.Errors.ToList();
            await FillReceiptOptionsAsync(model);
            return View(model);
        }

        await _audit.LogAsync(CurrentUser, "IMPORT", "StockDocument", result.DocumentId.ToString(),
            $"Nhập Excel phiếu nhập {result.DocumentNo} gồm {result.LineCount} dòng");

        Success($"Đã tạo phiếu nhập {result.DocumentNo} từ Excel với {result.LineCount} dòng, trạng thái Nháp.");
        return RedirectToAction("Details", "StockDocuments", new { id = result.DocumentId });
    }

    [Authorize(Roles = "Administrator,Warehouse,Purchasing")]
    [HttpGet]
    public IActionResult TemplateReceipt()
        => File(_imports.BuildReceiptTemplate(), ExcelContentType, "mau-nhap-phieu-nhap-kho.xlsx");

    private bool ValidateExcelFile(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            ModelState.AddModelError("File", "Vui lòng chọn file Excel.");
            return false;
        }

        if (file.Length > MaxFileBytes)
        {
            ModelState.AddModelError("File", "File Excel tối đa 5 MB.");
            return false;
        }

        if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("File", "Chỉ hỗ trợ file .xlsx. Hãy lưu lại file Excel dưới định dạng .xlsx.");
            return false;
        }

        return true;
    }

    private async Task FillReceiptOptionsAsync(ReceiptImportViewModel model)
    {
        model.WarehouseOptions = await ErpLookups.WarehouseOptionsAsync(_db, true, model.WarehouseId);
        model.SupplierOptions = await ErpLookups.SupplierOptionsAsync(_db, true, model.SupplierId);
    }
}
