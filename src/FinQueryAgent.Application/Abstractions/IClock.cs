namespace FinQueryAgent.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    DateOnly TodayInTurkey { get; }
}