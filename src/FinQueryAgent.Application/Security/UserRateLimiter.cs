using System.Collections.Concurrent;
using FinQueryAgent.Application.Abstractions;

namespace FinQueryAgent.Application.Security;

public sealed record RateLimitDecision(bool IsAllowed, int RetryAfterSeconds);

public sealed class UserRateLimiter
{
    private readonly IClock _clock;
    private readonly int _maxRequests;
    private readonly TimeSpan _window;
    private readonly ConcurrentDictionary<long, Queue<DateTimeOffset>> _userRequests = new();

    public UserRateLimiter(
        IClock clock,
        int maxRequests = 10,
        TimeSpan? window = null)
    {
        if (maxRequests <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRequests), "İstek limiti pozitif olmalıdır.");
        }

        _clock = clock;
        _maxRequests = maxRequests;
        _window = window ?? TimeSpan.FromMinutes(1);
    }

    public RateLimitDecision TryAcquire(long telegramUserId)
    {
        DateTimeOffset now = _clock.UtcNow;
        DateTimeOffset windowStart = now - _window;

        Queue<DateTimeOffset> timestamps = _userRequests.GetOrAdd(telegramUserId, _ => new Queue<DateTimeOffset>());

        lock (timestamps)
        {
            while (timestamps.Count > 0 && timestamps.Peek() <= windowStart)
            {
                timestamps.Dequeue();
            }

            if (timestamps.Count >= _maxRequests)
            {
                DateTimeOffset oldest = timestamps.Peek();
                TimeSpan remaining = (oldest + _window) - now;
                int retryAfter = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
                return new RateLimitDecision(false, retryAfter);
            }

            timestamps.Enqueue(now);
            return new RateLimitDecision(true, 0);
        }
    }
}
