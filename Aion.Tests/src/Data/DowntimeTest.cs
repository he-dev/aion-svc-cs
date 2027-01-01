using System;
using Aion.Data;
using Xunit;

namespace Aion.Tests.Data;

public class DowntimeTest
{
    [Fact]
    public void IsPendingBeforeStart()
    {
        var now = new DateTimeOffset(2025, 1, 1, 13, 0, 0, TimeSpan.Zero);
        var downtime = Downtime.At("pattern", now.AddHours(1), now.AddHours(2));

        var state = downtime.StateAt(now);

        Assert.Equal(DowntimeStatus.Pending, state.Status);
        Assert.Equal(TimeSpan.FromHours(1), state.UntilStart);
        Assert.Equal(TimeSpan.FromHours(2), state.Remaining);
        Assert.Equal(TimeSpan.FromHours(1), downtime.When.Duration);
    }

    [Fact]
    public void IsOngoingFromStartUntilEnd()
    {
        var start = new DateTimeOffset(2025, 1, 1, 13, 0, 0, TimeSpan.Zero);
        var downtime = Downtime.At("pattern", start, start.AddHours(2));

        var state = downtime.StateAt(start.AddHours(1));

        Assert.Equal(DowntimeStatus.Ongoing, downtime.StateAt(start).Status);
        Assert.Equal(DowntimeStatus.Ongoing, state.Status);
        Assert.Equal(TimeSpan.FromHours(1), state.Remaining);
        Assert.Equal(TimeSpan.FromHours(2), downtime.When.Duration);
    }

    [Fact]
    public void ExpiresExactlyAtTheEnd()
    {
        var start = new DateTimeOffset(2025, 1, 1, 13, 0, 0, TimeSpan.Zero);
        var end = start.AddHours(1);
        var downtime = Downtime.At("pattern", start, end);

        var state = downtime.StateAt(end);

        Assert.Equal(DowntimeStatus.Ongoing, downtime.StateAt(end.AddTicks(-1)).Status);
        Assert.Equal(DowntimeStatus.Expired, state.Status);
        Assert.Equal(TimeSpan.Zero, state.Remaining);
        Assert.Equal(TimeSpan.FromHours(-1), downtime.StateAt(end.AddHours(1)).Remaining);
        Assert.Equal(TimeSpan.FromHours(1), downtime.When.Duration);
    }

    /*
    [Fact]
    public async Task ThrowsWhenDeletingOfNotSavedLock()
    {
        // core: The lock starts in an hour from the fake now.
        var fakeNowUtc = new FakeTimeProvider(new DateTimeOffset(2025, 1, 1, 13, 0, 0, TimeSpan.Zero));
        var fakeStartsOnUtcNow = new DateTimeOffset(2025, 1, 1, 14, 0, 0, TimeSpan.Zero);
        var fakeEndsOnUtcNow = new DateTimeOffset(2025, 1, 1, 15, 0, 0, TimeSpan.Zero);

        var workflowDowntime = Downtime.At("pattern", fakeStartsOnUtcNow, fakeEndsOnUtcNow, fakeNowUtc) with { Clock = fakeNowUtc };

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await workflowDowntime.EndsNow());
    }

    [Fact]
    public async Task CanSaveAndDeleteLock()
    {
        // core: The lock starts in an hour from the fake now.
        var fakeNowUtc = new FakeTimeProvider(new DateTimeOffset(2025, 1, 1, 13, 0, 0, TimeSpan.Zero));
        var fakeStartsOnUtcNow = new DateTimeOffset(2025, 1, 1, 14, 0, 0, TimeSpan.Zero);
        var fakeEndsOnUtcNow = new DateTimeOffset(2025, 1, 1, 15, 0, 0, TimeSpan.Zero);

        var workflowDowntime = Downtime.At("pattern", fakeStartsOnUtcNow, fakeEndsOnUtcNow, fakeNowUtc) with { Clock = fakeNowUtc };
        var lockPath = await workflowDowntime.ToFile(@"workflows\says-hallo.json");

        Assert.True(File.Exists(lockPath));

        workflowDowntime = await Downtime.FromFile(lockPath);
        workflowDowntime = workflowDowntime! with { Clock = fakeNowUtc };

        Assert.Equal(DowntimeStatus.Pending, workflowDowntime.Status);
        Assert.Equal(TimeSpan.FromHours(2), workflowDowntime.Remaining);
        Assert.Equal(TimeSpan.FromHours(1), workflowDowntime.Duration);

        await workflowDowntime.EndsNow();

        Assert.False(File.Exists(lockPath));
    }
    */
}
