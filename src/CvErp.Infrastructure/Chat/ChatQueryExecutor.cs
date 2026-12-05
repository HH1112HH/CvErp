using System.Data;
using CvErp.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CvErp.Infrastructure.Chat;

public sealed record ChatQueryResult(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, bool Truncated);

public sealed class ChatBusyException : Exception
{
    public ChatBusyException() : base("Trợ lý đang xử lý nhiều truy vấn, vui lòng thử lại sau ít giây.")
    {
    }
}

/// <summary>Giới hạn số truy vấn trợ lý chạy đồng thời trên toàn ứng dụng (singleton).</summary>
public sealed class ChatQueryGate : IDisposable
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(2);
    private readonly SemaphoreSlim _semaphore;
    private readonly int _perUserLimit;
    private readonly Dictionary<string, int> _perUser = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public ChatQueryGate(IOptions<ChatOptions> options)
    {
        var limit = Math.Clamp(options.Value.MaxConcurrentQueries, 1, 32);
        _perUserLimit = Math.Clamp(options.Value.MaxConcurrentQueriesPerUser, 1, limit);
        _semaphore = new SemaphoreSlim(limit, limit);
    }

    public async Task<IDisposable> EnterAsync(string userKey, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var current = _perUser.GetValueOrDefault(userKey);
            if (current >= _perUserLimit)
            {
                throw new ChatBusyException();
            }

            _perUser[userKey] = current + 1;
        }

        try
        {
            if (!await _semaphore.WaitAsync(WaitTimeout, cancellationToken))
            {
                throw new ChatBusyException();
            }
        }
        catch
        {
            ReleaseUser(userKey);
            throw;
        }

        return new Releaser(this, userKey);
    }

    public void Dispose() => _semaphore.Dispose();

    private void ReleaseUser(string userKey)
    {
        lock (_lock)
        {
            var remaining = _perUser.GetValueOrDefault(userKey) - 1;
            if (remaining <= 0)
            {
                _perUser.Remove(userKey);
            }
            else
            {
                _perUser[userKey] = remaining;
            }
        }
    }

    private sealed class Releaser : IDisposable
    {
        private ChatQueryGate? _gate;
        private readonly string _userKey;

        public Releaser(ChatQueryGate gate, string userKey)
        {
            _gate = gate;
            _userKey = userKey;
        }

        public void Dispose()
        {
            var gate = Interlocked.Exchange(ref _gate, null);
            if (gate is null)
            {
                return;
            }

            gate._semaphore.Release();
            gate.ReleaseUser(_userKey);
        }
    }
}

/// <summary>
/// Chạy câu SELECT đã qua <see cref="SqlSafetyValidator"/>: kết nối riêng (login chỉ đọc nếu cấu hình),
/// transaction luôn rollback, timeout ngắn, chỉ đọc tối đa <see cref="ChatOptions.MaxRows"/> dòng.
/// Không bao giờ chạy SQL chưa kiểm tra — lớp này chỉ được gọi từ <see cref="ChatService"/>.
/// </summary>
public class ChatQueryExecutor
{
    private readonly AppDbContext _db;
    private readonly ChatQueryGate _gate;
    private readonly ChatOptions _options;

    public ChatQueryExecutor(AppDbContext db, ChatQueryGate gate, IOptions<ChatOptions> options)
    {
        _db = db;
        _gate = gate;
        _options = options.Value;
    }

    public bool HasReadOnlyLogin => !string.IsNullOrWhiteSpace(_options.ReadOnlyConnectionString);

    internal async Task<ChatQueryResult> ExecuteAsync(string validatedSql, string userKey,
        CancellationToken cancellationToken)
    {
        using var slot = await _gate.EnterAsync(userKey, cancellationToken);
        var connectionString = HasReadOnlyLogin ? _options.ReadOnlyConnectionString : _db.Database.GetConnectionString();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            await using (var setup = connection.CreateCommand())
            {
                setup.Transaction = transaction;
                setup.CommandText = "SET LOCK_TIMEOUT 5000;";
                await setup.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandTimeout = Math.Clamp(_options.CommandTimeoutSeconds, 1, 60);
            command.CommandText = validatedSql;

            var maxRows = Math.Clamp(_options.MaxRows, 1, 1000);
            var maxCell = Math.Clamp(_options.MaxCellLength, 10, 4000);
            var rows = new List<object?[]>();
            var truncated = false;
            // SequentialAccess: chuỗi được đọc từng phần qua GetChars nên ô khổng lồ không bị nạp trọn vào bộ nhớ.
            await using var reader = await command.ExecuteReaderAsync(
                CommandBehavior.SingleResult | CommandBehavior.SequentialAccess, cancellationToken);
            var columns = Enumerable.Range(0, reader.FieldCount)
                .Select(index => string.IsNullOrEmpty(reader.GetName(index)) ? $"Cột {index + 1}" : reader.GetName(index))
                .ToList();
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count == maxRows)
                {
                    // Hủy phía server: nếu không, đóng reader sẽ phải đọc hết phần còn lại của tập kết quả.
                    truncated = true;
                    command.Cancel();
                    break;
                }

                var values = new object?[reader.FieldCount];
                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = await ReadCellAsync(reader, index, maxCell, cancellationToken);
                }

                rows.Add(values);
            }

            return new ChatQueryResult(columns, rows, truncated);
        }
        finally
        {
            // Truy vấn đã được kiểm tra chỉ đọc; rollback là lớp phòng thủ thứ hai.
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private static async Task<object?> ReadCellAsync(SqlDataReader reader, int index, int maxCell,
        CancellationToken cancellationToken)
    {
        if (await reader.IsDBNullAsync(index, cancellationToken))
        {
            return null;
        }

        var type = reader.GetFieldType(index);
        if (type == typeof(byte[]))
        {
            return "(dữ liệu nhị phân)";
        }

        if (type != typeof(string))
        {
            return reader.GetValue(index);
        }

        var buffer = new char[maxCell + 1];
        var read = (int)reader.GetChars(index, 0, buffer, 0, buffer.Length);
        return read > maxCell ? new string(buffer, 0, maxCell) + "…" : new string(buffer, 0, read);
    }
}
