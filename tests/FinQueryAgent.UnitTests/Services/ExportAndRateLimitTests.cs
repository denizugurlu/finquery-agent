using System.Text;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Security;
using FinQueryAgent.Application.Services;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;

namespace FinQueryAgent.UnitTests.Services;

public sealed class ExportAndRateLimitTests
{
    [Fact]
    public void CsvExportService_IncludesUtf8Bom_EscapesCommasAndNeutralizesFormulas()
    {
        CsvExportService service = new();
        Transaction tx = new()
        {
            Id = 7,
            TelegramUserId = 111,
            Type = TransactionType.Expense,
            Amount = 125.50m,
            Currency = "TRY",
            Category = "Yeme-İçme",
            Description = "=SUM(A1:A5), İstanbul \"Kahve\"",
            TransactionDate = new DateOnly(2026, 12, 6),
            SourceType = TransactionSource.Text,
            CreatedAt = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero)
        };

        byte[] bytes = service.ExportTransactions([tx]);

        // UTF-8 BOM kontrolü (Excel Türkçe desteği)
        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        string csvText = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("Yeme-İçme", csvText);
        Assert.Contains("\"'=SUM(A1:A5), İstanbul \"\"Kahve\"\"\"", csvText);
    }

    [Fact]
    public void UserRateLimiter_EnforcesSlidingWindowPerUser_AndResetsAfterWindow()
    {
        FakeClock clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        UserRateLimiter limiter = new(clock, maxRequests: 2, window: TimeSpan.FromSeconds(60));

        Assert.True(limiter.TryAcquire(111).IsAllowed);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(limiter.TryAcquire(111).IsAllowed);

        // 3. istek aynı kullanıcı için reddedilmeli
        RateLimitDecision blocked = limiter.TryAcquire(111);
        Assert.False(blocked.IsAllowed);
        Assert.True(blocked.RetryAfterSeconds >= 49);

        // Farklı kullanıcı (222) etkilenmemeli
        Assert.True(limiter.TryAcquire(222).IsAllowed);

        // İlk isteğin üzerinden 61 sn geçince tekrar açılmalı
        clock.Advance(TimeSpan.FromSeconds(51));
        Assert.True(limiter.TryAcquire(111).IsAllowed);
    }

    private sealed class FakeClock(DateTimeOffset initialUtcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = initialUtcNow;
        public DateOnly TodayInTurkey => DateOnly.FromDateTime(UtcNow.AddHours(3).DateTime);

        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }
}
