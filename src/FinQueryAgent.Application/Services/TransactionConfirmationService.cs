using System.Text.Json;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Application.Services;

public sealed class TransactionConfirmationService
{
    private static readonly TimeSpan DraftTtl = TimeSpan.FromMinutes(15);

    private readonly IPendingTransactionRepository _pendingRepository;
    private readonly ITransactionRepository _transactionRepository;
    private readonly IClock _clock;

    public TransactionConfirmationService(
        IPendingTransactionRepository pendingRepository,
        ITransactionRepository transactionRepository,
        IClock clock)
    {
        _pendingRepository = pendingRepository;
        _transactionRepository = transactionRepository;
        _clock = clock;
    }

    public async Task<Guid> CreateDraftAsync(
        Transaction extractedTransaction,
        long chatId,
        CancellationToken cancellationToken = default)
    {
        PendingTransactionPayload payload = new(
            extractedTransaction.Type,
            extractedTransaction.Amount,
            extractedTransaction.Currency,
            extractedTransaction.Category,
            extractedTransaction.Description,
            extractedTransaction.TransactionDate,
            extractedTransaction.SourceType);

        DateTimeOffset now = _clock.UtcNow;
        PendingTransaction draft = new()
        {
            Id = Guid.NewGuid(),
            TelegramUserId = extractedTransaction.TelegramUserId,
            ChatId = chatId,
            PayloadJson = JsonSerializer.Serialize(payload),
            SourceType = extractedTransaction.SourceType,
            Status = PendingStatus.Pending,
            CreatedAt = now,
            ExpiresAt = now.Add(DraftTtl)
        };

        await _pendingRepository.AddAsync(draft, cancellationToken);
        return draft.Id;
    }

    public async Task<Result<Transaction>> ConfirmAsync(
        long telegramUserId,
        Guid pendingId,
        CancellationToken cancellationToken = default)
    {
        PendingTransaction? draft = await _pendingRepository.GetByIdForUserAsync(
            pendingId,
            telegramUserId,
            cancellationToken);

        if (draft is null)
        {
            return Result<Transaction>.Failure("Bu onay kaydı bulunamadı.");
        }

        if (draft.Status != PendingStatus.Pending)
        {
            return Result<Transaction>.Failure("Bu işlem daha önce onaylanmış veya iptal edilmiş.");
        }

        DateTimeOffset now = _clock.UtcNow;
        if (draft.IsExpired(now))
        {
            await _pendingRepository.TryTransitionStatusAsync(
                pendingId,
                telegramUserId,
                PendingStatus.Pending,
                PendingStatus.Expired,
                cancellationToken);

            return Result<Transaction>.Failure("Onay süresi (15 dakika) dolmuş. Lütfen işlemi yeniden gönder.");
        }

        // Çift tıklama (race condition) koruması: yalnızca ilk tıklama 'Confirmed' yapabilir
        bool transitioned = await _pendingRepository.TryTransitionStatusAsync(
            pendingId,
            telegramUserId,
            PendingStatus.Pending,
            PendingStatus.Confirmed,
            cancellationToken);

        if (!transitioned)
        {
            return Result<Transaction>.Failure("Bu işlem zaten işleme alındı.");
        }

        PendingTransactionPayload? payload = JsonSerializer.Deserialize<PendingTransactionPayload>(draft.PayloadJson);
        if (payload is null)
        {
            return Result<Transaction>.Failure("Taslak verisi okunamadı.");
        }

        Result<Transaction> txResult = Transaction.Create(
            telegramUserId: telegramUserId,
            type: payload.Type,
            amount: payload.Amount,
            currency: payload.Currency,
            category: payload.Category,
            description: payload.Description,
            transactionDate: payload.TransactionDate,
            sourceType: payload.SourceType,
            createdAt: now);

        if (txResult.IsFailure)
        {
            return txResult;
        }

        long newId = await _transactionRepository.AddAsync(txResult.Value, cancellationToken);

        Transaction saved = new()
        {
            Id = newId,
            TelegramUserId = txResult.Value.TelegramUserId,
            Type = txResult.Value.Type,
            Amount = txResult.Value.Amount,
            Currency = txResult.Value.Currency,
            Category = txResult.Value.Category,
            Description = txResult.Value.Description,
            TransactionDate = txResult.Value.TransactionDate,
            SourceType = txResult.Value.SourceType,
            CreatedAt = txResult.Value.CreatedAt
        };

        return Result<Transaction>.Success(saved);
    }

    public async Task<Result> CancelAsync(
        long telegramUserId,
        Guid pendingId,
        CancellationToken cancellationToken = default)
    {
        bool cancelled = await _pendingRepository.TryTransitionStatusAsync(
            pendingId,
            telegramUserId,
            PendingStatus.Pending,
            PendingStatus.Cancelled,
            cancellationToken);

        return cancelled
            ? Result.Success()
            : Result.Failure("Bu işlem zaten iptal edilmiş, onaylanmış veya bulunamadı.");
    }

    private sealed record PendingTransactionPayload(
        TransactionType Type,
        decimal Amount,
        string Currency,
        string Category,
        string Description,
        DateOnly TransactionDate,
        TransactionSource SourceType);
}