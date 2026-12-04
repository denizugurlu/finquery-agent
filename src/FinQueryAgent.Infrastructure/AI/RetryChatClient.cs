using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace FinQueryAgent.Infrastructure.AI;

internal sealed class RetryChatClient : DelegatingChatClient
{
    private const int MaxRetries = 3;
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(1);

    private readonly ILogger<RetryChatClient> _logger;

    public RetryChatClient(IChatClient innerClient, ILogger<RetryChatClient> logger)
        : base(innerClient)
    {
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        // IEnumerable birden fazla kez okunacağı için (retry durumunda) listeye sabitle
        IReadOnlyList<ChatMessage> messageList = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();
        Stopwatch stopwatch = Stopwatch.StartNew();

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                ChatResponse response = await base.GetResponseAsync(messageList, options, cancellationToken);
                stopwatch.Stop();

                _logger.LogInformation(
                    "AI isteği tamamlandı. Deneme: {Attempt}, Süre: {ElapsedMs}ms",
                    attempt + 1,
                    stopwatch.ElapsedMilliseconds);

                return response;
            }
            catch (Exception ex) when (attempt < MaxRetries && IsTransient(ex, cancellationToken))
            {
                TimeSpan delay = ComputeBackoffDelay(attempt);

                _logger.LogWarning(
                    ex,
                    "Geçici AI hatası alındı. {DelayMs}ms sonra yeniden denenecek ({NextAttempt}/{MaxAttempts}).",
                    (int)delay.TotalMilliseconds,
                    attempt + 2,
                    MaxRetries + 1);

                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    private static bool IsTransient(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (ex is TimeoutException)
        {
            return true;
        }

        if (ex is HttpRequestException httpEx)
        {
            return httpEx.StatusCode is null
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout;
        }

        string message = ex.Message;
        return message.Contains("429", StringComparison.OrdinalIgnoreCase)
            || message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase)
            || message.Contains("503", StringComparison.OrdinalIgnoreCase)
            || message.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase)
            || message.Contains("overloaded", StringComparison.OrdinalIgnoreCase);
    }

    private static TimeSpan ComputeBackoffDelay(int attempt)
    {
        // Üstel artış: 1s -> 2s -> 4s + 0..350ms rastgele jitter
        double exponentialSeconds = BaseDelay.TotalSeconds * Math.Pow(2, attempt);
        double jitterSeconds = Random.Shared.NextDouble() * 0.35;
        return TimeSpan.FromSeconds(exponentialSeconds + jitterSeconds);
    }
}