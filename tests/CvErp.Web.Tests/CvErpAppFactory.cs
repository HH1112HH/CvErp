using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// Khởi động ứng dụng thật với database kiểm thử riêng (CvErp_Test).
/// Database được xóa trước mỗi lần chạy để kết quả lặp lại được.
/// </summary>
public sealed class CvErpAppFactory : WebApplicationFactory<Program>
{
    public const string TestDatabase = "CvErp_Test";

    public CvErpAppFactory()
    {
        // Program.cs đọc connection string ngay khi khởi động, trước khi
        // ConfigureAppConfiguration của factory có hiệu lực; đặt biến môi trường
        // để chắc chắn test không bao giờ chạm database CvErp thật.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Logging__LogLevel__Default", "Warning");
        Environment.SetEnvironmentVariable("Logging__LogLevel__Microsoft.EntityFrameworkCore", "Warning");

        // Test chủ động gọi NotificationService thay vì để job nền quét,
        // tránh thông báo xuất hiện lệch thời điểm giữa các test.
        Environment.SetEnvironmentVariable("LowStockAlerts__Enabled", "false");

        // HĐĐT 4.2: test gọi EInvoiceService.DispatchDueAsync trực tiếp, không để job nền gửi chen giữa.
        Environment.SetEnvironmentVariable("EInvoice__DispatchIntervalSeconds", "0");

        // Tệp đính kèm của test ghi vào thư mục tạm, không làm bẩn repo.
        Environment.SetEnvironmentVariable("Attachments__RootPath",
            Path.Combine(Path.GetTempPath(), "cverp-attachments-test"));
    }

    public static string SqlServer =>
        Environment.GetEnvironmentVariable("CV_ERP_TEST_SERVER") ?? @".\SQLEXPRESS";

    public static string ConnectionString =>
        $"Server={SqlServer};Database={TestDatabase};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";

    private static string MasterConnectionString =>
        $"Server={SqlServer};Database=master;Trusted_Connection=True;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString,
                // 4.1: cả bộ test lấy token nhiều lần từ cùng "IP" của TestServer — nới giới hạn chống dò mật khẩu.
                ["Api:TokenRequestsPerMinute"] = "1000"
            });
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        DropTestDatabase();
        return base.CreateHost(builder);
    }

    private static void DropTestDatabase()
    {
        SqlConnection.ClearAllPools();

        using var connection = new SqlConnection(MasterConnectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF DB_ID('{TestDatabase}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{TestDatabase}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{TestDatabase}];
            END
            """;
        command.ExecuteNonQuery();
    }
}

[CollectionDefinition(IntegrationCollection.Name, DisableParallelization = true)]
public sealed class IntegrationCollection : ICollectionFixture<CvErpAppFactory>
{
    public const string Name = "integration";
}
