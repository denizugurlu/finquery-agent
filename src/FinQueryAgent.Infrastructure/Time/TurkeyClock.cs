using FinQueryAgent.Application.Abstractions;

namespace FinQueryAgent.Infrastructure.Time;

public sealed class TurkeyClock : IClock
{
    private static readonly TimeZoneInfo TurkeyTimeZone = ResolveTurkeyTimeZone();

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateOnly TodayInTurkey
    {
        get
        {
            DateTimeOffset turkeyNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TurkeyTimeZone);
            return DateOnly.FromDateTime(turkeyNow.DateTime);
        }
    }

    private static TimeZoneInfo ResolveTurkeyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
    }
}