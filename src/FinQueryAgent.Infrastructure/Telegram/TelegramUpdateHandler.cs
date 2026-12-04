using System.Globalization;
using System.Text;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Services;
using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace FinQueryAgent.Infrastructure.Telegram;

public sealed class TelegramUpdateHandler : IUpdateHandler
{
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
        if (update.Message is not { } message)
        {
            return;
        }

        if (message.From is not { } sender)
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

        if (string.IsNullOrWhiteSpace(message.Text))
        {
            await botClient.SendMessage(
                chatId,
                "📷 Fiş fotoğrafı desteği bir sonraki adımda (Faz 4) aktif olacak. Şimdilik harcamalarını yazarak deneyebilirsin!",
                cancellationToken: cancellationToken);
            return;
        }

        string text = message.Text.Trim();
        _logger.LogInformation("Telegram mesajı alındı. UserId: {UserId}, Length: {Length}", userId, text.Length);

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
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

            // Serbest metin: Gemini/Ollama ile yapılandırılmış finansal veri çıkarımı
            await botClient.SendChatAction(chatId, ChatAction.Typing, cancellationToken: cancellationToken);

            TransactionExtractionService extractionService =
                scope.ServiceProvider.GetRequiredService<TransactionExtractionService>();

            Result<Transaction> extraction = await extractionService.ExtractFromTextAsync(
                userId,
                text,
                cancellationToken);

            if (extraction.IsFailure)
            {
                await botClient.SendMessage(
                    chatId,
                    $"🤔 Anlayamadım: {extraction.Error}",
                    cancellationToken: cancellationToken);
                return;
            }

            Transaction tx = extraction.Value;
            string typeLabel = tx.Type == TransactionType.Income ? "🟢 Gelir" : "🔴 Gider";
            string amountText = tx.Amount.ToString("N2", TurkishCulture);
            string dateText = tx.TransactionDate.ToString("dd.MM.yyyy", TurkishCulture);

            string preview = $"""
                🤖 AI Çıkarımı (Önizleme):

                • Tip: {typeLabel}
                • Tutar: {amountText} {tx.Currency}
                • Kategori: {tx.Category}
                • Tarih: {dateText}
                • Açıklama: {tx.Description}

                (Bir sonraki adımda '✅ Kaydet / ❌ İptal' onay butonlarını ekleyeceğiz!)
                """;

            await botClient.SendMessage(chatId, preview, cancellationToken: cancellationToken);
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

    private static Task SendStartMessageAsync(
        ITelegramBotClient botClient,
        long chatId,
        long userId,
        CancellationToken cancellationToken)
    {
        string reply = $"""
            👋 FinQuery Agent'a hoş geldin!

            🆔 Telegram Kullanıcı ID'n: {userId}

            Hemen deneyebilirsin:
            • "Az önce Migros'tan 420 TL verdim"
            • "Dün freelance işten 5000 TL geldi"
            • /son — Son 5 kaydını listele
            • /sil <id> — Sana ait bir kaydı sil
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

            • Serbest metin yazarak harcama/gelir çıkarımını test edebilirsin.
            • /son — Son 5 finansal kaydını getirir
            • /sil <id> — Belirtilen ID'li kaydını siler (ör. /sil 3)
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