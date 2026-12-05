using System.Diagnostics;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CvErp.Infrastructure.Chat;

public enum ChatAnswerStatus
{
    Answered = 1,
    NoMatch = 2,
    NotConfigured = 3,
    Rejected = 4,
    Invalid = 5,
    Failed = 6
}

public sealed record ChatAnswer(
    ChatAnswerStatus Status,
    string Question,
    string Message,
    string? Sql = null,
    string? Explanation = null,
    ChatQueryResult? Result = null,
    IReadOnlyList<string>? Views = null,
    long ElapsedMilliseconds = 0);

/// <summary>
/// Đường ống trợ lý hỏi dữ liệu 3.5: câu hỏi → generator (offline hoặc LLM) → kiểm tra SQL + phân quyền theo
/// vai trò → chạy chỉ đọc → kết quả. Mọi lượt hỏi được ghi audit (câu hỏi, view, số dòng — không ghi dữ liệu).
/// </summary>
public class ChatService
{
    private readonly IChatSqlGenerator _generator;
    private readonly ChatQueryExecutor _executor;
    private readonly AuditService _audit;
    private readonly ChatOptions _options;
    private readonly ILogger<ChatService> _logger;

    public ChatService(IChatSqlGenerator generator, ChatQueryExecutor executor, AuditService audit,
        IOptions<ChatOptions> options, ILogger<ChatService> logger)
    {
        _generator = generator;
        _executor = executor;
        _audit = audit;
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderName => _generator.Name;
    public bool IsLlmProvider => _generator.IsLlm;

    public IReadOnlyList<ChatTemplate> SampleQuestions(UserContext user)
    {
        var allowed = ChatCatalog.AllowedViews(user.Roles);
        return ChatTemplates.All
            .Where(template => SqlSafetyValidator.Validate(template.Sql, allowed).IsValid)
            .ToList();
    }

    public async Task<ChatAnswer> AskAsync(string? question, UserContext user,
        CancellationToken cancellationToken = default)
    {
        var text = (question ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new ChatAnswer(ChatAnswerStatus.Invalid, text, "Vui lòng nhập câu hỏi.");
        }

        if (text.Length > _options.MaxQuestionLength)
        {
            return new ChatAnswer(ChatAnswerStatus.Invalid, text,
                $"Câu hỏi dài quá {_options.MaxQuestionLength} ký tự.");
        }

        if (_generator is not TemplateChatSqlGenerator and not DisabledChatSqlGenerator && !_executor.HasReadOnlyLogin)
        {
            // Chỉ bộ SQL mẫu viết sẵn được chạy bằng kết nối chính. Mọi provider khác (LLM...) sinh SQL không tin
            // cậy nên bắt buộc login chỉ đọc, bất kể provider tự khai báo IsLlm thế nào.
            return new ChatAnswer(ChatAnswerStatus.NotConfigured, text,
                "Provider LLM yêu cầu login SQL chỉ đọc (Chatbot:ReadOnlyConnectionString) — chưa cấu hình.");
        }

        var stopwatch = Stopwatch.StartNew();
        var allowed = ChatCatalog.AllowedViews(user.Roles);
        var generation = await _generator.GenerateAsync(new ChatGenerationRequest(text, allowed), cancellationToken);
        if (generation.Status == ChatGenerationStatus.NotConfigured)
        {
            return new ChatAnswer(ChatAnswerStatus.NotConfigured, text,
                generation.Explanation ?? "Trợ lý hỏi dữ liệu đang tắt.");
        }

        if (generation.Status == ChatGenerationStatus.NoMatch || string.IsNullOrWhiteSpace(generation.Sql))
        {
            await LogAsync(user, "CHAT_NOMATCH", text, null);
            return new ChatAnswer(ChatAnswerStatus.NoMatch, text,
                generation.Explanation ?? "Chưa trả lời được câu hỏi này.");
        }

        var validation = SqlSafetyValidator.Validate(generation.Sql, allowed);
        if (!validation.IsValid)
        {
            await LogAsync(user, "CHAT_REJECTED", text, validation.Error);
            return new ChatAnswer(ChatAnswerStatus.Rejected, text, validation.Error!, generation.Sql,
                generation.Explanation);
        }

        try
        {
            var result = await _executor.ExecuteAsync(generation.Sql, user.UserId, cancellationToken);
            stopwatch.Stop();
            await LogAsync(user, "CHAT_QUERY", text,
                $"{string.Join(", ", validation.Views)} · {result.Rows.Count} dòng{(result.Truncated ? " (cắt bớt)" : "")}");
            return new ChatAnswer(ChatAnswerStatus.Answered, text,
                result.Rows.Count == 0 ? "Truy vấn chạy được nhưng không có dòng dữ liệu nào." : $"{result.Rows.Count} dòng kết quả.",
                generation.Sql, generation.Explanation, result, validation.Views, stopwatch.ElapsedMilliseconds);
        }
        catch (ChatBusyException ex)
        {
            return new ChatAnswer(ChatAnswerStatus.Failed, text, ex.Message, generation.Sql, generation.Explanation);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Không log nguyên văn câu hỏi (có thể chứa dữ liệu cá nhân) — audit đã giữ bản rút gọn.
            _logger.LogWarning(ex, "Chat query failed for {User} (template {Template}, {Length} chars)",
                user.UserName, generation.TemplateId ?? "-", text.Length);
            await LogAsync(user, "CHAT_FAILED", text, ex is SqlException sql ? $"SQL {sql.Number}" : ex.GetType().Name);
            return new ChatAnswer(ChatAnswerStatus.Failed, text,
                "Không chạy được truy vấn (quá thời gian hoặc lỗi dữ liệu). Thử hỏi hẹp hơn.", generation.Sql,
                generation.Explanation);
        }
    }

    private Task LogAsync(UserContext user, string action, string question, string? detail)
    {
        var singleLine = question.Replace('\r', ' ').Replace('\n', ' ');
        var shortQuestion = singleLine.Length > 200 ? singleLine[..200] + "…" : singleLine;
        return _audit.LogAsync(user, action, "Chat", null,
            detail is null ? shortQuestion : $"{shortQuestion} → {detail}");
    }
}
