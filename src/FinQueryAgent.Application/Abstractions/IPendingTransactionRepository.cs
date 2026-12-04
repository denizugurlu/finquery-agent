using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Application.Abstractions;

public interface IPendingTransactionRepository
{
    Task AddAsync(PendingTransaction draft, CancellationToken cancellationToken = default);

    Task<PendingTransaction?> GetByIdForUserAsync(
        Guid pendingId,
        long telegramUserId,
        CancellationToken cancellationToken = default);

    Task<bool> TryTransitionStatusAsync(
        Guid pendingId,
        long telegramUserId,
        PendingStatus expectedCurrentStatus,
        PendingStatus newStatus,
        CancellationToken cancellationToken = default);
}