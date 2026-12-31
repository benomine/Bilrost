using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Bifrost.Engine;

/// <summary>
/// BCL-only instrumentation for the engine: a single <see cref="ActivitySource"/> named
/// "Bifrost" (activities <c>bifrost.job</c>, <c>bifrost.step</c>, <c>bifrost.chunk</c>)
/// and a <see cref="Meter"/> named "Bifrost" (counters for items read/written/filtered/
/// skipped, chunks committed, histograms for step and job duration). All activities and
/// instrument recordings happen once per job/step/chunk boundary, never per item, so the
/// hot item loop stays allocation free.
/// </summary>
internal static class BifrostInstruments
{
    internal const string ActivitySourceName = "Bifrost";
    internal const string MeterName = "Bifrost";

    private static readonly ActivitySource Source = new(ActivitySourceName, "1.0.0");
    private static readonly Meter Meter = new(MeterName, "1.0.0");
    private static readonly Counter<long> ItemsRead = Meter.CreateCounter<long>("bifrost.items.read", "items", "Items read by steps");
    private static readonly Counter<long> ItemsWritten = Meter.CreateCounter<long>("bifrost.items.written", "items", "Items written by steps");
    private static readonly Counter<long> ItemsFiltered = Meter.CreateCounter<long>("bifrost.items.filtered", "items", "Items filtered out by processors");
    private static readonly Counter<long> ItemsSkipped = Meter.CreateCounter<long>("bifrost.items.skipped", "items", "Items skipped, tagged by phase");
    private static readonly Counter<long> ChunksCommitted = Meter.CreateCounter<long>("bifrost.chunks.committed", "chunks", "Chunks committed");
    private static readonly Histogram<double> StepDuration = Meter.CreateHistogram<double>("bifrost.step.duration", "ms", "Step execution duration");
    private static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>("bifrost.job.duration", "ms", "Job execution duration");

    internal static Activity? StartJob(JobExecution execution)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bifrost.job.name", execution.JobInstance.JobName },
            { "bifrost.job.execution_id", execution.Id },
            { "bifrost.job.parameters", execution.JobParameters.Signature() },
        };
        return Source.StartActivity("bifrost.job", ActivityKind.Internal, default(ActivityContext), tags);
    }

    internal static Activity? StartStep(StepExecution execution)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bifrost.step.name", execution.StepName },
            { "bifrost.step.execution_id", execution.Id },
        };
        return Source.StartActivity("bifrost.step", ActivityKind.Internal, default(ActivityContext), tags);
    }

    internal static Activity? StartChunk(StepExecution execution, int chunkSize)
    {
        var tags = new Dictionary<string, object?>
        {
            { "bifrost.step.name", execution.StepName },
            { "bifrost.chunk.size", chunkSize },
        };
        return Source.StartActivity("bifrost.chunk", ActivityKind.Internal, default(ActivityContext), tags);
    }

    /// <summary>Records one committed chunk at the chunk boundary (never per item).</summary>
    internal static void RecordChunkCommit(StepExecution execution, int itemCount)
    {
        ChunksCommitted.Add(1, new KeyValuePair<string, object?>("bifrost.chunk.items", itemCount));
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
        var stepTag = new KeyValuePair<string, object?>("bifrost.step.name", execution.StepName);
        StepDuration.Record(Milliseconds(execution.StartTime, execution.EndTime),
            stepTag,
            new KeyValuePair<string, object?>("bifrost.step.status", execution.Status.ToString()));
        ItemsRead.Add(execution.ReadCount, stepTag);
        ItemsWritten.Add(execution.WriteCount, stepTag);
        ItemsFiltered.Add(execution.FilterCount, stepTag);
        ItemsSkipped.Add(execution.ReadSkipCount, new KeyValuePair<string, object?>("bifrost.skip.phase", "read"));
        ItemsSkipped.Add(execution.ProcessSkipCount, new KeyValuePair<string, object?>("bifrost.skip.phase", "process"));
        ItemsSkipped.Add(execution.WriteSkipCount, new KeyValuePair<string, object?>("bifrost.skip.phase", "write"));
        // Chunk commits are emitted at the chunk boundary (RecordChunkCommit); adding the
        // step's CommitCount here would double-count them.
    }

    /// <summary>Records the job duration once, at the job boundary.</summary>
    internal static void RecordJob(JobExecution execution)
    {
        JobDuration.Record(Milliseconds(execution.StartTime, execution.EndTime),
            new KeyValuePair<string, object?>("bifrost.job.name", execution.JobInstance.JobName),
            new KeyValuePair<string, object?>("bifrost.job.status", execution.Status.ToString()));
    }

    private static double Milliseconds(DateTimeOffset? start, DateTimeOffset? end)
    {
        return start is not null && end is not null ? (end.Value - start.Value).TotalMilliseconds : 0d;
    }
}