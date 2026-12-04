using Dapper;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FinQueryAgent.Infrastructure.Persistence;

public sealed class TransactionRepository : ITransactionRepository
{
    private readonly NpgsqlDataSource _appDataSource;

    public TransactionRepository(
        [FromKeyedServices(DatabaseKeys.App)] NpgsqlDataSource appDataSource)
    {
        _appDataSource = appDataSource;
    }

    public async Task<long> AddAsync(
        Transaction transaction,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO transactions
                (telegram_user_id, type, amount, currency, category, description, transaction_date, source_type, created_at)
            VALUES
                (@TelegramUserId, @Type, @Amount, @Currency, @Category, @Description, @TransactionDate, @SourceType, @CreatedAt)
            RETURNING id;
            """;

        var parameters = new
        {
            transaction.TelegramUserId,
            Type = transaction.Type.ToString(),
            transaction.Amount,
            transaction.Currency,
            transaction.Category,
            transaction.Description,
            transaction.TransactionDate,
            SourceType = transaction.SourceType.ToString(),
            transaction.CreatedAt
        };

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(sql, parameters, cancellationToken: cancellationToken);
        return await connection.ExecuteScalarAsync<long>(command);
    }

    public async Task<IReadOnlyList<Transaction>> GetRecentAsync(
        long telegramUserId,
        int count,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id, telegram_user_id, type, amount, currency,
                category, description, transaction_date, source_type, created_at
            FROM transactions
            WHERE telegram_user_id = @TelegramUserId
            ORDER BY transaction_date DESC, id DESC
            LIMIT @Count;
            """;

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(
            sql,
            new { TelegramUserId = telegramUserId, Count = Math.Clamp(count, 1, 50) },
            cancellationToken: cancellationToken);

        IEnumerable<Transaction> rows = await connection.QueryAsync<Transaction>(command);
        return rows.AsList();
    }

    public async Task<IReadOnlyList<Transaction>> GetAllByUserAsync(
        long telegramUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id, telegram_user_id, type, amount, currency,
                category, description, transaction_date, source_type, created_at
            FROM transactions
            WHERE telegram_user_id = @TelegramUserId
            ORDER BY transaction_date DESC, id DESC;
            """;

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(
            sql,
            new { TelegramUserId = telegramUserId },
            cancellationToken: cancellationToken);

        IEnumerable<Transaction> rows = await connection.QueryAsync<Transaction>(command);
        return rows.AsList();
    }

    public async Task<bool> DeleteByIdAsync(
        long telegramUserId,
        long transactionId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM transactions
            WHERE id = @TransactionId
              AND telegram_user_id = @TelegramUserId;
            """;

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(
            sql,
            new { TransactionId = transactionId, TelegramUserId = telegramUserId },
            cancellationToken: cancellationToken);

        int affectedRows = await connection.ExecuteAsync(command);
        return affectedRows > 0;
    }
}