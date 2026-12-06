using FinQueryAgent.Application.Contracts;
using FinQueryAgent.Application.Prompts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace FinQueryAgent.Application.Services;

public sealed class IntentRoutingService
{
    private static readonly ChatOptions RoutingChatOptions = new()
    {
        Temperature = 0.0f
    };

    private readonly IChatClient _chatClient;
    private readonly ILogger<IntentRoutingService> _logger;

    public IntentRoutingService(
        IChatClient chatClient,
        ILogger<IntentRoutingService> logger)
    {
        _chatClient = chatClient;
        _logger = logger;
    }

    public async Task<UserIntent> ClassifyAsync(
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            return UserIntent.GeneralHelp;
        }

        List<ChatMessage> messages =
        [
            new(ChatRole.System, PromptTemplates.BuildIntentRoutingSystemPrompt()),
            new(ChatRole.User, userMessage.Trim())
        ];

        ChatResponse<IntentClassificationDto> response =
            await _chatClient.GetResponseAsync<IntentClassificationDto>(
                messages,
                options: RoutingChatOptions,
                useJsonSchemaResponseFormat: true,
                cancellationToken: cancellationToken);

        if (response.TryGetResult(out IntentClassificationDto? dto) &&
            dto is not null &&
            Enum.TryParse<UserIntent>(dto.Intent, ignoreCase: true, out UserIntent intent) &&
            Enum.IsDefined(intent))
        {
            _logger.LogInformation("Niyet sınıflandırıldı: {Intent}", intent);
            return intent;
        }

        _logger.LogWarning("Niyet sınıflandırılamadı, GeneralHelp varsayılanına düşüldü.");
        return UserIntent.GeneralHelp;
    }
}