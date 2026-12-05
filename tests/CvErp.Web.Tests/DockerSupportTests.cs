using CvErp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CvErp.Web.Tests;

/// <summary>
/// 4.3 Docker Compose: ứng dụng tự áp script view (không cần sqlcmd trong container), cấu hình compose/Dockerfile
/// nhất quán và không chứa mật khẩu dạng chữ.
/// </summary>
public sealed class DockerSupportTests : IntegrationTestBase
{
    public DockerSupportTests(CvErpAppFactory factory) : base(factory)
    {
    }

    [Fact]
    public void SplitBatches_SplitsOnlyOnStandaloneGo_AndDropsUse()
    {
        var batches = ReportingViewsInstaller.SplitBatches(
            "USE CvErp;\nGO\nSELECT 'GO' AS Word;\n  go  \nCREATE OR ALTER VIEW dbo.v AS SELECT 1 AS X\nGO\n\nGO\n");

        Assert.Equal(2, batches.Count);
        Assert.Contains("'GO'", batches[0]);
        Assert.DoesNotContain("USE", batches[0]);
        Assert.StartsWith("CREATE OR ALTER VIEW", batches[1].Trim());
    }

    [Fact]
    public async Task Installer_AppliesViewScript_AndIsSafeToRerun()
    {
        var script = FindRepositoryFile(Path.Combine("database", "views", "00_create_views.sql"));
        using var scope = CreateScope();
        var installer = scope.ServiceProvider.GetRequiredService<ReportingViewsInstaller>();

        var first = await installer.ApplyAsync(script);
        var second = await installer.ApplyAsync(script);

        Assert.True(first > 0);
        Assert.Equal(first, second);
        var views = await Db(scope).Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.views WHERE name LIKE 'vw[_]%'")
            .SingleAsync();
        Assert.True(views >= 17, $"Chỉ có {views} view báo cáo.");
    }

    [Fact]
    public void Compose_UsesEnvPasswordOnly_AndMatchesDockerfilePaths()
    {
        var compose = File.ReadAllText(FindRepositoryFile("docker-compose.yml"));
        var dockerfile = File.ReadAllText(FindRepositoryFile("Dockerfile"));
        var gitignore = File.ReadAllText(FindRepositoryFile(".gitignore"));

        // Mật khẩu SA chỉ lấy từ .env (bắt buộc có), file .env không được commit.
        Assert.Contains("MSSQL_SA_PASSWORD: ${MSSQL_SA_PASSWORD:?", compose);
        Assert.Contains("Password=${MSSQL_SA_PASSWORD}", compose);
        Assert.Contains("\n.env", gitignore.Replace("\r\n", "\n"));
        Assert.Contains("MSSQL_PID: Express", compose);

        // Đường dẫn script view, khóa Data Protection và đính kèm khớp giữa compose và Dockerfile.
        Assert.Contains("Database__ReportingViewsScript: /app/database/00_create_views.sql", compose);
        Assert.Contains("COPY database/views/00_create_views.sql /app/database/00_create_views.sql", dockerfile);
        Assert.Contains("cverp-keys:/app/keys", compose);
        Assert.Contains("cverp-attachments:/app/App_Data/attachments", compose);
        Assert.Contains("chown -R app:app /app/keys /app/App_Data", dockerfile);
        Assert.Contains("USER app", dockerfile);
    }
}
