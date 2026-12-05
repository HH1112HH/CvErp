namespace CvErp.Web.Hosting;

/// <summary>Chính sách giới hạn lượt hỏi trợ lý dữ liệu (3.5): mỗi người dùng tối đa N câu/phút.</summary>
public static class ChatRateLimit
{
    public const string PolicyName = "chat";
    public const int PermitsPerMinute = 20;
}
