using System.Diagnostics;
using System.Text.Json;
using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Application.Prompts;
using FinQueryAgent.Application.Security;
using FinQueryAgent.Domain.Common;
using FinQueryAgent.Domain.Entities;
using FinQueryAgent.Domain.Enums;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace FinQueryAgent.Application.Services;

public sealed class TextToSqlService
{
    private const int MaxSelfCorrectionRetries = 2;

    private static readonly ChatOptions SqlGenerationOptions = new() { Temperature = 0.0f };
    private static readonly ChatOptions SummaryOptions = new() { Temperature = 0.2f };

    private readonly IChatClient _chatClient;
    private readonly SqlSafetyValidator _sqlValidator;
    private readonly IReadOnlySqlExecutor _sqlExecutor;
    private readonly IQueryLogRepository _queryLogRepository;
    private readonly IClock _clock;
    private readonly AiRuntimeInfo _aiInfo;
    private readonly ILogger<TextToSqlService> _logger;

    public TextToSqlService(
        IChatClient chatClient,
        SqlSafetyValidator sqlValidator,
        IReadOnlySqlExecutor sqlExecutor,
        IQueryLogRepository queryLogRepository,
        IClock clock,
        AiRuntimeInfo aiInfo,
        ILogger<TextToSqlService> logger)
    {
        _chatClient = chatClient;
        _sqlValidator = sqlValidator;
        _sqlExecutor = sqlExecutor;
        _queryLogRepository = queryLogRepository;
        _clock = clock;
        _aiInfo = aiInfo;
        _logger = logger;
    }

    public async Task<Result<string>> AnswerQuestionAsync(
        long telegramUserId,
        string userQuestion,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userQuestion))
        {
            return Result<string>.Failure("Soru boş olamaz.");
        }

        string trimmedQuestion = userQuestion.Trim();
        Stopwatch totalStopwatch = Stopwatch.StartNew();
        DateOnly todayInTurkey = _clock.TodayInTurkey;

        // 1. İlk SQL üretimi
        GeneratedSqlDto? currentDto = await GenerateSqlAsync(
            todayInTurkey,
            trimmedQuestion,
            cancellationToken);

        if (currentDto is null)
        {
            totalStopwatch.Stop();
            await TryWriteAuditLogAsync(
                telegramUserId, trimmedQuestion, null, QueryLogStatus.ExecutionFailed,
                "Model geçerli SQL JSON yanıtı üretemedi.", 0, (int)totalStopwatch.ElapsedMilliseconds, cancellationToken);

            return Result<string>.Failure("Sorunu şu an sorguya çeviremedim. Biraz daha açık sorar mısın?");
        }

        if (!currentDto.CanAnswer || string.IsNullOrWhiteSpace(currentDto.Sql))
        {
            totalStopwatch.Stop();
            string reason = string.IsNullOrWhiteSpace(currentDto.ExplanationIfCannot)
                ? "Bu istek yalnızca salt-okunur kişisel finans sorguları kapsamı dışında olduğu için yanıtlanamadı."
                : currentDto.ExplanationIfCannot.Trim();

            await TryWriteAuditLogAsync(
                telegramUserId, trimmedQuestion, currentDto.Sql, QueryLogStatus.ValidationRejected,
                reason, 0, (int)totalStopwatch.ElapsedMilliseconds, cancellationToken);

            return Result<string>.Failure($"🛡️ {reason}");
        }

        string candidateSql = currentDto.Sql;
        string? lastError = null;

        // 2. Güvenlik Doğrulaması + Salt-Okunur Çalıştırma + Self-Correction Döngüsü (max 2 düzeltme)
        for (int retry = 0; retry <= MaxSelfCorrectionRetries; retry++)
        {
            Result<string> validation = _sqlValidator.ValidateAndSanitize(candidateSql);
            if (validation.IsFailure)
            {
                // Güvenlik filtresi reddiyse ASLA tekrar deneme — derhâl durdur ve logla!
                totalStopwatch.Stop();
                _logger.LogWarning(
                    "Katman 1 SQL güvenlik filtresi sorguyu reddetti. UserId: {UserId}, Reason: {Reason}",
                    telegramUserId,
                    validation.Error);

                await TryWriteAuditLogAsync(
                    telegramUserId, trimmedQuestion, candidateSql, QueryLogStatus.ValidationRejected,
                    validation.Error, retry, (int)totalStopwatch.ElapsedMilliseconds, cancellationToken);

                return Result<string>.Failure(
                    $"🛡️ Güvenlik kuralı nedeniyle bu sorgu engellendi: {validation.Error}");
            }

            string safeSql = validation.Value;
            Result<SqlQueryExecutionResult> execution = await _sqlExecutor.ExecuteSelectAsync(
                telegramUserId,
                safeSql,
                cancellationToken);

            if (execution.IsSuccess)
            {
                string summary = await SummarizeResultAsync(
                    trimmedQuestion,
                    execution.Value,
                    cancellationToken);

                totalStopwatch.Stop();
                await TryWriteAuditLogAsync(
                    telegramUserId, trimmedQuestion, safeSql, QueryLogStatus.Success,
                    null, retry, (int)totalStopwatch.ElapsedMilliseconds, cancellationToken);

                return Result<string>.Success(summary);
            }

            lastError = execution.Error;
            if (retry == MaxSelfCorrectionRetries)
            {
                break;
            }

            _logger.LogInformation(
                "SQL çalışma hatası nedeniyle Self-Correction başlatılıyor ({NextRetry}/{MaxRetries}). UserId: {UserId}",
                retry + 1,
                MaxSelfCorrectionRetries,
                telegramUserId);

            GeneratedSqlDto? fixedDto = await FixSqlAsync(
                todayInTurkey,
                trimmedQuestion,
                safeSql,
                lastError ?? "Bilinmeyen PostgreSQL hatası",
                cancellationToken);

            if (fixedDto is null || !fixedDto.CanAnswer || string.IsNullOrWhiteSpace(fixedDto.Sql))
            {
                break;
            }

            candidateSql = fixedDto.Sql;
        }

        totalStopwatch.Stop();
        await TryWriteAuditLogAsync(
            telegramUserId, trimmedQuestion, candidateSql, QueryLogStatus.RetryExhausted,
            lastError, MaxSelfCorrectionRetries, (int)totalStopwatch.ElapsedMilliseconds, cancellationToken);

        return Result<string>.Failure(
            "Sorunu veritabanında çalıştırırken teknik bir hata oluştu. Sorunu biraz daha sade ifade ederek tekrar deneyebilirsin.");
    }

    private async Task<GeneratedSqlDto?> GenerateSqlAsync(
        DateOnly todayInTurkey,
        string userQuestion,
        CancellationToken cancellationToken)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildTextToSqlSystemPrompt(todayInTurkey)),
            new(ChatRole.User, userQuestion)
        ];

        ChatResponse<GeneratedSqlDto> response = await _chatClient.GetResponseAsync<GeneratedSqlDto>(
            messages,
            options: SqlGenerationOptions,
            useJsonSchemaResponseFormat: true,
            cancellationToken: cancellationToken);

        return response.TryGetResult(out GeneratedSqlDto? dto) ? dto : null;
    }

    private async Task<GeneratedSqlDto?> FixSqlAsync(
        DateOnly todayInTurkey,
        string userQuestion,
        string failedSql,
        string databaseError,
        CancellationToken cancellationToken)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildTextToSqlSystemPrompt(todayInTurkey)),
            new(ChatRole.User, PromptTemplates.BuildSqlFixUserPrompt(userQuestion, failedSql, databaseError))
        ];

        ChatResponse<GeneratedSqlDto> response = await _chatClient.GetResponseAsync<GeneratedSqlDto>(
            messages,
            options: SqlGenerationOptions,
            useJsonSchemaResponseFormat: true,
            cancellationToken: cancellationToken);

        return response.TryGetResult(out GeneratedSqlDto? dto) ? dto : null;
    }

    private async Task<string> SummarizeResultAsync(
        string userQuestion,
        SqlQueryExecutionResult executionResult,
        CancellationToken cancellationToken)
    {
        string rowsJson = JsonSerializer.Serialize(executionResult.Rows);
        string userPayload = $"""
            Kullanıcı sorusu: {userQuestion}
            Dönen satır sayısı: {executionResult.Rows.Count}
            Sonuç kırpıldı mı: {executionResult.WasTruncated}
            Sorgu sonuçları (JSON):
            {rowsJson}
            """;

        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildSqlSummarySystemPrompt()),
            new(ChatRole.User, userPayload)
        ];

        ChatResponse response = await _chatClient.GetResponseAsync(
            messages,
            options: SummaryOptions,
            cancellationToken: cancellationToken);

        return string.IsNullOrWhiteSpace(response.Text)
            ? "Sorgun çalıştı ancak özet metni üretilemedi."
            : response.Text.Trim();
    }

    private async Task TryWriteAuditLogAsync(
        long telegramUserId,
        string userQuestion,
        string? generatedSql,
        QueryLogStatus status,
        string? errorDetail,
        int retryCount,
        int executionMs,
        CancellationToken cancellationToken)
    {
        try
        {
            QueryLog log = new()
            {
                TelegramUserId = telegramUserId,
                UserQuestion = userQuestion,
                GeneratedSql = generatedSql,
                Status = status,
                ErrorDetail = errorDetail,
                RetryCount = retryCount,
                ExecutionMs = executionMs,
                AiProvider = _aiInfo.Provider,
                ModelName = _aiInfo.ModelName,
                CreatedAt = _clock.UtcNow
            };

            await _queryLogRepository.AddAsync(log, cancellationToken);
        }
        catch (Exception ex)
        {
            // Denetim logu yazılırken hata çıkarsa kullanıcının yanıtını bozmamalı
            _logger.LogError(ex, "query_logs kaydı yazılamadı. UserId: {UserId}", telegramUserId);
        }
    }
}