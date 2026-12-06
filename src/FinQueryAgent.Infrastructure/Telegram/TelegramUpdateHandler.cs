using System.Globalization;
using System.Text;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Application.Security;
using FinQueryAgent.Application.Services;
using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace FinQueryAgent.Infrastructure.Telegram;

public sealed class TelegramUpdateHandler : IUpdateHandler
{
    private const long MaxMediaSizeBytes = 5 * 1024 * 1024; // 5 MB
    private const int MaxVoiceDurationSeconds = 60;
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TelegramOptions _options;
    private readonly ILogger<TelegramUpdateHandler> _logger;

    public TelegramUpdateHandler(
        IServiceScopeFactory scopeFactory,
        IOptions<TelegramOptions> options,
        ILogger<TelegramUpdateHandler> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task HandleUpdateAsync(
        ITelegramBotClient botClient,
        Update update,
        CancellationToken cancellationToken)
    {
        if (update.CallbackQuery is { } callbackQuery)
        {
            await HandleCallbackQueryAsync(botClient, callbackQuery, cancellationToken);
            return;
        }

        if (update.Message is not { } message || message.From is not { } sender)
        {
            return;
        }

        long userId = sender.Id;
        long chatId = message.Chat.Id;

        if (!_options.IsUserAllowed(userId))
        {
            _logger.LogWarning("Yetkisiz Telegram erişimi engellendi. UserId: {UserId}", userId);
            await botClient.SendMessage(
                chatId,
                "⛔ Bu bot şu anda yalnızca yetkili kullanıcılara açıktır.",
                cancellationToken: cancellationToken);
            return;
        }

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

            // 1. Fiş fotoğrafı (Vision)
            if (TryGetReceiptFileInfo(message, out string imageFileId, out string imageMimeType, out long? imageFileSize))
            {
                if (!await CheckRateLimitAsync(botClient, chatId, userId, scope.ServiceProvider, cancellationToken))
                {
                    return;
                }

                await HandleReceiptImageAsync(
                    botClient, chatId, userId, imageFileId, imageMimeType, imageFileSize, message.Caption, scope.ServiceProvider, cancellationToken);
                return;
            }

            // 2. Sesli mesaj veya ses dosyası (Audio Multimodal)
            if (TryGetVoiceFileInfo(message, out string audioFileId, out string audioMimeType, out long? audioFileSize, out int audioDuration))
            {
                if (!await CheckRateLimitAsync(botClient, chatId, userId, scope.ServiceProvider, cancellationToken))
                {
                    return;
                }

                await HandleVoiceNoteAsync(
                    botClient, chatId, userId, audioFileId, audioMimeType, audioFileSize, audioDuration, scope.ServiceProvider, cancellationToken);
                return;
            }

            if (string.IsNullOrWhiteSpace(message.Text))
            {
                await botClient.SendMessage(
                    chatId,
                    "ℹ️ Lütfen metin mesajı, sesli mesaj veya fiş fotoğrafı gönder. Yardım için /help yazabilirsin.",
                    cancellationToken: cancellationToken);
                return;
            }

            string text = message.Text.Trim();
            _logger.LogInformation("Telegram mesajı alındı. UserId: {UserId}, Length: {Length}", userId, text.Length);

            ITransactionRepository repository = scope.ServiceProvider.GetRequiredService<ITransactionRepository>();

            if (text.StartsWith("/start", StringComparison.OrdinalIgnoreCase))
            {
                await SendStartMessageAsync(botClient, chatId, userId, cancellationToken);
                return;
            }

            if (text.StartsWith("/help", StringComparison.OrdinalIgnoreCase))
            {
                await SendHelpMessageAsync(botClient, chatId, cancellationToken);
                return;
            }

            if (text.StartsWith("/son", StringComparison.OrdinalIgnoreCase))
            {
                await HandleRecentCommandAsync(botClient, chatId, userId, repository, cancellationToken);
                return;
            }

            if (text.StartsWith("/sil", StringComparison.OrdinalIgnoreCase))
            {
                await HandleDeleteCommandAsync(botClient, chatId, userId, text, repository, cancellationToken);
                return;
            }

            if (text.StartsWith("/export", StringComparison.OrdinalIgnoreCase))
            {
                await HandleExportCommandAsync(botClient, chatId, userId, repository, scope.ServiceProvider, cancellationToken);
                return;
            }

            // 3. Serbest metin -> Hız Sınırı -> Intent Router -> İlgili AI Ajan Akışı
            if (!await CheckRateLimitAsync(botClient, chatId, userId, scope.ServiceProvider, cancellationToken))
            {
                return;
            }

            await botClient.SendChatAction(chatId, ChatAction.Typing, cancellationToken: cancellationToken);

            IntentRoutingService routingService =
                scope.ServiceProvider.GetRequiredService<IntentRoutingService>();

            UserIntent intent = await routingService.ClassifyAsync(text, cancellationToken);

            switch (intent)
            {
                case UserIntent.AddTransaction:
                {
                    TransactionExtractionService extractionService =
                        scope.ServiceProvider.GetRequiredService<TransactionExtractionService>();

                    Result<IReadOnlyList<Transaction>> extraction = await extractionService.ExtractFromTextAsync(
                        userId,
                        text,
                        cancellationToken);

                    await SendDraftOrErrorAsync(botClient, chatId, extraction, scope.ServiceProvider, cancellationToken);
                    break;
                }

                case UserIntent.QueryData:
                {
                    TextToSqlService textToSqlService =
                        scope.ServiceProvider.GetRequiredService<TextToSqlService>();

                    Result<string> answer = await textToSqlService.AnswerQuestionAsync(
                        userId,
                        text,
                        cancellationToken);

                    string replyText = answer.IsSuccess
                        ? $"📊 {answer.Value}"
                        : answer.Error!;

                    await botClient.SendMessage(chatId, replyText, cancellationToken: cancellationToken);
                    break;
                }

                default:
                    await SendHelpMessageAsync(botClient, chatId, cancellationToken);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Telegram mesajı işlenirken beklenmeyen hata oluştu. UserId: {UserId}", userId);
            await botClient.SendMessage(
                chatId,
                "⚠️ İşlem sırasında beklenmeyen bir hata oluştu. Lütfen biraz sonra tekrar dene.",
                cancellationToken: cancellationToken);
        }
    }

    public Task HandleErrorAsync(
        ITelegramBotClient botClient,
        Exception exception,
        HandleErrorSource source,
        CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Telegram polling hatası. Kaynak: {Source}", source);
        return Task.CompletedTask;
    }

    private async Task<bool> CheckRateLimitAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        UserRateLimiter rateLimiter = serviceProvider.GetRequiredService<UserRateLimiter>();
        RateLimitDecision decision = rateLimiter.TryAcquire(userId);

        if (decision.IsAllowed)
        {
            return true;
        }

        _logger.LogWarning(
            "Rate limit aşıldı. UserId: {UserId}, RetryAfterSeconds: {RetryAfter}",
            userId,
            decision.RetryAfterSeconds);

        await botClient.SendMessage(
            chatId,
            $"⏳ Çok hızlı AI isteği gönderiyorsun. Lütfen {decision.RetryAfterSeconds} saniye sonra tekrar dene.",
            cancellationToken: cancellationToken);
        return false;
    }

    private static async Task HandleExportCommandAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        ITransactionRepository repository,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Transaction> transactions = await repository.GetAllByUserAsync(userId, cancellationToken);
        if (transactions.Count == 0)
        {
            await botClient.SendMessage(
                chatId,
                "📭 Dışa aktarılacak kayıt bulunamadı.",
                cancellationToken: cancellationToken);
            return;
        }

        CsvExportService csvExportService = serviceProvider.GetRequiredService<CsvExportService>();
        IClock clock = serviceProvider.GetRequiredService<IClock>();

        byte[] csvBytes = csvExportService.ExportTransactions(transactions);
        string fileName = $"finquery_export_{clock.TodayInTurkey:yyyy-MM-dd}.csv";

        await using MemoryStream stream = new(csvBytes);
        await botClient.SendDocument(
            chatId: chatId,
            document: InputFile.FromStream(stream, fileName),
            caption: $"📦 Toplam {transactions.Count} kaydın Excel uyumlu CSV olarak dışa aktarıldı.",
            cancellationToken: cancellationToken);
    }

    private async Task HandleReceiptImageAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        string fileId,
        string mimeType,
        long? fileSize,
        string? caption,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        if (fileSize is > MaxMediaSizeBytes)
        {
            await botClient.SendMessage(
                chatId,
                "⚠️ Fiş fotoğrafı çok büyük (en fazla 5 MB desteklenir). Lütfen normal fotoğraf olarak tekrar gönder.",
                cancellationToken: cancellationToken);
            return;
        }

        _logger.LogInformation(
            "Fiş fotoğrafı alındı. UserId: {UserId}, MimeType: {MimeType}, Size: {Size}",
            userId,
            mimeType,
            fileSize);

        await botClient.SendChatAction(chatId, ChatAction.Typing, cancellationToken: cancellationToken);

        await using MemoryStream memoryStream = new();
        await botClient.GetInfoAndDownloadFile(fileId, memoryStream, cancellationToken);
        byte[] imageBytes = memoryStream.ToArray();

        if (imageBytes.Length > MaxMediaSizeBytes)
        {
            await botClient.SendMessage(
                chatId,
                "⚠️ İndirilen görsel 5 MB sınırını aşıyor.",
                cancellationToken: cancellationToken);
            return;
        }

        TransactionExtractionService extractionService =
            serviceProvider.GetRequiredService<TransactionExtractionService>();

        Result<IReadOnlyList<Transaction>> extraction = await extractionService.ExtractFromReceiptImageAsync(
            userId,
            imageBytes,
            mimeType,
            caption,
            cancellationToken);

        await SendDraftOrErrorAsync(botClient, chatId, extraction, serviceProvider, cancellationToken);
    }

    private async Task HandleVoiceNoteAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        string fileId,
        string mimeType,
        long? fileSize,
        int durationSeconds,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        if (durationSeconds > MaxVoiceDurationSeconds)
        {
            await botClient.SendMessage(
                chatId,
                $"⚠️ Sesli mesaj en fazla {MaxVoiceDurationSeconds} saniye olabilir. Lütfen daha kısa bir ses kaydı gönder.",
                cancellationToken: cancellationToken);
            return;
        }

        if (fileSize is > MaxMediaSizeBytes)
        {
            await botClient.SendMessage(
                chatId,
                "⚠️ Ses dosyası 5 MB sınırını aşıyor.",
                cancellationToken: cancellationToken);
            return;
        }

        _logger.LogInformation(
            "Sesli mesaj alındı. UserId: {UserId}, MimeType: {MimeType}, Duration: {Duration}s, Size: {Size}",
            userId,
            mimeType,
            durationSeconds,
            fileSize);

        await botClient.SendChatAction(chatId, ChatAction.Typing, cancellationToken: cancellationToken);

        await using MemoryStream memoryStream = new();
        await botClient.GetInfoAndDownloadFile(fileId, memoryStream, cancellationToken);
        byte[] audioBytes = memoryStream.ToArray();

        if (audioBytes.Length > MaxMediaSizeBytes)
        {
            await botClient.SendMessage(
                chatId,
                "⚠️ İndirilen ses kaydı 5 MB sınırını aşıyor.",
                cancellationToken: cancellationToken);
            return;
        }

        TransactionExtractionService extractionService =
            serviceProvider.GetRequiredService<TransactionExtractionService>();

        Result<IReadOnlyList<Transaction>> extraction = await extractionService.ExtractFromVoiceNoteAsync(
            userId,
            audioBytes,
            mimeType,
            cancellationToken);

        await SendDraftOrErrorAsync(botClient, chatId, extraction, serviceProvider, cancellationToken);
    }

    private static async Task SendDraftOrErrorAsync(
        ITelegramBotClient botClient,
        long chatId,
        Result<IReadOnlyList<Transaction>> extraction,
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken)
    {
        if (extraction.IsFailure)
        {
            await botClient.SendMessage(
                chatId,
                $"🤔 Anlayamadım: {extraction.Error}",
                cancellationToken: cancellationToken);
            return;
        }

        IReadOnlyList<Transaction> transactions = extraction.Value;
        TransactionConfirmationService confirmationService =
            serviceProvider.GetRequiredService<TransactionConfirmationService>();

        for (int i = 0; i < transactions.Count; i++)
        {
            Transaction tx = transactions[i];
            Guid pendingId = await confirmationService.CreateDraftAsync(tx, chatId, cancellationToken);

            string sourceLabel = tx.SourceType switch
            {
                TransactionSource.ReceiptImage => "📷 Fiş Fotoğrafı",
                TransactionSource.VoiceNote => "🎙️ Sesli Mesaj",
                _ => "✍️ Metin"
            };

            string batchBadge = transactions.Count > 1 ? $" [{i + 1}/{transactions.Count}]" : string.Empty;

            string preview = $"""
                🤖 İşlem Taslağı Hazır{batchBadge} ({sourceLabel})

                {FormatTransactionSummary(tx)}

                Kaydetmek için onayla (15 dk geçerlidir):
                """;

            InlineKeyboardMarkup keyboard = new(
            [
                [
                    InlineKeyboardButton.WithCallbackData("✅ Kaydet", $"confirm:{pendingId}"),
                    InlineKeyboardButton.WithCallbackData("❌ İptal", $"cancel:{pendingId}")
                ]
            ]);

            await botClient.SendMessage(
                chatId,
                preview,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken);
        }
    }

    private async Task HandleCallbackQueryAsync(
        ITelegramBotClient botClient,
        CallbackQuery callbackQuery,
        CancellationToken cancellationToken)
    {
        long userId = callbackQuery.From.Id;

        if (!_options.IsUserAllowed(userId))
        {
            await TryAnswerCallbackQueryAsync(
                botClient, callbackQuery.Id, "⛔ Yetkisiz erişim.", showAlert: true, cancellationToken);
            return;
        }

        string data = callbackQuery.Data ?? string.Empty;
        string[] parts = data.Split(':', 2);
        if (parts.Length != 2 || !Guid.TryParse(parts[1], out Guid pendingId))
        {
            await TryAnswerCallbackQueryAsync(
                botClient, callbackQuery.Id, "Geçersiz buton verisi.", showAlert: false, cancellationToken);
            return;
        }

        string action = parts[0];

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            TransactionConfirmationService confirmationService =
                scope.ServiceProvider.GetRequiredService<TransactionConfirmationService>();

            string updatedMessageText;
            string toastText;

            if (string.Equals(action, "confirm", StringComparison.Ordinal))
            {
                Result<Transaction> result = await confirmationService.ConfirmAsync(userId, pendingId, cancellationToken);
                if (result.IsSuccess)
                {
                    Transaction saved = result.Value;
                    toastText = "Kaydedildi!";
                    updatedMessageText = $"""
                        ✅ Kaydedildi (#{saved.Id})

                        {FormatTransactionSummary(saved)}
                        """;
                }
                else
                {
                    toastText = "Onaylanamadı";
                    updatedMessageText = $"⚠️ {result.Error}";
                }
            }
            else if (string.Equals(action, "cancel", StringComparison.Ordinal))
            {
                Result result = await confirmationService.CancelAsync(userId, pendingId, cancellationToken);
                toastText = result.IsSuccess ? "İptal edildi" : "İşlem yapılamadı";
                updatedMessageText = result.IsSuccess
                    ? "❌ İşlem iptal edildi, veritabanına kaydedilmedi."
                    : $"⚠️ {result.Error}";
            }
            else
            {
                await TryAnswerCallbackQueryAsync(
                    botClient, callbackQuery.Id, null, showAlert: false, cancellationToken);
                return;
            }

            if (callbackQuery.Message is { } callbackMessage)
            {
                await botClient.EditMessageText(
                    chatId: callbackMessage.Chat.Id,
                    messageId: callbackMessage.Id,
                    text: updatedMessageText,
                    cancellationToken: cancellationToken);
            }

            await TryAnswerCallbackQueryAsync(
                botClient, callbackQuery.Id, toastText, showAlert: false, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CallbackQuery işlenirken hata oluştu. UserId: {UserId}", userId);
            await TryAnswerCallbackQueryAsync(
                botClient, callbackQuery.Id, "⚠️ Bir hata oluştu.", showAlert: true, cancellationToken);
        }
    }

    private async Task TryAnswerCallbackQueryAsync(
        ITelegramBotClient botClient,
        string callbackQueryId,
        string? text,
        bool showAlert,
        CancellationToken cancellationToken)
    {
        try
        {
            await botClient.AnswerCallbackQuery(
                callbackQueryId,
                text: text,
                showAlert: showAlert,
                cancellationToken: cancellationToken);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 400)
        {
            _logger.LogWarning(
                "CallbackQuery yanıt süresi dolmuş (zararsız 400): {Message}",
                ex.Message);
        }
    }

    private static bool TryGetReceiptFileInfo(
        Message message,
        out string fileId,
        out string mimeType,
        out long? fileSize)
    {
        if (message.Photo is { Length: > 0 } photos)
        {
            PhotoSize highestRes = photos[^1];
            fileId = highestRes.FileId;
            mimeType = "image/jpeg";
            fileSize = highestRes.FileSize;
            return true;
        }

        if (message.Document is { MimeType: { } docMime } doc &&
            docMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            fileId = doc.FileId;
            mimeType = docMime;
            fileSize = doc.FileSize;
            return true;
        }

        fileId = string.Empty;
        mimeType = string.Empty;
        fileSize = null;
        return false;
    }

    private static bool TryGetVoiceFileInfo(
        Message message,
        out string fileId,
        out string mimeType,
        out long? fileSize,
        out int durationSeconds)
    {
        if (message.Voice is { } voice)
        {
            fileId = voice.FileId;
            mimeType = string.IsNullOrWhiteSpace(voice.MimeType) ? "audio/ogg" : voice.MimeType;
            fileSize = voice.FileSize;
            durationSeconds = voice.Duration;
            return true;
        }

        if (message.Audio is { } audio)
        {
            fileId = audio.FileId;
            mimeType = string.IsNullOrWhiteSpace(audio.MimeType) ? "audio/mpeg" : audio.MimeType;
            fileSize = audio.FileSize;
            durationSeconds = audio.Duration;
            return true;
        }

        fileId = string.Empty;
        mimeType = string.Empty;
        fileSize = null;
        durationSeconds = 0;
        return false;
    }

    private static string FormatTransactionSummary(Transaction tx)
    {
        string typeLabel = tx.Type == TransactionType.Income ? "🟢 Gelir" : "🔴 Gider";
        string amountText = tx.Amount.ToString("N2", TurkishCulture);
        string dateText = tx.TransactionDate.ToString("dd.MM.yyyy", TurkishCulture);

        return $"""
            • Tip: {typeLabel}
            • Tutar: {amountText} {tx.Currency}
            • Kategori: {tx.Category}
            • Tarih: {dateText}
            • Açıklama: {tx.Description}
            """;
    }

    private static Task SendStartMessageAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        CancellationToken cancellationToken)
    {
        string reply = $"""
            👋 FinQuery Agent'a hoş geldin!

            🆔 Telegram Kullanıcı ID'n: {userId}

            Neler yapabilirsin?
            • ✍️ Harcama/gelir ekle: "Az önce Migros'tan 420 TL verdim"
            • 🎙️ Sesli mesaj gönder: Konuş, AI dinleyip kayda hazırlasın
            • 📷 Fiş fotoğrafı gönder: Gemini Vision otomatik okur
            • 📊 Doğal dille sor (Text-to-SQL): "Bu ay kategoriye göre toplam kaç TL harcadım?"
            • /son — Son 5 kaydını listele
            • /sil <id> — Sana ait bir kaydı sil
            • /export — Tüm kayıtlarını CSV yedeği olarak indir
            • /help — Yardım menüsü
            """;

        return botClient.SendMessage(chatId, reply, cancellationToken: cancellationToken);
    }

    private static Task SendHelpMessageAsync(
        ITelegramBotClient botClient,
        long chatId,
        CancellationToken cancellationToken)
    {
        const string reply = """
            📖 FinQuery Agent Yardım

            • ✍️ Metinle kayıt ekle: "Dün kahveye 140 TL verdim"
            • 🎙️ Sesli mesaj at: Mikrofonla konuş (max 60 sn), ✅ Kaydet butonuna bas
            • 📷 Fiş gönder: Fotoğraf at, ✅ Kaydet butonuna bas
            • 📊 Soru sor: "Toplam kaç TL harcadım?", "En pahalı harcamam hangisi?"
            • /son — Son 5 finansal kaydını getirir
            • /sil <id> — Belirtilen ID'li kaydını siler (ör. /sil 3)
            • /export — Tüm kayıtlarını Excel uyumlu CSV olarak gönderir
            • /help — Bu yardım mesajını gösterir
            """;

        return botClient.SendMessage(chatId, reply, cancellationToken: cancellationToken);
    }

    private static async Task HandleRecentCommandAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        ITransactionRepository repository,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Transaction> items = await repository.GetRecentAsync(userId, 5, cancellationToken);

        if (items.Count == 0)
        {
            await botClient.SendMessage(
                chatId,
                "📭 Henüz kayıtlı bir gelir veya giderin bulunmuyor.",
                cancellationToken: cancellationToken);
            return;
        }

        StringBuilder sb = new();
        sb.AppendLine("🧾 Son Kayıtların:");
        sb.AppendLine();

        foreach (Transaction tx in items)
        {
            string icon = tx.Type == TransactionType.Income ? "🟢" : "🔴";
            string sign = tx.Type == TransactionType.Income ? "+" : "-";
            string amountText = tx.Amount.ToString("N2", TurkishCulture);
            string dateText = tx.TransactionDate.ToString("dd.MM.yyyy", TurkishCulture);

            sb.AppendLine($"{icon} #{tx.Id} | {sign}{amountText} {tx.Currency} | {tx.Category}");
            sb.AppendLine($"   {tx.Description} ({dateText})");
        }

        await botClient.SendMessage(chatId, sb.ToString().TrimEnd(), cancellationToken: cancellationToken);
    }

    private static async Task HandleDeleteCommandAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        string text,
        ITransactionRepository repository,
        CancellationToken cancellationToken)
    {
        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !long.TryParse(parts[1], out long transactionId) || transactionId <= 0)
        {
            await botClient.SendMessage(
                chatId,
                "ℹ️ Kullanım: /sil <kayıt_id>  (Örnek: /sil 3)",
                cancellationToken: cancellationToken);
            return;
        }

        bool deleted = await repository.DeleteByIdAsync(userId, transactionId, cancellationToken);
        string reply = deleted
            ? $"🗑️ #{transactionId} numaralı kaydın silindi."
            : $"❌ #{transactionId} numaralı sana ait bir kayıt bulunamadı.";

        await botClient.SendMessage(chatId, reply, cancellationToken: cancellationToken);
    }
}