namespace CvErp.Infrastructure.Chat;

/// <summary>
/// Cấu hình trợ lý hỏi dữ liệu 3.5 (mục <c>Chatbot</c> trong appsettings). Khung không chứa API key:
/// provider LLM thật cắm vào qua <see cref="IChatSqlGenerator"/> và đọc key từ biến môi trường/user-secrets.
/// </summary>
public sealed class ChatOptions
{
    public const string SectionName = "Chatbot";
    public const string TemplateProvider = "Template";
    public const string NoneProvider = "None";

    /// <summary><c>Template</c> (mặc định, bộ câu hỏi mẫu offline), <c>None</c> (tắt) hoặc tên provider LLM khi đã cài.</summary>
    public string Provider { get; set; } = TemplateProvider;

    public int MaxRows { get; set; } = 200;
    public int CommandTimeoutSeconds { get; set; } = 10;
    public int MaxQuestionLength { get; set; } = 500;

    /// <summary>Số ký tự tối đa mỗi ô kết quả; dài hơn bị cắt (chống đọc chuỗi khổng lồ vào bộ nhớ).</summary>
    public int MaxCellLength { get; set; } = 1000;

    /// <summary>Số truy vấn trợ lý chạy đồng thời trên toàn ứng dụng (giới hạn tải SQL, bổ sung rate limit theo người).</summary>
    public int MaxConcurrentQueries { get; set; } = 4;

    /// <summary>Số truy vấn trợ lý chạy đồng thời tối đa của MỘT người dùng (để một người không chiếm hết slot).</summary>
    public int MaxConcurrentQueriesPerUser { get; set; } = 2;

    /// <summary>
    /// Chuỗi kết nối riêng cho login chỉ đọc (xem database/chat/01_readonly_login.sql). Bỏ trống thì bộ câu hỏi
    /// mẫu offline dùng kết nối chính (SQL viết sẵn, vẫn qua kiểm tra + rollback); provider LLM thì BẮT BUỘC có.
    /// </summary>
    public string? ReadOnlyConnectionString { get; set; }
}
