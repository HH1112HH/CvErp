using System.Globalization;
using System.Text;

namespace CvErp.Infrastructure.Chat;

public enum ChatGenerationStatus
{
    Generated = 1,
    NoMatch = 2,
    NotConfigured = 3
}

public sealed record ChatGenerationRequest(string Question, IReadOnlySet<string> AllowedViews);

public sealed record ChatGeneration(ChatGenerationStatus Status, string? Sql = null, string? Explanation = null,
    string? TemplateId = null);

/// <summary>
/// Ranh giới cắm LLM: nhận câu hỏi + danh sách view được phép, trả về một câu SELECT (chưa tin cậy).
/// Mọi kết quả đều phải qua <see cref="SqlSafetyValidator"/> trước khi chạy, bất kể nguồn sinh.
/// Provider LLM thật (Claude, Azure OpenAI...) cài đặt interface này, dùng <see cref="ChatPromptBuilder"/>
/// và đọc API key từ biến môi trường — khung hiện tại không nạp API.
/// </summary>
public interface IChatSqlGenerator
{
    string Name { get; }
    bool IsLlm { get; }
    Task<ChatGeneration> GenerateAsync(ChatGenerationRequest request, CancellationToken cancellationToken);
}

/// <summary>Provider tắt hoặc chưa cài: trả <see cref="ChatGenerationStatus.NotConfigured"/>.</summary>
public sealed class DisabledChatSqlGenerator : IChatSqlGenerator
{
    private readonly string _reason;

    public DisabledChatSqlGenerator(string reason)
    {
        _reason = reason;
    }

    public string Name => "None";
    public bool IsLlm => false;

    public Task<ChatGeneration> GenerateAsync(ChatGenerationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new ChatGeneration(ChatGenerationStatus.NotConfigured, Explanation: _reason));
}

public sealed record ChatTemplate(string Id, string SampleQuestion, string[] Keywords, string Sql, string Explanation);

/// <summary>
/// Provider offline mặc định: so khớp câu hỏi với bộ câu hỏi mẫu (bỏ dấu tiếng Việt, cộng độ dài cụm từ khóa
/// khớp) và trả về SQL viết sẵn. Dùng để demo/kiểm thử toàn bộ đường ống an toàn khi chưa có API LLM.
/// </summary>
public sealed class TemplateChatSqlGenerator : IChatSqlGenerator
{
    private const int MinScore = 3;

    public string Name => ChatOptions.TemplateProvider;
    public bool IsLlm => false;

    public Task<ChatGeneration> GenerateAsync(ChatGenerationRequest request, CancellationToken cancellationToken)
    {
        var template = Match(request.Question);
        return Task.FromResult(template is null
            ? new ChatGeneration(ChatGenerationStatus.NoMatch,
                Explanation: "Chưa có câu hỏi mẫu phù hợp. Chế độ offline chỉ trả lời các câu hỏi mẫu; cắm provider LLM để hỏi tự do.")
            : new ChatGeneration(ChatGenerationStatus.Generated, template.Sql, template.Explanation, template.Id));
    }

    public static ChatTemplate? Match(string question)
    {
        var normalized = $" {Normalize(question)} ";
        return ChatTemplates.All
            .Select(template => (Template: template,
                Score: template.Keywords
                    .Where(keyword => normalized.Contains($" {keyword} ", StringComparison.Ordinal))
                    .Sum(keyword => keyword.Length)))
            .Where(x => x.Score >= MinScore)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Template)
            .FirstOrDefault();
    }

    /// <summary>Chữ thường, bỏ dấu tiếng Việt (đ → d), gộp khoảng trắng, bỏ dấu câu.</summary>
    public static string Normalize(string value)
    {
        var decomposed = value.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
