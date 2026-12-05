using System.Data;
using System.Diagnostics;
using System.Globalization;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Domain.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FinQueryAgent.Infrastructure.Persistence;

public sealed class ReadOnlySqlExecutor : IReadOnlySqlExecutor
{
    private const int MaxRowsToRead = 100;
    private const int CommandTimeoutSeconds = 4;

    private readonly NpgsqlDataSource _readOnlyDataSource;
    private readonly ILogger<ReadOnlySqlExecutor> _logger;

    public ReadOnlySqlExecutor(
        [FromKeyedServices(DatabaseKeys.ReadOnly)] NpgsqlDataSource readOnlyDataSource,
        ILogger<ReadOnlySqlExecutor> logger)
    {
        _readOnlyDataSource = readOnlyDataSource;
        _logger = logger;
    }

    public async Task<Result<SqlQueryExecutionResult>> ExecuteSelectAsync(
        long telegramUserId,
        string validatedSql,
        CancellationToken cancellationToken = default)
    {
        if (telegramUserId <= 0)
        {
            return Result<SqlQueryExecutionResult>.Failure("Geçersiz kullanıcı kimliği.");
        }

        Stopwatch stopwatch = Stopwatch.StartNew();

        try
        {
            await using NpgsqlConnection connection =
                await _readOnlyDataSource.OpenConnectionAsync(cancellationToken);

            await using NpgsqlTransaction transaction =
                await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            // Katman 3 (RLS): Sadece bu transaction süresince geçerli (is_local = true) kullanıcı izolasyonu
            await using (NpgsqlCommand rlsCommand = new(
                "SELECT set_config('app.current_user_id', @userId, true);",
                connection,
                transaction))
            {
                rlsCommand.Parameters.AddWithValue(
                    "userId",
                    telegramUserId.ToString(CultureInfo.InvariantCulture));
                await rlsCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            List<string> columns = [];
            List<IReadOnlyDictionary<string, object?>> rows = [];
            bool wasTruncated = false;

            await using (NpgsqlCommand queryCommand = new(validatedSql, connection, transaction))
            {
                queryCommand.CommandTimeout = CommandTimeoutSeconds;

                await using NpgsqlDataReader reader =
                    await queryCommand.ExecuteReaderAsync(cancellationToken);

                for (int i = 0; i < reader.FieldCount; i++)
                {
                    columns.Add(reader.GetName(i));
                }

                while (await reader.ReadAsync(cancellationToken))
                {
                    if (rows.Count >= MaxRowsToRead)
                    {
                        wasTruncated = true;
                        break;
                    }

                    Dictionary<string, object?> row = new(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < reader.FieldCount; i++)
                    {
                        object value = reader.GetValue(i);
                        row[columns[i]] = value is DBNull ? null : value;
                    }

                    rows.Add(row);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            stopwatch.Stop();

            _logger.LogInformation(
                "Read-only SQL sorgusu tamamlandı. UserId: {UserId}, Satır: {RowCount}, Süre: {ElapsedMs}ms",
                telegramUserId,
                rows.Count,
                stopwatch.ElapsedMilliseconds);

            SqlQueryExecutionResult result = new(
                columns,
                rows,
                (int)stopwatch.ElapsedMilliseconds,
                wasTruncated);

            return Result<SqlQueryExecutionResult>.Success(result);
        }
        catch (PostgresException pgEx)
        {
            stopwatch.Stop();
            _logger.LogWarning(
                pgEx,
                "PostgreSQL read-only sorgu hatası. UserId: {UserId}, SqlState: {SqlState}, Message: {Message}",
                telegramUserId,
                pgEx.SqlState,
                pgEx.MessageText);

            // Hata metnini temiz döndürüyoruz ki TextToSqlService Self-Correction döngüsünde düzeltebilsin
            return Result<SqlQueryExecutionResult>.Failure(
                $"PostgreSQL hatası ({pgEx.SqlState}): {pgEx.MessageText}");
        }
    }
}