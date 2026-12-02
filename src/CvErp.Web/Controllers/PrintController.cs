using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

/// <summary>In chứng từ A4 theo mẫu cấu hình và bản giấy đã ký.</summary>
public class PrintController : BaseController
{
    private readonly DocumentPrintService _print;
    private readonly DocumentTemplateService _templates;

    public PrintController(DocumentPrintService print, DocumentTemplateService templates)
    {
        _print = print;
        _templates = templates;
    }

    public async Task<IActionResult> StockDocument(int id, string? template)
    {
        var model = await _print.BuildStockDocumentAsync(id, template, BaseUrl);
        return await PrintViewAsync(model);
    }

    public async Task<IActionResult> MaterialIssue(int id, string? template)
    {
        var model = await _print.BuildMaterialIssueAsync(id, template, BaseUrl);
        return await PrintViewAsync(model);
    }

    public async Task<IActionResult> ProductionOrder(int id, string? template)
    {
        var model = await _print.BuildProductionOrderAsync(id, template, BaseUrl);
        return await PrintViewAsync(model);
    }

    public async Task<IActionResult> Invoice(int id, string? template)
    {
        var model = await _print.BuildInvoiceAsync(id, template, BaseUrl);
        return await PrintViewAsync(model);
    }

    private async Task<IActionResult> PrintViewAsync(CvErp.Domain.Documents.DocumentPrintModel model)
    {
        ViewBag.Templates = await _templates.GetByKindAsync(model.Kind);
        return View("Document", model);
    }

    private string BaseUrl => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
}
