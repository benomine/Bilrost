using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bilrost.Engine;

/// <summary>
/// BCL-only instrumentation for the engine: a single <see cref="ActivitySource"/> named
/// "Bilrost" (activities <c>bilrost.job</c>, <c>bilrost.step</c>, <c>bilrost.chunk</c>)
/// and a <see cref="Meter"/> named "Bilrost" (counters for items read/written/filtered/
/// skipped, chunks committed, histograms for step and job duration). All activities and
/// instrument recordings happen once per job/step/chunk boundary, never per item, so the
/// hot item loop stays allocation free.
/// </summary>
internal static class BilrostInstruments
{
    internal const string ActivitySourceName = "Bilrost";
    internal const string MeterName = "Bilrost";

    private static readonly ActivitySource Source = new(ActivitySourceName, "1.0.0");
    private static readonly Meter Meter = new(MeterName, "1.0.0");
    private static readonly Counter<long> ItemsRead = Meter.CreateCounter<long>("bilrost.items.read", "items", "Items read by steps");
    private static readonly Counter<long> ItemsWritten = Meter.CreateCounter<long>("bilrost.items.written", "items", "Items written by steps");
    private static readonly Counter<long> ItemsFiltered = Meter.CreateCounter<long>("bilrost.items.filtered", "items", "Items filtered out by processors");
    private static readonly Counter<long> ItemsSkipped = Meter.CreateCounter<long>("bilrost.items.skipped", "items", "Items skipped, tagged by phase");
    private static readonly Counter<long> ChunksCommitted = Meter.CreateCounter<long>("bilrost.chunks.committed", "chunks", "Chunks committed");
    private static readonly Histogram<double> StepDuration = Meter.CreateHistogram<double>("bilrost.step.duration", "ms", "Step execution duration");
    private static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>("bilrost.job.duration", "ms", "Job execution duration");

    internal static Activity? StartJob(JobExecution execution)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bilrost.job.name", execution.JobInstance.JobName },
            { "bilrost.job.execution_id", execution.Id },
            { "bilrost.job.parameters", execution.JobParameters.Signature() },
        };
        return Source.StartActivity("bilrost.job", ActivityKind.Internal, default(ActivityContext), tags);
    }

    internal static Activity? StartStep(StepExecution execution)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bilrost.step.name", execution.StepName },
            { "bilrost.step.execution_id", execution.Id },
        };
        return Source.StartActivity("bilrost.step", ActivityKind.Internal, default(ActivityContext), tags);
    }

    internal static Activity? StartChunk(StepExecution execution, int chunkSize)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bilrost.step.name", execution.StepName },
            { "bilrost.chunk.size", chunkSize },
        };
        return Source.StartActivity("bilrost.chunk", ActivityKind.Internal, default(ActivityContext), tags);
    }

    /// <summary>Records one committed chunk at the chunk boundary (never per item).</summary>
    internal static void RecordChunkCommit(StepExecution execution, int itemCount)
    {
        ChunksCommitted.Add(1, new KeyValuePair<string, object?>("bilrost.chunk.items", itemCount));
    }

    internal static void Stop(Activity? activity)
    {
        if (activity is null)
        {
            return;
        }

        activity.Stop();
        activity.Dispose();
    }

    /// <summary>Records the step's counters and duration once, at the step boundary.</summary>
    internal static void RecordStep(StepExecution execution)
    {
        var stepTag = new KeyValuePair<string, object?>("bilrost.step.name", execution.StepName);
        StepDuration.Record(Milliseconds(execution.StartTime, execution.EndTime),
            stepTag,
            new KeyValuePair<string, object?>("bilrost.step.status", execution.Status.ToString()));
        ItemsRead.Add(execution.ReadCount, stepTag);
        ItemsWritten.Add(execution.WriteCount, stepTag);
        ItemsFiltered.Add(execution.FilterCount, stepTag);
        ItemsSkipped.Add(execution.ReadSkipCount, new KeyValuePair<string, object?>("bilrost.skip.phase", "read"));
        ItemsSkipped.Add(execution.ProcessSkipCount, new KeyValuePair<string, object?>("bilrost.skip.phase", "process"));
        ItemsSkipped.Add(execution.WriteSkipCount, new KeyValuePair<string, object?>("bilrost.skip.phase", "write"));
        // Chunk commits are emitted at the chunk boundary (RecordChunkCommit); adding the
        // step's CommitCount here would double-count them.
    }

    /// <summary>Records the job duration once, at the job boundary.</summary>
    internal static void RecordJob(JobExecution execution)
    {
        JobDuration.Record(Milliseconds(execution.StartTime, execution.EndTime),
            new KeyValuePair<string, object?>("bilrost.job.name", execution.JobInstance.JobName),
            new KeyValuePair<string, object?>("bilrost.job.status", execution.Status.ToString()));
    }

    private static double Milliseconds(DateTimeOffset? start, DateTimeOffset? end)
    {
        return start is not null && end is not null ? (end.Value - start.Value).TotalMilliseconds : 0d;
    }
}