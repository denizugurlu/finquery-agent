using System.ComponentModel.DataAnnotations;

namespace FinQueryAgent.Infrastructure.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    [Required(ErrorMessage = "Telegram:BotToken ayarı zorunludur (.env dosyasını kontrol et).")]
    public string BotToken { get; init; } = string.Empty;

    public string? AllowedUserIds { get; init; }

    public bool IsUserAllowed(long telegramUserId)
    {
        if (string.IsNullOrWhiteSpace(AllowedUserIds))
        {
            return true;
        }

        string[] parts = AllowedUserIds.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string part in parts)
        {
            if (long.TryParse(part, out long allowedId) && allowedId == telegramUserId)
            {
                return true;
            }
        }

        return false;
    }
}