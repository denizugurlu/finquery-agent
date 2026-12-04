using FinQueryAgent.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FinQueryAgent.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<TransactionExtractionService>();
        services.AddScoped<TransactionConfirmationService>();
        return services;
    }
}