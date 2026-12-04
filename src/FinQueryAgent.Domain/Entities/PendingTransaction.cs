using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Domain.Entities;

public sealed class PendingTransaction
{
    public Guid Id { get; init; }
    public long TelegramUserId { get; init; }
    public long ChatId { get; init; }
    public string PayloadJson { get; init; } = string.Empty;
    public TransactionSource SourceType { get; init; }
    public PendingStatus Status { get; init; } = PendingStatus.Pending;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }

    public bool IsExpired(DateTimeOffset utcNow) => utcNow >= ExpiresAt;
}