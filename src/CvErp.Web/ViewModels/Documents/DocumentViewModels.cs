using CvErp.Domain.Entities;
using CvErp.Domain.Enums;
using CvErp.Infrastructure.Services;

namespace CvErp.Web.ViewModels.Documents;

public class AttachmentPanelViewModel
{
    public AttachmentDocumentType DocumentType { get; set; }
    public int DocumentId { get; set; }
    public List<DocumentAttachment> Attachments { get; set; } = new();
    public bool IsAdmin { get; set; }
}

public class ArchiveListViewModel
{
    public string? Type { get; set; }
    public int? Year { get; set; }
    public int? Status { get; set; }
    public string? Scan { get; set; }
    public string? Search { get; set; }
    public List<int> Years { get; set; } = new();
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalCount { get; set; }
    public int ScannedCount { get; set; }
    public decimal TotalAmount { get; set; }
    public List<ArchiveRow> Rows { get; set; } = new();

    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}
