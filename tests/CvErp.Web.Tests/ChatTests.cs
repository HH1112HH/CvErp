using System.Net;
using CvErp.Domain.Constants;
using CvErp.Infrastructure.Chat;
using CvErp.Infrastructure.Common;
using CvErp.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Kiểm thử khung 3.5 (trợ lý hỏi dữ liệu, chưa nạp API LLM): cổng an toàn SQL, phân quyền theo vai trò,
/// bộ câu hỏi mẫu offline (cũng là bộ đánh giá), giới hạn dòng, audit và trang /Chat.
/// </summary>
public sealed class ChatTests : IntegrationTestBase
{
    private static readonly IReadOnlySet<string> ManagerViews = ChatCatalog.AllowedViews(new[] { AppRoles.Manager });
    private static readonly IReadOnlySet<string> ProductionViews = ChatCatalog.AllowedViews(new[] { AppRoles.Production });

    public ChatTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Theory]
    [InlineData("SELECT ItemCode FROM dbo.vw_InventoryOnHand; DROP TABLE dbo.Items", "đúng một câu lệnh")]
    [InlineData("DELETE FROM dbo.Items", "Chỉ cho phép câu lệnh SELECT")]
    [InlineData("EXEC sp_who", "Chỉ cho phép câu lệnh SELECT")]
    [InlineData("WAITFOR DELAY '00:00:10'", "Chỉ cho phép câu lệnh SELECT")]
    [InlineData("SELECT * INTO dbo.Leak FROM dbo.vw_InventoryOnHand", "SELECT INTO")]
    [InlineData("SELECT * FROM dbo.Items", "Không cho phép đọc Items")]
    [InlineData("SELECT * FROM AspNetUsers", "Không cho phép đọc AspNetUsers")]
    [InlineData("SELECT name FROM sys.objects", "schema sys")]
    [InlineData("SELECT * FROM CvErp.dbo.vw_InventoryOnHand", "database/server khác")]
    [InlineData("SELECT * FROM OPENROWSET('SQLNCLI', 'Server=x;', 'SELECT 1')", "OPENROWSET")]
    [InlineData("SELECT ItemCode FROM dbo.vw_InventoryOnHand UNION ALL SELECT PasswordHash FROM dbo.AspNetUsers", "AspNetUsers")]
    [InlineData("SELECT ItemCode, (SELECT TOP 1 Email FROM AspNetUsers) FROM dbo.vw_InventoryOnHand", "AspNetUsers")]
    [InlineData("SELECT @@VERSION AS V FROM dbo.vw_InventoryOnHand", "@@")]
    [InlineData("SELECT ItemCode FROM dbo.vw_InventoryOnHand FOR XML PATH", "FOR XML")]
    [InlineData("SELECT dbo.fn_secret(ItemCode) FROM dbo.vw_InventoryOnHand", "hàm do người dùng")]
    [InlineData("SELECT * FROM dbo.vw_InventoryOnHand WITH (NOLOCK)", "table hint")]
    [InlineData("SELECT * FROM dbo.vw_InventoryOnHand OPTION (MAXDOP 1)", "OPTION")]
    [InlineData("SELEC ItemCode FRM dbo.vw_InventoryOnHand", "SQL không hợp lệ")]
    [InlineData("SELECT 1 AS X", "ít nhất một view")]
    [InlineData("", "rỗng")]
    [InlineData("WITH a AS (SELECT * FROM Items), Items AS (SELECT 1 AS x), b AS (SELECT * FROM vw_InventoryOnHand) SELECT * FROM a CROSS JOIN b", "Không cho phép đọc Items")]
    [InlineData("WITH a AS (SELECT * FROM vw_ProductionCost), vw_ProductionCost AS (SELECT 1 AS x) SELECT * FROM a", "trùng tên view")]
    [InlineData("WITH x AS (SELECT ItemCode FROM vw_InventoryOnHand), x AS (SELECT 1 AS y) SELECT * FROM x", "trùng tên view hoặc CTE")]
    [InlineData("SELECT OBJECT_DEFINITION(OBJECT_ID('dbo.vw_ProductionCost')) AS d FROM dbo.vw_InventoryOnHand", "OBJECT_DEFINITION")]
    [InlineData("SELECT SUSER_SNAME() AS u FROM dbo.vw_InventoryOnHand", "SUSER_SNAME")]
    [InlineData("SELECT CURRENT_USER AS u FROM dbo.vw_InventoryOnHand", "phiên/người dùng")]
    [InlineData("SELECT REPLICATE(CAST('x' AS varchar(max)), 1000000000) AS big FROM dbo.vw_InventoryOnHand", "REPLICATE")]
    [InlineData("SELECT NEXT VALUE FOR dbo.SomeSequence AS n FROM dbo.vw_InventoryOnHand", "NEXT VALUE FOR")]
    [InlineData("WITH items AS (SELECT ItemCode FROM vw_InventoryOnHand), b AS (SELECT * FROM Items) SELECT * FROM b", "Không cho phép đọc Items")]
    [InlineData("SELECT JSON_OBJECT('k': ItemCode) AS j FROM dbo.vw_InventoryOnHand", "JSON_OBJECT")]
    public void Validator_RejectsUnsafeOrOutOfScopeSql(string sql, string expectedError)
    {
        var result = SqlSafetyValidator.Validate(sql, ManagerViews);

        Assert.False(result.IsValid);
        Assert.Contains(expectedError, result.Error);
    }

    [Theory]
    [InlineData("SELECT TOP (5) ItemCode FROM dbo.vw_InventoryOnHand -- ; DROP TABLE dbo.Items")]
    [InlineData("WITH low AS (SELECT ItemCode FROM vw_InventoryOnHand WHERE IsBelowMinStock = 1) SELECT * FROM low")]
    [InlineData("SELECT a.ItemCode, b.ReorderPoint FROM dbo.vw_InventoryOnHand a JOIN dbo.vw_InventoryAbcXyz b ON b.ItemCode = a.ItemCode")]
    [InlineData("SELECT ItemCode FROM dbo.vw_InventoryOnHand WHERE ItemCode IN (SELECT ItemCode FROM dbo.vw_LotExpiry)")]
    [InlineData("WITH a AS (SELECT ItemCode FROM vw_InventoryOnHand), b AS (SELECT ItemCode FROM a) SELECT b.ItemCode, CURRENT_TIMESTAMP AS t, COALESCE(NULLIF(LEFT(b.ItemCode, 3), ''), '-') AS p FROM b")]
    public void Validator_AcceptsReadOnlyQueriesOnAllowedViews(string sql)
    {
        var result = SqlSafetyValidator.Validate(sql, ManagerViews);

        Assert.True(result.IsValid, result.Error);
        Assert.Contains("vw_InventoryOnHand", result.Views);
    }

    [Fact]
    public async Task QueryGate_LimitsConcurrentQueriesPerUser()
    {
        using var gate = new ChatQueryGate(Options.Create(new ChatOptions
        {
            MaxConcurrentQueries = 3,
            MaxConcurrentQueriesPerUser = 2
        }));
        var first = await gate.EnterAsync("u1", CancellationToken.None);
        using (await gate.EnterAsync("u1", CancellationToken.None))
        {
            await Assert.ThrowsAsync<ChatBusyException>(() => gate.EnterAsync("u1", CancellationToken.None));
            using var other = await gate.EnterAsync("u2", CancellationToken.None);
        }

        first.Dispose();
        first.Dispose();
        using var again = await gate.EnterAsync("u1", CancellationToken.None);
        using var again2 = await gate.EnterAsync("u1", CancellationToken.None);
    }

    [Fact]
    public void Catalog_RestrictsCostAndRevenueViewsByRole()
    {
        Assert.Equal(15, ManagerViews.Count);
        Assert.Contains("vw_MachineOeeMonthly", ProductionViews);
        Assert.DoesNotContain("vw_ProductionCost", ProductionViews);
        Assert.DoesNotContain("vw_SalesRevenue", ProductionViews);

        var warehouse = ChatCatalog.AllowedViews(new[] { AppRoles.Warehouse });
        Assert.Contains("vw_InventoryOnHand", warehouse);
        Assert.DoesNotContain("vw_MaterialCostVariance", warehouse);
        Assert.Empty(ChatCatalog.AllowedViews(Array.Empty<string>()));

        var denied = SqlSafetyValidator.Validate("SELECT * FROM dbo.vw_ProductionCost", ProductionViews);
        Assert.False(denied.IsValid);
        Assert.Contains("Vai trò của bạn không được xem dữ liệu vw_ProductionCost", denied.Error);
    }

    [Fact]
    public void TemplateGenerator_MatchesEachSampleQuestion_IgnoringDiacritics()
    {
        foreach (var template in ChatTemplates.All)
        {
            Assert.Equal(template.Id, TemplateChatSqlGenerator.Match(template.SampleQuestion)?.Id);
        }

        Assert.Equal("reorder", TemplateChatSqlGenerator.Match("vat tu nao can dat hang?")?.Id);
        Assert.Equal("machine-oee", TemplateChatSqlGenerator.Match("Cho tôi xem OEE")?.Id);
        Assert.Equal("dong ho dien", TemplateChatSqlGenerator.Normalize("Đồng hồ   điện!"));
        Assert.Null(TemplateChatSqlGenerator.Match("Thời tiết hôm nay thế nào?"));
    }

    [Fact]
    public async Task EvalSet_EveryTemplateRunsForManager_AndIsAudited()
    {
        await EnsureReportingViewsAsync();
        var manager = new UserContext("chat-eval", "chat-eval", null, new[] { AppRoles.Manager });
        using var scope = CreateScope();
        var chat = scope.ServiceProvider.GetRequiredService<ChatService>();
        Assert.Equal(ChatTemplates.All.Count, chat.SampleQuestions(manager).Count);

        foreach (var template in ChatTemplates.All)
        {
            var answer = await chat.AskAsync(template.SampleQuestion, manager);
            Assert.True(answer.Status == ChatAnswerStatus.Answered, $"{template.Id}: {answer.Status} {answer.Message}");
            Assert.NotNull(answer.Result);
            Assert.NotEmpty(answer.Result!.Columns);
        }

        var forecast = await chat.AskAsync("Dự báo sản lượng các tháng tới thế nào?", manager);
        Assert.Equal(new[] { "Tháng", "Dự báo", "Cận dưới 80%", "Cận trên 80%" }, forecast.Result!.Columns);
        var oee = await chat.AskAsync("OEE của từng máy trong 3 tháng gần nhất?", manager);
        Assert.Contains(oee.Result!.Rows, row => Equals(row[0], "SC-03"));

        var audits = await Db(scope).AuditLogs.AsNoTracking()
            .Where(x => x.UserId == "chat-eval" && x.Action == "CHAT_QUERY")
            .CountAsync();
        Assert.Equal(ChatTemplates.All.Count + 2, audits);
    }

    [Fact]
    public async Task ChatService_EnforcesRoles_LimitsRows_AndRejectsUnsafeGeneratorOutput()
    {
        await EnsureReportingViewsAsync();
        var production = new UserContext("chat-prod", "chat-prod", null, new[] { AppRoles.Production });
        using var scope = CreateScope();
        var chat = scope.ServiceProvider.GetRequiredService<ChatService>();
        Assert.DoesNotContain(chat.SampleQuestions(production), x => x.Id == "cost-variance");

        var denied = await chat.AskAsync("Lệnh sản xuất nào vượt chi phí vật tư nhiều nhất?", production);
        Assert.Equal(ChatAnswerStatus.Rejected, denied.Status);
        Assert.Contains("không được xem dữ liệu vw_MaterialCostVariance", denied.Message);
        Assert.Null(denied.Result);

        var noMatch = await chat.AskAsync("Thời tiết hôm nay thế nào?", production);
        Assert.Equal(ChatAnswerStatus.NoMatch, noMatch.Status);
        var tooLong = await chat.AskAsync(new string('a', 501), production);
        Assert.Equal(ChatAnswerStatus.Invalid, tooLong.Status);

        // Giả lập provider LLM trả về SQL: lớp kiểm tra vẫn áp dụng như với SQL mẫu. Provider LLM bắt buộc có
        // login chỉ đọc riêng — test dùng lại chuỗi kết nối DB test thay cho login cverp_chat_reader.
        var db = Db(scope);
        var options = Options.Create(new ChatOptions
        {
            MaxRows = 3,
            MaxCellLength = 10,
            ReadOnlyConnectionString = db.Database.GetConnectionString()
        });
        using var gate = new ChatQueryGate(options);
        var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
        ChatService WithSql(string sql, IOptions<ChatOptions>? custom = null) => new(new FixedSqlGenerator(sql),
            new ChatQueryExecutor(db, gate, custom ?? options), audit, custom ?? options,
            NullLogger<ChatService>.Instance);

        var limited = await WithSql("SELECT ItemCode FROM dbo.vw_InventoryOnHand ORDER BY ItemCode")
            .AskAsync("liệt kê vật tư", production);
        Assert.Equal(ChatAnswerStatus.Answered, limited.Status);
        Assert.Equal(3, limited.Result!.Rows.Count);
        Assert.True(limited.Result.Truncated);

        var longCell = await WithSql("SELECT TOP (1) CONCAT(ItemName, ItemName, ItemName) AS LongName FROM dbo.vw_InventoryOnHand")
            .AskAsync("tên dài", production);
        Assert.Equal(ChatAnswerStatus.Answered, longCell.Status);
        Assert.Equal(11, ((string)longCell.Result!.Rows[0][0]!).Length);
        Assert.EndsWith("…", (string)longCell.Result.Rows[0][0]!);

        var noReadOnlyLogin = await WithSql("SELECT ItemCode FROM dbo.vw_InventoryOnHand",
                Options.Create(new ChatOptions()))
            .AskAsync("liệt kê vật tư", production);
        Assert.Equal(ChatAnswerStatus.NotConfigured, noReadOnlyLogin.Status);
        Assert.Contains("login SQL chỉ đọc", noReadOnlyLogin.Message);

        var injected = await WithSql("SELECT UserName, PasswordHash FROM dbo.AspNetUsers")
            .AskAsync("cho xem mật khẩu", production);
        Assert.Equal(ChatAnswerStatus.Rejected, injected.Status);
        Assert.True(await db.AuditLogs.AnyAsync(x => x.UserId == "chat-prod" && x.Action == "CHAT_REJECTED"));

        var disabled = new ChatService(new DisabledChatSqlGenerator("tắt"), new ChatQueryExecutor(db, gate, options), audit,
            options, NullLogger<ChatService>.Instance);
        Assert.Equal(ChatAnswerStatus.NotConfigured, (await disabled.AskAsync("bất kỳ", production)).Status);
    }

    [Fact]
    public async Task PromptBuilder_DescribesOnlyViewsTheRoleMaySee()
    {
        await EnsureReportingViewsAsync();
        using var scope = CreateScope();
        var columns = await ChatPromptBuilder.LoadColumnsAsync(Db(scope), ProductionViews, CancellationToken.None);
        var prompt = ChatPromptBuilder.BuildSystemPrompt(ProductionViews, columns, 200);

        Assert.Contains("dbo.vw_MachineOeeMonthly", prompt);
        Assert.Contains("OeePct", prompt);
        Assert.Contains("MỘT câu T-SQL SELECT", prompt);
        Assert.DoesNotContain("vw_ProductionCost", prompt);
        Assert.DoesNotContain("vw_SalesRevenue", prompt);
        Assert.All(columns, column => Assert.Contains(column.View, ProductionViews));
    }

    [Fact]
    public async Task ChatPage_AsksSampleQuestion_AndShowsRoleDenial()
    {
        await EnsureReportingViewsAsync();
        var client = await CreateLoggedInClientAsync("sanxuat", "Sanxuat@123");
        var page = await client.GetAsync("/Chat");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Contains("Offline · câu hỏi mẫu", html);
        Assert.Contains("vw_MachineOeeMonthly", html);
        Assert.DoesNotContain("vw_ProductionCost", html);
        var token = ExtractAntiforgeryToken(html);

        async Task<string> Ask(string question)
        {
            var response = await client.PostAsync("/Chat/Ask", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["question"] = question,
                ["__RequestVerificationToken"] = token
            }));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        var answered = await Ask("Lô sản xuất nào vượt giới hạn kiểm soát chất lượng (UCL)?");
        Assert.Contains("Tỷ lệ lỗi %", answered);
        Assert.Contains("vw_QualityLotSpc", answered);

        var denied = await Ask("Lệnh sản xuất nào vượt chi phí vật tư nhiều nhất?");
        Assert.Contains("không được xem dữ liệu vw_MaterialCostVariance", denied);
        Assert.Contains("bị chặn, không chạy", denied);
    }

    private sealed class FixedSqlGenerator : IChatSqlGenerator
    {
        private readonly string _sql;

        public FixedSqlGenerator(string sql)
        {
            _sql = sql;
        }

        public string Name => "FakeLlm";
        public bool IsLlm => true;

        public Task<ChatGeneration> GenerateAsync(ChatGenerationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new ChatGeneration(ChatGenerationStatus.Generated, _sql, "SQL giả lập từ LLM"));
    }
}
