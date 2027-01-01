using System;

namespace Aion.Data;

public readonly record struct DowntimeState(Interval When, DateTimeOffset Now)
{
    public TimeSpan UntilStart => When.StartsAt - Now;

    public TimeSpan Remaining => When.EndsAt - Now;

    public DowntimeStatus Status
    {
        get
        {
            if (Now < When.StartsAt) return DowntimeStatus.Pending;
            if (Now < When.EndsAt) return DowntimeStatus.Ongoing;

            return DowntimeStatus.Expired;
        }
    }
}

public enum DowntimeStatus
{
    Pending,
    Ongoing,
    Expired,
}

public static class DowntimeExtensions
{
    extension(Downtime downtime)
    {
        public DowntimeState StateAt(DateTimeOffset now) => new(downtime.When, now);
    }
}
