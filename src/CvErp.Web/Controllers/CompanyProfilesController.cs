using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using CvErp.Web.ViewModels.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

/// <summary>Hồ sơ công ty có lịch sử hiệu lực; sửa = tạo phiên bản mới.</summary>
[Authorize(Roles = "Administrator")]
public class CompanyProfilesController : BaseController
{
    private readonly CompanyProfileService _profiles;

    public CompanyProfilesController(CompanyProfileService profiles)
    {
        _profiles = profiles;
    }

    public async Task<IActionResult> Index()
    {
        return View(new CompanyProfileListViewModel
        {
            Current = await _profiles.GetCurrentAsync(),
            Versions = await _profiles.GetHistoryAsync()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var current = await _profiles.GetCurrentAsync();
        var model = new CompanyProfileEditModel();
        if (current is not null)
        {
            model.Name = current.Name;
            model.ShortName = current.ShortName;
            model.TaxCode = current.TaxCode;
            model.Address = current.Address;
            model.Phone = current.Phone;
            model.Fax = current.Fax;
            model.Email = current.Email;
            model.Website = current.Website;
            model.BankName = current.BankName;
            model.BankAccount = current.BankAccount;
            model.RepresentativeName = current.RepresentativeName;
            model.RepresentativeTitle = current.RepresentativeTitle;
            model.LogoPath = current.LogoPath;
            model.EffectiveFrom = DateOnly.FromDateTime(DateTime.Today);
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CompanyProfileEditModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var profile = await _profiles.CreateVersionAsync(new CompanyProfileInput(
                model.Name, model.ShortName, model.TaxCode, model.Address, model.Phone, model.Fax,
                model.Email, model.Website, model.BankName, model.BankAccount, model.RepresentativeName,
                model.RepresentativeTitle, model.LogoPath, model.EffectiveFrom), CurrentUser);

            Success($"Đã tạo phiên bản hồ sơ công ty hiệu lực từ {profile.EffectiveFrom:dd/MM/yyyy}.");
            return RedirectToAction(nameof(Index));
        }
        catch (BusinessRuleException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
    }
}
