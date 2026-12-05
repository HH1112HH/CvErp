using System.Text;
using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Chat;

public sealed record ChatColumnInfo(string View, string Column, string Type);

/// <summary>
/// Dựng prompt hệ thống cho provider LLM (chưa dùng khi chạy offline): chỉ mô tả các view vai trò được xem,
/// kèm cột lấy từ metadata SQL Server, và luật bắt buộc (một câu SELECT T-SQL, TOP, không bịa cột).
/// Câu trả lời của LLM vẫn bị kiểm tra lại bởi <see cref="SqlSafetyValidator"/> — prompt không phải lớp bảo mật.
/// </summary>
public static class ChatPromptBuilder
{
    public static async Task<IReadOnlyList<ChatColumnInfo>> LoadColumnsAsync(AppDbContext db,
        IReadOnlySet<string> views, CancellationToken cancellationToken)
    {
        if (views.Count == 0)
        {
            return Array.Empty<ChatColumnInfo>();
        }

        var columns = await db.Database.SqlQueryRaw<ChatColumnInfo>("""
            SELECT v.name AS [View], c.name AS [Column], t.name AS [Type]
            FROM sys.views v
            JOIN sys.columns c ON c.object_id = v.object_id
            JOIN sys.types t ON t.user_type_id = c.user_type_id
            WHERE SCHEMA_NAME(v.schema_id) = N'dbo'
            """).ToListAsync(cancellationToken);
        return columns.Where(x => views.Contains(x.View)).ToList();
    }

    public static string BuildSystemPrompt(IReadOnlySet<string> views, IReadOnlyList<ChatColumnInfo> columns,
        int maxRows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Bạn chuyển câu hỏi tiếng Việt về dữ liệu ERP kho & sản xuất thành MỘT câu T-SQL SELECT cho SQL Server.");
        builder.AppendLine("Luật bắt buộc:");
        builder.AppendLine("- Chỉ đọc các view liệt kê dưới đây, viết dạng dbo.<tên view>; không đọc bảng hay view khác.");
        builder.AppendLine("- Đúng một câu SELECT (được dùng CTE, JOIN, GROUP BY); không INSERT/UPDATE/DELETE/EXEC/DDL, không biến, không hint.");
        builder.AppendLine($"- Giới hạn kết quả tối đa {maxRows} dòng bằng TOP khi có thể; đặt alias cột tiếng Việt dễ đọc.");
        builder.AppendLine("- Chỉ dùng cột có trong danh sách; nếu câu hỏi không trả lời được bằng các view này thì trả sql rỗng và giải thích.");
        builder.AppendLine("- Trả về JSON: {\"sql\": \"...\", \"explanation\": \"...\"}.");
        builder.AppendLine();
        builder.AppendLine("Các view được phép:");
        foreach (var view in ChatCatalog.Views.Where(x => views.Contains(x.Name)))
        {
            var viewColumns = columns.Where(x => string.Equals(x.View, view.Name, StringComparison.OrdinalIgnoreCase))
                .Select(x => $"{x.Column} {x.Type}");
            builder.AppendLine($"- dbo.{view.Name}: {view.Description}");
            builder.AppendLine($"  Cột: {string.Join(", ", viewColumns)}");
        }

        return builder.ToString();
    }
}
