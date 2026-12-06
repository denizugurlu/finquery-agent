using FinQueryAgent.Application.Security;
using FinQueryAgent.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FinQueryAgent.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<SqlSafetyValidator>();
        services.AddSingleton<UserRateLimiter>();
        services.AddSingleton<CsvExportService>();

        services.AddScoped<IntentRoutingService>();
        services.AddScoped<TransactionExtractionService>();
        services.AddScoped<TransactionConfirmationService>();
        services.AddScoped<TextToSqlService>();
        return services;
    }
}
