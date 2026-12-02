using CvErp.Domain.Enums;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CvErp.Web.Controllers;

/// <summary>Đính kèm bản scan/tệp chứng từ và tải xuống có xác thực.</summary>
public class AttachmentsController : BaseController
{
    private readonly AttachmentService _attachments;

    public AttachmentsController(AttachmentService attachments)
    {
        _attachments = attachments;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Upload(AttachmentDocumentType documentType, int documentId, IFormFile? file,
        bool isSignatureScan)
    {
        if (file is null || file.Length == 0)
        {
            Error("Vui lòng chọn tệp cần đính kèm.");
            return RedirectToDocument(documentType, documentId);
        }

        try
        {
            await using var stream = file.OpenReadStream();
            await _attachments.SaveAsync(documentType, documentId,
                new AttachmentUpload(file.FileName, file.ContentType, file.Length, stream),
                isSignatureScan, CurrentUser);
            Success(isSignatureScan
                ? "Đã tải bản scan chứng từ đã ký."
                : "Đã tải tệp đính kèm.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToDocument(documentType, documentId);
    }

    [Authorize]
    public async Task<IActionResult> Download(int id)
    {
        try
        {
            var file = await _attachments.OpenAsync(id);
            return PhysicalFile(file.FullPath, file.ContentType, file.FileName);
        }
        catch (BusinessRuleException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, AttachmentDocumentType documentType, int documentId)
    {
        try
        {
            if (!IsAdmin)
            {
                Error("Chỉ quản trị viên mới được xóa tệp đính kèm.");
                return RedirectToDocument(documentType, documentId);
            }

            await _attachments.DeleteAsync(id, CurrentUser);
            Success("Đã xóa tệp đính kèm.");
        }
        catch (BusinessRuleException exception)
        {
            Error(exception.Message);
        }

        return RedirectToDocument(documentType, documentId);
    }

    private IActionResult RedirectToDocument(AttachmentDocumentType type, int documentId) => type switch
    {
        AttachmentDocumentType.StockDocument => RedirectToAction("Details", "StockDocuments", new { id = documentId }),
        AttachmentDocumentType.MaterialIssue => RedirectToAction("Details", "MaterialIssues", new { id = documentId }),
        AttachmentDocumentType.ProductionOrder => RedirectToAction("Details", "ProductionOrders", new { id = documentId }),
        AttachmentDocumentType.SalesOrder => RedirectToAction("Details", "SalesOrders", new { id = documentId }),
        AttachmentDocumentType.Invoice => RedirectToAction("Details", "Invoices", new { id = documentId }),
        _ => RedirectToAction("Index", "Home")
    };
}
