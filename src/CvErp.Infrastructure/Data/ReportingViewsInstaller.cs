using System.Data;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace CvErp.Infrastructure.Data;

/// <summary>
/// Áp script tạo 17 SQL view báo cáo (<c>database/views/00_create_views.sql</c>) bằng chính kết nối của ứng dụng:
/// tách theo dòng <c>GO</c> như sqlcmd, bỏ câu <c>USE</c> để chạy được trên database bất kỳ. Dùng khi chạy Docker
/// Compose (4.3, không cần sqlcmd) và trong test. Script dùng CREATE OR ALTER nên chạy lại nhiều lần vẫn an toàn.
/// </summary>
public sealed partial class ReportingViewsInstaller
{
    private readonly AppDbContext _db;

    public ReportingViewsInstaller(AppDbContext db)
    {
        _db = db;
    }

    public async Task<int> ApplyAsync(string scriptPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException("Không tìm thấy script tạo view báo cáo.", scriptPath);
        }

        var batches = SplitBatches(await File.ReadAllTextAsync(scriptPath, cancellationToken));
        var connection = _db.Database.GetDbConnection();
        var mustClose = connection.State != ConnectionState.Open;
        if (mustClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            // Lệnh ADO.NET thô (không qua ExecuteSqlRaw) để dấu ngoặc nhọn trong script không bị hiểu là tham số.
            foreach (var batch in batches)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = batch;
                command.CommandTimeout = 120;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            if (mustClose)
            {
                await connection.CloseAsync();
            }
        }

        return batches.Count;
    }

    /// <summary>Tách script theo dòng chỉ có <c>GO</c>, bỏ câu <c>USE db</c>, bỏ batch rỗng.</summary>
    public static IReadOnlyList<string> SplitBatches(string sql) =>
        GoSeparator().Split(sql)
            .Select(batch => UseStatement().Replace(batch, string.Empty))
            .Where(batch => !string.IsNullOrWhiteSpace(batch))
            .ToList();

    [GeneratedRegex(@"(?im)^\s*GO\s*$")]
    private static partial Regex GoSeparator();

    [GeneratedRegex(@"(?im)^\s*USE\s+[\[\]\w]+\s*;?\s*$")]
    private static partial Regex UseStatement();
}
