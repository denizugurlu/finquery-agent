using Dapper;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FinQueryAgent.Infrastructure.Persistence;

public sealed class QueryLogRepository : IQueryLogRepository
{
    private readonly NpgsqlDataSource _appDataSource;

    public QueryLogRepository(
        [FromKeyedServices(DatabaseKeys.App)] NpgsqlDataSource appDataSource)
    {
        _appDataSource = appDataSource;
    }

    public async Task AddAsync(QueryLog log, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO query_logs
                (telegram_user_id, user_question, generated_sql, status, error_detail,
                 retry_count, execution_ms, ai_provider, model_name, created_at)
            VALUES
                (@TelegramUserId, @UserQuestion, @GeneratedSql, @Status, @ErrorDetail,
                 @RetryCount, @ExecutionMs, @AiProvider, @ModelName, @CreatedAt);
            """;

        var parameters = new
        {
            log.TelegramUserId,
            log.UserQuestion,
            log.GeneratedSql,
            Status = log.Status.ToString(),
            log.ErrorDetail,
            log.RetryCount,
            log.ExecutionMs,
            log.AiProvider,
            log.ModelName,
            log.CreatedAt
        };

        await using NpgsqlConnection connection = await _appDataSource.OpenConnectionAsync(cancellationToken);
        CommandDefinition command = new(sql, parameters, cancellationToken: cancellationToken);
        await connection.ExecuteAsync(command);
    }
}