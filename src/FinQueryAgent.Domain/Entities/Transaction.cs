using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.Domain.Entities;

public sealed class Transaction
{
    public const int MaxDescriptionLength = 255;

    public static IReadOnlyList<string> AllowedCurrencies { get; } = ["TRY", "USD", "EUR"];

    public long Id { get; init; }
    public long TelegramUserId { get; init; }
    public TransactionType Type { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "TRY";
    public string Category { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public DateOnly TransactionDate { get; init; }
    public TransactionSource SourceType { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    public static Result<Transaction> Create(
        long telegramUserId,
        TransactionType type,
        decimal amount,
        string? currency,
        string? category,
        string? description,
        DateOnly transactionDate,
        TransactionSource sourceType,
        DateTimeOffset? createdAt = null)
    {
        if (telegramUserId <= 0)
        {
            return Result<Transaction>.Failure("Telegram kullanıcı kimliği sıfırdan büyük olmalıdır.");
        }

        if (!Enum.IsDefined(type))
        {
            return Result<Transaction>.Failure("Geçersiz işlem tipi.");
        }

        if (amount <= 0)
        {
            return Result<Transaction>.Failure("İşlem tutarı sıfırdan büyük olmalıdır.");
        }

        string normalizedCurrency = string.IsNullOrWhiteSpace(currency)
            ? "TRY"
            : currency.Trim().ToUpperInvariant();

        if (!AllowedCurrencies.Contains(normalizedCurrency))
        {
            return Result<Transaction>.Failure(
                $"Desteklenmeyen para birimi: '{normalizedCurrency}'. İzin verilenler: {string.Join(", ", AllowedCurrencies)}.");
        }

        if (!TransactionCategories.TryNormalize(category, type, out string normalizedCategory))
        {
            return Result<Transaction>.Failure(
                $"'{category}' değeri '{type}' işlemi için geçerli bir kategori değil.");
        }

        string normalizedDescription = (description ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedDescription))
        {
            return Result<Transaction>.Failure("İşlem açıklaması boş olamaz.");
        }

        if (normalizedDescription.Length > MaxDescriptionLength)
        {
            return Result<Transaction>.Failure(
                $"Açıklama en fazla {MaxDescriptionLength} karakter olabilir.");
        }

        if (!Enum.IsDefined(sourceType))
        {
            return Result<Transaction>.Failure("Geçersiz işlem kaynağı.");
        }

        Transaction transaction = new()
        {
            TelegramUserId = telegramUserId,
            Type = type,
            Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero),
            Currency = normalizedCurrency,
            Category = normalizedCategory,
            Description = normalizedDescription,
            TransactionDate = transactionDate,
            SourceType = sourceType,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow
        };

        return Result<Transaction>.Success(transaction);
    }
}