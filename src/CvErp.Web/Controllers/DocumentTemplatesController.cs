using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using CvErp.Web.Helpers;
using CvErp.Web.ViewModels.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

/// <summary>Thư viện mẫu chứng từ: sửa JSON từng section, clone và đặt mặc định.</summary>
[Authorize(Roles = "Administrator")]
public class DocumentTemplatesController : BaseController
{
    private readonly DocumentTemplateService _templates;

    public DocumentTemplatesController(DocumentTemplateService templates)
    {
        _templates = templates;
    }

    public async Task<IActionResult> Index()
    {
        var templates = await _templates.GetAllAsync();
        ViewData["KindLabels"] = templates
            .Select(x => x.Kind)
            .Distinct()
            .ToDictionary(x => x, UiText.TemplateKindLabel);
        return View(templates);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var template = await _templates.GetByIdAsync(id);
        if (template is null)
        {
            return NotFound();
        }

        return View(ToEditModel(template));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, DocumentTemplateEditModel model)
    {
        var template = await _templates.GetByIdAsync(id);
        if (template is null)
        {
            return NotFound();
        }

        model.Id = template.Id;
        model.Code = template.Code;
        model.KindLabel = UiText.TemplateKindLabel(template.Kind);
        model.IsDefault = template.IsDefault;

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            await _templates.UpdateAsync(id, model.Name, model.CopiesCount, model.IsActive,
                model.HeaderConfig, model.PartyConfig, model.LegalBasisFields, model.TableColumns,
                model.TotalsConfig, model.SignatureBlocks, model.FooterConfig, CurrentUser);
            Success($"Đã cập nhật mẫu {template.Code}.");
            return RedirectToAction(nameof(Index));
        }
        catch (BusinessRuleException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Clone(int id)
    {
        var template = await _templates.GetByIdAsync(id);
        if (template is null)
        {
            return NotFound();
        }

        return View(new DocumentTemplateCloneModel
        {
            SourceId = template.Id,
            SourceCode = template.Code,
            SourceName = template.Name,
            NewCode = $"{template.Code}_COPY",
            NewName = $"{template.Name} (bản sao)"
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Clone(DocumentTemplateCloneModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var clone = await _templates.CloneAsync(model.SourceId, model.NewCode, model.NewName, CurrentUser);
            Success($"Đã tạo mẫu {clone.Code} từ {model.SourceCode}.");
            return RedirectToAction(nameof(Edit), new { id = clone.Id });
        }
        catch (BusinessRuleException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefault(int id)
    {
        try
        {
            await _templates.SetDefaultAsync(id, CurrentUser);
            Success("Đã đặt mẫu làm mặc định cho loại chứng từ.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToAction(nameof(Index));
    }

    private static DocumentTemplateEditModel ToEditModel(CvErp.Domain.Entities.DocumentTemplate template) => new()
    {
        Id = template.Id,
        Code = template.Code,
        KindLabel = UiText.TemplateKindLabel(template.Kind),
        Name = template.Name,
        CopiesCount = template.CopiesCount,
        IsActive = template.IsActive,
        IsDefault = template.IsDefault,
        HeaderConfig = template.HeaderConfig,
        PartyConfig = template.PartyConfig,
        LegalBasisFields = template.LegalBasisFields,
        TableColumns = template.TableColumns,
        TotalsConfig = template.TotalsConfig,
        SignatureBlocks = template.SignatureBlocks,
        FooterConfig = template.FooterConfig
    };
}
