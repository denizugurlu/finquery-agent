using FinQueryAgent.Application.Abstractions;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace FinQueryAgent.Infrastructure.AI;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddAiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(sp =>
        {
            AiOptions options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            return new AiRuntimeInfo(options.Provider, options.ModelId);
        });

        services.AddSingleton<IChatClient>(sp =>
        {
            AiOptions options = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            ILoggerFactory loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            ILogger<RetryChatClient> retryLogger = sp.GetRequiredService<ILogger<RetryChatClient>>();

            IChatClient innerClient = CreateProviderClient(options);

            return innerClient
                .AsBuilder()
                .Use(client => new RetryChatClient(client, retryLogger))
                .UseLogging(loggerFactory)
                .Build(sp);
        });

        return services;
    }

    private static IChatClient CreateProviderClient(AiOptions options)
    {
        if (string.Equals(options.Provider, AiOptions.GeminiProvider, StringComparison.OrdinalIgnoreCase))
        {
            return new Client(apiKey: options.GeminiApiKey!).AsIChatClient(options.ModelId);
        }

        if (string.Equals(options.Provider, AiOptions.OllamaProvider, StringComparison.OrdinalIgnoreCase))
        {
            return new OllamaApiClient(new Uri(options.OllamaEndpoint), options.ModelId);
        }

        throw new InvalidOperationException($"Desteklenmeyen AI sağlayıcısı: '{options.Provider}'.");
    }
}