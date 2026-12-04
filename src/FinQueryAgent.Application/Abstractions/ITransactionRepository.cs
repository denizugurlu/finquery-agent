using FinQueryAgent.Domain.Entities;

namespace FinQueryAgent.Application.Abstractions;

public interface ITransactionRepository
{
    Task<long> AddAsync(Transaction transaction, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Transaction>> GetRecentAsync(
        long telegramUserId,
        int count,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Transaction>> GetAllByUserAsync(
        long telegramUserId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteByIdAsync(
        long telegramUserId,
        long transactionId,
        CancellationToken cancellationToken = default);
}