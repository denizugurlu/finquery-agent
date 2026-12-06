using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Infrastructure.AI;
using FinQueryAgent.Infrastructure.Persistence;
using FinQueryAgent.Infrastructure.Telegram;
using FinQueryAgent.Infrastructure.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Telegram.Bot;
using Telegram.Bot.Polling;

namespace FinQueryAgent.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        DapperConfiguration.Configure();

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<TelegramOptions>()
            .Bind(configuration.GetSection(TelegramOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAiServices(configuration);

        services.AddKeyedSingleton<NpgsqlDataSource>(DatabaseKeys.App, (sp, _) =>
        {
            DatabaseOptions options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            return NpgsqlDataSource.Create(options.AppConnectionString);
        });

        services.AddKeyedSingleton<NpgsqlDataSource>(DatabaseKeys.ReadOnly, (sp, _) =>
        {
            DatabaseOptions options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            return NpgsqlDataSource.Create(options.ReadOnlyConnectionString);
        });

        services.AddSingleton<IClock, TurkeyClock>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<IPendingTransactionRepository, PendingTransactionRepository>();
        services.AddScoped<IQueryLogRepository, QueryLogRepository>();
        services.AddScoped<IReadOnlySqlExecutor, ReadOnlySqlExecutor>();

        services.AddSingleton<ITelegramBotClient>(sp =>
        {
            TelegramOptions options = sp.GetRequiredService<IOptions<TelegramOptions>>().Value;
            return new TelegramBotClient(options.BotToken);
        });

        services.AddSingleton<IUpdateHandler, TelegramUpdateHandler>();
        services.AddHostedService<TelegramBotWorker>();

        return services;
    }
}