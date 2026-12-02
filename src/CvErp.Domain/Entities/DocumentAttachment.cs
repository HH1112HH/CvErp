using CvErp.Domain.Enums;

namespace CvErp.Domain.Entities;

/// <summary>
/// Bản scan/tệp đính kèm của chứng từ. <see cref="IsSignatureScan"/> = true
/// đánh dấu bản giấy đã ký tay — điều kiện để cảnh báo khi phê duyệt.
/// </summary>
public class DocumentAttachment
{
    public int Id { get; set; }
    public AttachmentDocumentType DocumentType { get; set; }
    public int DocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSize { get; set; }

    /// <summary>Tên tệp tương đối trong thư mục lưu trữ (không lưu đường dẫn tuyệt đối).</summary>
    public string StoragePath { get; set; } = string.Empty;

    public bool IsSignatureScan { get; set; }
    public string UploadedById { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
