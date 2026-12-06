using FinQueryAgent.Application.Abstractions;
using FinQueryAgent.Application.Security;
using FinQueryAgent.Application.Services;
using FinQueryAgent.Infrastructure.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinQueryAgent.EvalTests;

internal static class EvalTestHost
{
    public static ServiceProvider Build(DateOnly referenceDate)
    {
        LoadEnvFromRepoRoot();

        IConfiguration configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IClock>(new FixedEvalClock(referenceDate));
        services.AddSingleton<SqlSafetyValidator>();
        services.AddScoped<TransactionExtractionService>();
        services.AddAiServices(configuration);

        return services.BuildServiceProvider();
    }

    private static void LoadEnvFromRepoRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            string candidate = Path.Combine(current.FullName, ".env");
            if (File.Exists(candidate))
            {
                foreach (string rawLine in File.ReadAllLines(candidate))
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                    {
                        continue;
                    }

                    int separatorIndex = line.IndexOf('=');
                    if (separatorIndex <= 0)
                    {
                        continue;
                    }

                    string key = line[..separatorIndex].Trim();
                    string value = line[(separatorIndex + 1)..].Trim().Trim('"', '\'');

                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                    {
                        Environment.SetEnvironmentVariable(key, value);
                    }
                }

                return;
            }

            current = current.Parent;
        }
    }

    private sealed class FixedEvalClock(DateOnly referenceDate) : IClock
    {
        public DateOnly TodayInTurkey { get; } = referenceDate;

        public DateTimeOffset UtcNow { get; } = new(
            referenceDate.Year,
            referenceDate.Month,
            referenceDate.Day,
            12, 0, 0,
            TimeSpan.Zero);
    }
}