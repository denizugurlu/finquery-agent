using System.Globalization;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Application.Prompts;
using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace FinQueryAgent.Application.Services;

public sealed class TransactionExtractionService
{
    private const int MaxItemsPerMessage = 10;

    private static readonly ChatOptions ExtractionChatOptions = new()
    {
        Temperature = 0.0f
    };

    private readonly IChatClient _chatClient;
    private readonly IClock _clock;
    private readonly ILogger<TransactionExtractionService> _logger;

    public TransactionExtractionService(
        IChatClient chatClient,
        IClock clock,
        ILogger<TransactionExtractionService> logger)
    {
        _chatClient = chatClient;
        _clock = clock;
        _logger = logger;
    }

    public Task<Result<IReadOnlyList<Transaction>>> ExtractFromTextAsync(
        long telegramUserId,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            return Task.FromResult(Result<IReadOnlyList<Transaction>>.Failure("İşlenecek metin boş olamaz."));
        }

        DateOnly today = _clock.TodayInTurkey;
        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildTransactionExtractionSystemPrompt(today)),
            new(ChatRole.User, userMessage.Trim())
        ];

        return ExecuteExtractionAsync(telegramUserId, messages, TransactionSource.Text, today, cancellationToken);
    }

    public Task<Result<IReadOnlyList<Transaction>>> ExtractFromReceiptImageAsync(
        long telegramUserId,
        byte[] imageBytes,
        string mimeType,
        string? caption,
        CancellationToken cancellationToken = default)
    {
        if (imageBytes.Length == 0)
        {
            return Task.FromResult(Result<IReadOnlyList<Transaction>>.Failure("Gönderilen görsel boş görünüyor."));
        }

        DateOnly today = _clock.TodayInTurkey;

        string userPrompt = string.IsNullOrWhiteSpace(caption)
            ? "Bu fiş fotoğrafındaki gelir/gider bilgisini çıkar."
            : $"Bu fiş fotoğrafındaki gelir/gider bilgisini çıkar. Kullanıcının ek notu: {caption.Trim()}";

        ChatMessage userMessage = new(
            ChatRole.User,
            [
                new TextContent(userPrompt),
                new DataContent(imageBytes, mimeType)
            ]);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildTransactionExtractionSystemPrompt(today)),
            userMessage
        ];

        return ExecuteExtractionAsync(telegramUserId, messages, TransactionSource.ReceiptImage, today, cancellationToken);
    }

    public Task<Result<IReadOnlyList<Transaction>>> ExtractFromVoiceNoteAsync(
        long telegramUserId,
        byte[] audioBytes,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        if (audioBytes.Length == 0)
        {
            return Task.FromResult(Result<IReadOnlyList<Transaction>>.Failure("Gönderilen ses kaydı boş görünüyor."));
        }

        DateOnly today = _clock.TodayInTurkey;

        ChatMessage userMessage = new(
            ChatRole.User,
            [
                new TextContent("Bu Türkçe sesli mesajı dinle ve içindeki tüm gelir/gider işlemlerini yapılandırılmış JSON listesi olarak çıkar."),
                new DataContent(audioBytes, mimeType)
            ]);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildTransactionExtractionSystemPrompt(today)),
            userMessage
        ];

        return ExecuteExtractionAsync(telegramUserId, messages, TransactionSource.VoiceNote, today, cancellationToken);
    }

    private async Task<Result<IReadOnlyList<Transaction>>> ExecuteExtractionAsync(
        long telegramUserId,
        IReadOnlyList<ChatMessage> messages,
        TransactionSource source,
        DateOnly todayInTurkey,
        CancellationToken cancellationToken)
    {
        ChatResponse<ExtractedTransactionBatchDto> response =
            await _chatClient.GetResponseAsync<ExtractedTransactionBatchDto>(
                messages,
                options: ExtractionChatOptions,
                useJsonSchemaResponseFormat: true,
                cancellationToken: cancellationToken);

        if (!response.TryGetResult(out ExtractedTransactionBatchDto? batch) || batch is null)
        {
            _logger.LogWarning(
                "AI yapılandırılmış JSON döndüremedi. UserId: {UserId}, Source: {Source}",
                telegramUserId,
                source);
            return Result<IReadOnlyList<Transaction>>.Failure(
                "Mesajından tutar ve işlem bilgisi çıkarılamadı. Örnek: 'Markete 420 TL verdim'.");
        }

        return MapAndValidateBatch(telegramUserId, batch, source, todayInTurkey);
    }

    private Result<IReadOnlyList<Transaction>> MapAndValidateBatch(
        long telegramUserId,
        ExtractedTransactionBatchDto batch,
        TransactionSource source,
        DateOnly todayInTurkey)
    {
        if (!batch.IsReadable || batch.Transactions.Count == 0)
        {
            string reason = string.IsNullOrWhiteSpace(batch.UnreadableReason)
                ? "Mesajda geçerli bir gelir veya gider tutarı bulunamadı."
                : batch.UnreadableReason.Trim();
            return Result<IReadOnlyList<Transaction>>.Failure(reason);
        }

        List<Transaction> validated = [];

        foreach (ExtractedTransactionItemDto item in batch.Transactions.Take(MaxItemsPerMessage))
        {
            Result<Transaction> txResult = MapAndValidateItem(telegramUserId, item, source, todayInTurkey);
            if (txResult.IsSuccess)
            {
                validated.Add(txResult.Value);
            }
            else
            {
                _logger.LogWarning(
                    "Toplu çıkarımda geçersiz öğe atlandı. UserId: {UserId}, Reason: {Reason}",
                    telegramUserId,
                    txResult.Error);
            }
        }

        if (validated.Count == 0)
        {
            return Result<IReadOnlyList<Transaction>>.Failure(
                "Çıkarılan işlemler doğrulama kurallarından geçemedi. Lütfen tutar ve açıklamayı netleştirerek tekrar gönder.");
        }

        return Result<IReadOnlyList<Transaction>>.Success(validated);
    }

    private Result<Transaction> MapAndValidateItem(
        long telegramUserId,
        ExtractedTransactionItemDto dto,
        TransactionSource source,
        DateOnly todayInTurkey)
    {
        if (!Enum.TryParse<TransactionType>(dto.Type, ignoreCase: true, out TransactionType parsedType) ||
            !Enum.IsDefined(parsedType))
        {
            return Result<Transaction>.Failure($"AI geçersiz işlem tipi döndürdü: '{dto.Type}'.");
        }

        DateOnly transactionDate = todayInTurkey;
        if (!string.IsNullOrWhiteSpace(dto.TransactionDate) &&
            DateOnly.TryParseExact(
                dto.TransactionDate.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateOnly parsedDate))
        {
            transactionDate = parsedDate;
        }

        string category = TransactionCategories.TryNormalize(dto.Category, parsedType, out string normalized)
            ? normalized
            : TransactionCategories.GetFallback(parsedType);

        return Transaction.Create(
            telegramUserId: telegramUserId,
            type: parsedType,
            amount: dto.Amount,
            currency: dto.Currency,
            category: category,
            description: dto.Description,
            transactionDate: transactionDate,
            sourceType: source,
            createdAt: _clock.UtcNow);
    }
}
