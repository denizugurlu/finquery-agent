using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Domain.Entities;

public sealed class QueryLog
{
    public long Id { get; init; }
    public long TelegramUserId { get; init; }
    public string UserQuestion { get; init; } = string.Empty;
    public string? GeneratedSql { get; init; }
    public QueryLogStatus Status { get; init; }
    public string? ErrorDetail { get; init; }
    public int RetryCount { get; init; }
    public int ExecutionMs { get; init; }
    public string AiProvider { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
}