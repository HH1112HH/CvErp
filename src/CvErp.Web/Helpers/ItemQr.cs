using QRCoder;

namespace CvErp.Web.Helpers;

/// <summary>
/// QR nội bộ cho vật tư. Dùng chính mã vật tư làm định danh để nhãn in ra
/// luôn khớp với mã đang hiển thị trên chứng từ và sổ cái kho.
/// </summary>
public static class ItemQr
{
    public const string PayloadPrefix = "CVERP:ITEM:";

    public static string BuildPayload(string itemCode) => PayloadPrefix + itemCode.Trim().ToUpperInvariant();

    /// <summary>Chấp nhận cả QR có tiền tố CVERP:ITEM: lẫn mã vật tư gõ tay.</summary>
    public static string NormalizeScannedCode(string? rawCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return string.Empty;
        }

        var value = rawCode.Trim();
        if (value.StartsWith(PayloadPrefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[PayloadPrefix.Length..].Trim();
        }

        return value;
    }

    public static string BuildSvg(string itemCode, int pixelsPerModule = 4)
    {
        var generator = new QRCodeGenerator();
        var data = generator.CreateQrCode(BuildPayload(itemCode), QRCodeGenerator.ECCLevel.Q);
        return new SvgQRCode(data).GetGraphic(pixelsPerModule);
    }
}
