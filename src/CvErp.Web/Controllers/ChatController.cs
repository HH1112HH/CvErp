using CvErp.Infrastructure.Chat;
using CvErp.Web.Hosting;
using CvErp.Web.ViewModels.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CvErp.Web.Controllers;

/// <summary>Trợ lý hỏi dữ liệu nội bộ 3.5 (khung text-to-SQL chỉ đọc, chưa nạp API LLM).</summary>
public class ChatController : BaseController
{
    private readonly ChatService _chat;

    public ChatController(ChatService chat)
    {
        _chat = chat;
    }

    [HttpGet]
    public IActionResult Index() => View(BuildModel(null, null));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(ChatRateLimit.PolicyName)]
    public async Task<IActionResult> Ask(string? question, CancellationToken cancellationToken)
    {
        var answer = await _chat.AskAsync(question, CurrentUser, cancellationToken);
        return View(nameof(Index), BuildModel(question, answer));
    }

    private ChatViewModel BuildModel(string? question, ChatAnswer? answer)
    {
        var allowed = ChatCatalog.AllowedViews(CurrentUser.Roles);
        return new ChatViewModel
        {
            Question = question,
            Answer = answer,
            ProviderName = _chat.ProviderName,
            IsLlmProvider = _chat.IsLlmProvider,
            SampleQuestions = _chat.SampleQuestions(CurrentUser),
            AllowedViews = ChatCatalog.Views.Where(x => allowed.Contains(x.Name)).ToList()
        };
    }
}
