using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Aion.Data;

// data: Represents a single workflow-lock that carries the same name, but a different extension.
public sealed record Downtime
{
    public const string FileExtension = ".lock";

    private static readonly SemaphoreSlim Lock = new(1, 1);

    // util: Provides the means to override it for tests.
    [JsonIgnore]
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    // note: The lock's location identifies the workflow even if it has been renamed.
    [JsonIgnore]
    public string Name { get; init; } = null!;

    public string SearchPattern { get; init; } = null!;

    public DateTimeOffset StartsOnUtc { get; init; }
    public DateTimeOffset EndsOnUtc { get; init; }
    public DateTimeOffset CreatedOnUtc { get; init; }

    public string Checksum { get; init; } = null!;

    [JsonIgnore]
    public string? FileName { get; init; }

    public TimeSpan Duration => EndsOnUtc - StartsOnUtc;

    [JsonIgnore]
    public bool IsValid =>
        StartsOnUtc != default &&
        EndsOnUtc != default &&
        StartsOnUtc <= EndsOnUtc;

    [JsonIgnore]
    public TimeSpan UntilStart => StartsOnUtc - Clock.GetUtcNow();

    [JsonIgnore]
    public TimeSpan Remaining => EndsOnUtc - Clock.GetUtcNow();

    [JsonIgnore]
    public WorkflowDowntimeStatus Status
    {
        get
        {
            if (StartsOnUtc > Clock.GetUtcNow()) return WorkflowDowntimeStatus.Pending;
            if (StartsOnUtc <= Clock.GetUtcNow() && EndsOnUtc > Clock.GetUtcNow()) return WorkflowDowntimeStatus.Ongoing;
            if (EndsOnUtc <= Clock.GetUtcNow()) return WorkflowDowntimeStatus.Expired;

            // meta: Makes the compiler happy.
            throw new InvalidOperationException("This case is impossible!");
        }
    }

    public static Downtime At(string searchPattern, DateTimeOffset startsOnUtc, DateTimeOffset endsOnUtc, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        var createdOnUtc = clock.GetUtcNow();
        if (startsOnUtc > endsOnUtc) throw new DowntimeMustStartBeforeItEnds();
        if (endsOnUtc < createdOnUtc) throw new DowntimeMustEndInTheFuture();

        return new Downtime
        {
            SearchPattern = searchPattern,
            StartsOnUtc = startsOnUtc,
            EndsOnUtc = endsOnUtc,
            CreatedOnUtc = createdOnUtc,
            Checksum = CalculateChecksum.For(startsOnUtc, endsOnUtc, createdOnUtc),
        };
    }

    public static Downtime In(string searchPattern, TimeSpan wait, TimeSpan length, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        var startsOnUtc = clock.GetUtcNow().Add(wait);
        var endsOnUtc = startsOnUtc.Add(length);

        return At(searchPattern, startsOnUtc, endsOnUtc);
    }

    public static async Task<Downtime?> FromFile(string workflowPath)
    {
        var workflowDowntimePath = Path.ChangeExtension(workflowPath, FileExtension);

        // core: This workflow has no lock.
        if (!Path.Exists(workflowDowntimePath)) return null;

        // core: Avoid race conditions by locking file operations.
        await Lock.WaitAsync();
        try
        {
            await using var fileStream = new FileStream(workflowDowntimePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (await JsonSerializer.DeserializeAsync<Downtime>(fileStream) is { } workflowDowntime)
            {
                if (workflowDowntime.Checksum != CalculateChecksum.For(workflowDowntime.StartsOnUtc, workflowDowntime.EndsOnUtc, workflowDowntime.CreatedOnUtc))
                {
                    throw new WorkflowDowntimeCorrupted(workflowPath);
                }

                return workflowDowntime with { FileName = workflowDowntimePath };
            }

            throw new WorkflowDowntimeNull(workflowDowntimePath);
        }
        finally
        {
            Lock.Release();
        }
    }

    public async Task<string> ToFile(string workflowPath)
    {
        if (!Path.Exists(workflowPath)) throw new FileNotFoundException($"There is not such workflow '{workflowPath}'.", workflowPath);

        var lockPath = Path.ChangeExtension(workflowPath, FileExtension);

        // core: Avoid race conditions by locking file operations.
        await Lock.WaitAsync();
        try
        {
            await using var stream = new FileStream(lockPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(stream, this, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            await stream.FlushAsync();
        }
        finally
        {
            Lock.Release();
        }

        return lockPath;
    }

    public async ValueTask EndsNow()
    {
        // util: Prevent these two bugs that won't happen during normal operation, but only due to mistakes.
        if (FileName is null) throw new InvalidOperationException("Cannot delete a lock that is not saved.");

        if (File.Exists(FileName))
        {
            // core: Avoid race conditions by locking file operations.
            await Lock.WaitAsync();
            try
            {
                File.Delete(FileName);
            }
            finally
            {
                Lock.Release();
            }
        }
    }
}

public static class CalculateChecksum
{
    public static string For(params DateTimeOffset[] values)
    {
        // note: This is a very simple checksum, but it is good enough for our purposes.
        var value = string.Join("_", values.Select(x => x.ToString("O")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}

public enum WorkflowDowntimeStatus
{
    Pending,
    Ongoing,
    Expired,
}

public abstract class WorkflowDowntimeIssue(string path) : Exception
{
    public string Path => path;
}

public class WorkflowDowntimeNull(string path) : WorkflowDowntimeIssue($"The '{path}' is not a valid workflow-lock-file.");

public class WorkflowDowntimeCorrupted(string path) : WorkflowDowntimeIssue($"The checksum for '{path}' does not match the timestamps.");

public class DowntimeMustSpecifyStart()
    : DataConstraintException("A downtime must specify either a start time or a wait time.");

public class DowntimeMustSpecifyEnd()
    : DataConstraintException("A downtime must specify either an end time or a duration.");

public class DowntimeMustStartBeforeItEnds()
    : DataConstraintException("A downtime must not start after it ends.");

public class DowntimeMustEndInTheFuture()
    : DataConstraintException("A downtime must end in the future.");
