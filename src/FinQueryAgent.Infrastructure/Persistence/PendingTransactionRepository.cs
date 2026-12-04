using Dapper;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FinQueryAgent.Infrastructure.Persistence;

public sealed class PendingTransactionRepository : IPendingTransactionRepository
{
    private readonly NpgsqlDataSource _appDataSource;

    public PendingTransactionRepository(
        [FromKeyedServices(DatabaseKeys.App)] NpgsqlDataSource appDataSource)
    {
        _appDataSource = appDataSource;
    }

    public async Task AddAsync(
        PendingTransaction draft,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO pending_transactions
                (id, telegram_user_id, chat_id, payload_json, source_type, status, created_at, expires_at)
            VALUES
                (@Id, @TelegramUserId, @ChatId, CAST(@PayloadJson AS jsonb), @SourceType, @Status, @CreatedAt, @ExpiresAt);
            """;

        var parameters = new
        {
            draft.Id,
            draft.TelegramUserId,
            draft.ChatId,
            draft.PayloadJson,
            SourceType = draft.SourceType.ToString(),
            Status = draft.Status.ToString(),
            draft.CreatedAt,
            draft.ExpiresAt
        };

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(sql, parameters, cancellationToken: cancellationToken);
        await connection.ExecuteAsync(command);
    }

    public async Task<PendingTransaction?> GetByIdForUserAsync(
        Guid pendingId,
        long telegramUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                id,
                telegram_user_id,
                chat_id,
                payload_json::text AS payload_json,
                source_type,
                status,
                created_at,
                expires_at
            FROM pending_transactions
            WHERE id = @PendingId
              AND telegram_user_id = @TelegramUserId;
            """;

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(
            sql,
            new { PendingId = pendingId, TelegramUserId = telegramUserId },
            cancellationToken: cancellationToken);

        return await connection.QuerySingleOrDefaultAsync<PendingTransaction>(command);
    }

    public async Task<bool> TryTransitionStatusAsync(
        Guid pendingId,
        long telegramUserId,
        PendingStatus expectedCurrentStatus,
        PendingStatus newStatus,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE pending_transactions
            SET status = @NewStatus
            WHERE id = @PendingId
              AND telegram_user_id = @TelegramUserId
              AND status = @ExpectedStatus;
            """;

        var parameters = new
        {
            PendingId = pendingId,
            TelegramUserId = telegramUserId,
            ExpectedStatus = expectedCurrentStatus.ToString(),
            NewStatus = newStatus.ToString()
        };

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(sql, parameters, cancellationToken: cancellationToken);
        int affectedRows = await connection.ExecuteAsync(command);
        return affectedRows == 1;
    }
}