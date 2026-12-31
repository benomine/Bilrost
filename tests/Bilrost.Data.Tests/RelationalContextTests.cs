using System.Buffers;
using System.Diagnostics;

using Bilrost.Data.Sqlite;
using Bilrost.Testing;
using Bilrost.Tests.Shared;

using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Data.Tests;

/// <summary>
/// Unit-level relational path using a temporary SQLite file: execution persistence,
/// job and step context round-trips (all type codes in the compact JSON format),
/// serialization limits (<c>TrySerialize</c>, <c>SerializeBounded</c>), persisted
/// parameter parsing, and explorer reads.
/// </summary>
[NotInParallel]
public sealed class RelationalContextTests
{
    /// <summary>Minimal writer for observing the bytes produced by the serializer.</summary>
    sealed class TestBufferWriter : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[256];
        private int _index;

        public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _index);

        public void Advance(int count) => _index += count;

        public Memory<byte> GetMemory(int sizeHint = 0) => Ensure(sizeHint);

        public Span<byte> GetSpan(int sizeHint = 0) => Ensure(sizeHint).Span;

        private Memory<byte> Ensure(int sizeHint)
        {
            int needed = Math.Max(sizeHint, 1);
            if (_index + needed > _buffer.Length)
            {
                Array.Resize(ref _buffer, _index + Math.Max(needed, _buffer.Length));
            }

            return _buffer.AsMemory(_index);
        }
    }

    /// <summary>Parameters covering every persisted type: long, string, double, date, and typed.</summary>
    static JobParameters FullParameters(long runId) => new JobParametersBuilder()
        .AddLong("run.id", runId)
        .AddString("file", "orders.csv")
        .AddDouble("ratio", 1.25d)
        .AddDate("when", new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc))
        .AddParameter("flag", true, JobParameterType.Typed)
        .ToJobParameters();

    [Test]
    public async Task Serializer_Round_Trips_Every_Type_Code()
    {
        var context = new ExecutionContext();
        context.Put("text", "alpha");
        context.Put("count", 7L);
        context.Put("small", 3);
        context.Put("ratio", 3.5d);
        context.Put("when", new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
        context.Put("flag", true);
        context.Put("other", new Guid("00000000-0000-0000-0000-00000000000a"));

        int upper = JsonExecutionContextSerializer.Default.GetByteCount(context);
        var writer = new TestBufferWriter();
        int written = JsonExecutionContextSerializer.Default.Serialize(context, writer);

        await Assert.That(written).IsGreaterThan(0);
        await Assert.That(written).IsLessThanOrEqualTo(upper);

        ExecutionContext? reloaded = JsonExecutionContextSerializer.Default.Deserialize(writer.Written);
        await Assert.That(reloaded).IsNotNull();
        await Assert.That(reloaded!.GetAsString("text")).IsEqualTo("alpha");
        await Assert.That(reloaded.GetAsLong("count")).IsEqualTo(7L);
        await Assert.That(reloaded.GetAsInt("small")).IsEqualTo(3);
        await Assert.That(reloaded.GetAsDouble("ratio")).IsEqualTo(3.5d);
        await Assert.That(reloaded.GetAsDateTime("when")).IsEqualTo(new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
        await Assert.That(reloaded.GetAsDateTime("when").Kind).IsEqualTo(DateTimeKind.Utc);
        await Assert.That(reloaded.Get("flag")).IsTrue();

        // The text representation is sufficient for the same round-trip.
        string json = System.Text.Encoding.UTF8.GetString(writer.Written);
        ExecutionContext? fromText = JsonExecutionContextSerializer.Default.Deserialize(json);
        await Assert.That(fromText!.GetAsString("text")).IsEqualTo("alpha");
        await Assert.That(fromText.GetAsLong("count")).IsEqualTo(7L);

        // A large enough buffer accepts the serialization; a small buffer rejects it.
        Span<byte> destination = new byte[upper];
        bool fits = JsonExecutionContextSerializer.Default.TrySerialize(context, destination, out int bytesWritten);
        await Assert.That(fits).IsTrue();
        await Assert.That(bytesWritten).IsEqualTo(written);

        byte[] exactDestination = new byte[written];
        bool fitsExactly = JsonExecutionContextSerializer.Default.TrySerialize(context, exactDestination, out int exactBytesWritten);
        await Assert.That(fitsExactly).IsTrue();
        await Assert.That(exactBytesWritten).IsEqualTo(written);
        await Assert.That(exactDestination.AsSpan().SequenceEqual(writer.Written)).IsTrue();

        bool refused = JsonExecutionContextSerializer.Default.TrySerialize(context, new byte[2], out int zero);
        await Assert.That(refused).IsFalse();
        await Assert.That(zero).IsEqualTo(0);

        // The caller's BufferWriter receives the bytes, and an empty context reads as an empty array.
        var emptyWriter = new TestBufferWriter();
        await Assert.That(JsonExecutionContextSerializer.Default.Serialize(new ExecutionContext(), emptyWriter)).IsGreaterThan(0);
        ExecutionContext? empty = JsonExecutionContextSerializer.Default.Deserialize(System.Text.Encoding.UTF8.GetString(emptyWriter.Written));
        await Assert.That(empty!.Size).IsEqualTo(0);
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize([])).IsNull();
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize(new byte[0])).IsNull();
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize("not json")).IsNull();
    }

    [Test]
    public async Task Serializer_Round_Trips_Null_Context_Values()
    {
        ExecutionContext? context = JsonExecutionContextSerializer.Default.Deserialize("[[\"empty\",6,null]]");
        await Assert.That(context).IsNotNull();

        var writer = new TestBufferWriter();
        JsonExecutionContextSerializer.Default.Serialize(context!, writer);

        await Assert.That(System.Text.Encoding.UTF8.GetString(writer.Written)).IsEqualTo("[[\"empty\",6,null]]");
    }

    [Test]
    public async Task SerializeBounded_Handles_Exact_Entry_Boundaries()
    {
        var context = new ExecutionContext();
        context.Put("a", "x");
        context.Put("b", "y");

        var writer = new TestBufferWriter();
        JsonExecutionContextSerializer.Default.SerializeBounded(context, writer, maxBytes: 14);

        ExecutionContext? bounded = JsonExecutionContextSerializer.Default.Deserialize(writer.Written);
        await Assert.That(bounded!.Contains("a")).IsTrue();
        await Assert.That(bounded.Contains("b")).IsFalse();
    }

    [Test]
    public async Task SerializeBounded_Drops_The_Entries_That_Do_Not_Fit()
    {
        var context = new ExecutionContext();
        context.Put("small", "s");
        context.Put("huge", new string('x', 4000));
        context.Id = 123L;

        var writer = new TestBufferWriter();
        int written = JsonExecutionContextSerializer.Default.SerializeBounded(context, writer, 64);

        ExecutionContext? trimmed = JsonExecutionContextSerializer.Default.Deserialize(writer.Written);
        await Assert.That(written).IsLessThan(JsonExecutionContextSerializer.Default.GetByteCount(context));
        await Assert.That(trimmed!.Contains("small")).IsTrue();
        await Assert.That(trimmed.Contains("huge")).IsFalse();

        // Below the limit, SerializeBounded writes the complete context (Id is not part of the wire format).
        var full = new TestBufferWriter();
        int all = JsonExecutionContextSerializer.Default.SerializeBounded(context, full, 100_000);
        ExecutionContext? complete = JsonExecutionContextSerializer.Default.Deserialize(System.Text.Encoding.UTF8.GetString(full.Written));
        // GetByteCount is an upper bound (worst-case JSON escaping), not the exact number of bytes written.
        await Assert.That(all).IsLessThan(JsonExecutionContextSerializer.Default.GetByteCount(context));
        await Assert.That(all).IsGreaterThan(written);
        await Assert.That(complete!.Contains("small")).IsTrue();
        await Assert.That(complete.Contains("huge")).IsTrue();
    }

    [Test]
    public async Task Relational_Round_Trips_The_Job_And_Step_Contexts()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-ctx-{Guid.NewGuid():N}.db");
        try
        {
            await using BatchHarness harness = BatchHarness.Relational<SqliteRelationalRegistrar>($"Data Source={database}", "batch");
            await harness.EnsureSchemaAsync(CancellationToken.None);

            IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
            JobParameters parameters = FullParameters(11L);

            JobExecution execution = repository.CreateJobExecution("ctx-job", parameters, isRestart: false);
            execution.ExecutionContext.Put("name", "value");
            execution.ExecutionContext.Put("count", 7L);
            execution.ExecutionContext.Put("ratio", 3.5d);
            execution.ExecutionContext.Put("when", new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
            execution.ExecutionContext.Put("flag", true);
            repository.Update(execution);

            ExecutionContext jobContext = repository.GetJobExecutionContext("ctx-job", parameters);
            await Assert.That(jobContext.GetAsString("name")).IsEqualTo("value");
            await Assert.That(jobContext.GetAsLong("count")).IsEqualTo(7L);
            await Assert.That(jobContext.GetAsDouble("ratio")).IsEqualTo(3.5d);
            await Assert.That(jobContext.GetAsDateTime("when")).IsEqualTo(new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
            await Assert.That(jobContext.Contains("flag")).IsTrue();

            var configuration = new StepConfiguration("ctx-step", "ctx-job", parameters, (int)execution.Id, "ctx-job");
            StepExecution step = repository.CreateStepExecution(execution, configuration, isRestart: false);
            step.ExecutionContext.Put("cursor", 12L);
            step.ExecutionContext.Put("note", "hello");
            repository.Update(step);

            ExecutionContext stepContext = repository.GetStepExecutionContext(step);
            await Assert.That(stepContext.GetAsLong("cursor")).IsEqualTo(12L);
            await Assert.That(stepContext.GetAsString("note")).IsEqualTo("hello");

            // A persisted context is read from the database row, not from the in-memory execution.
            step.ExecutionContext.Clear();
            await Assert.That(repository.GetStepExecutionContext(step).GetAsLong("cursor")).IsEqualTo(12L);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    [Test]
    public async Task Relational_Persists_The_Parameters_And_The_Explorer_Reads_Them_Back()
    {
        CountJob.Written.Clear();
        int started = 0;
        var statements = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bilrost.Data",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = _ => started++,
            ActivityStopped = activity => statements.Add(activity),
        };
        ActivitySource.AddActivityListener(listener);

        string database = Path.Combine(Path.GetTempPath(), $"bilrost-read-{Guid.NewGuid():N}.db");
        try
        {
            await using BatchHarness harness = BatchHarness.Relational<SqliteRelationalRegistrar>(
                $"Data Source={database}",
                "batch",
                x => x.AddJob<CountJob>());
            await harness.EnsureSchemaAsync(CancellationToken.None);

            JobParameters parameters = FullParameters(21L);
            JobExecution execution = await harness.RunAsync("count-job", parameters, CancellationToken.None);

            await Assert.That(CountJob.Written.Count).IsEqualTo(5);
            await Assert.That(execution.Status).IsEqualTo(JobStatus.Completed);

            IJobExplorer explorer = harness.GetProvider().GetRequiredService<IJobExplorer>();
            IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

            // Parameters are read from BATCH_JOB_PARAMS with their types and values intact.
            execution.ExecutionContext.Put("stored.job.key", "stored value");
            execution.AddFailureException("first failure");
            execution.AddFailureException("second failure");
            repository.Update(execution);

            JobExecution stored = explorer.GetJobExecution(execution.Id)!;
            await Assert.That(stored.CreateTime.HasValue).IsTrue();
            await Assert.That(stored.StartTime.HasValue).IsTrue();
            await Assert.That(stored.EndTime.HasValue).IsTrue();
            await Assert.That(stored.EndTime.GetValueOrDefault() >= stored.StartTime.GetValueOrDefault()).IsTrue();
            await Assert.That(stored.ExecutionContext.GetAsString("stored.job.key")).IsEqualTo("stored value");
            await Assert.That(stored.ExecutionContext.Contains("batch.failure.exceptions")).IsFalse();
            await Assert.That(stored.FailureExceptions.Count).IsEqualTo(2);
            await Assert.That(stored.FailureExceptions[0]).IsEqualTo("first failure");
            await Assert.That(stored.FailureExceptions[1]).IsEqualTo("second failure");
            await Assert.That(stored.JobParameters.GetAsLong("run.id")).IsEqualTo(21L);
            await Assert.That(stored.JobParameters.GetAsString("file")).IsEqualTo("orders.csv");
            await Assert.That(stored.JobParameters.GetAsDouble("ratio")).IsEqualTo(1.25d);
            await Assert.That(stored.JobParameters.GetAsDateTime("when")).IsEqualTo(new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
            // The typed parameter is persisted as invariant text and read back as a string.
            await Assert.That(stored.JobParameters["flag"].Value).IsEqualTo("True");
            await Assert.That(stored.JobParameters["flag"].Type).IsEqualTo(JobParameterType.String);

            JobInstance? instance = explorer.GetJobInstance("count-job", parameters);
            await Assert.That(instance).IsNotNull();
            await Assert.That(explorer.GetJobInstanceCount("count-job")).IsEqualTo(1);
            await Assert.That(explorer.GetJobInstances("count-job", 0, 10).Count).IsEqualTo(1);
            await Assert.That(explorer.GetJobInstances("count-job", 1, 10).Count).IsEqualTo(0);
            IReadOnlyList<JobExecution> storedExecutions = explorer.GetJobExecutionsForJob(instance!);
            await Assert.That(storedExecutions.Count).IsEqualTo(1);
            await Assert.That(storedExecutions[0].FailureExceptions.Count).IsEqualTo(2);
            await Assert.That(storedExecutions[0].ExecutionContext.GetAsString("stored.job.key")).IsEqualTo("stored value");
            await Assert.That(explorer.GetStepExecutions(execution.Id).Count).IsEqualTo(1);
            await Assert.That(explorer.GetLastStepExecutions().Count).IsEqualTo(1);

            StepExecution step = explorer.GetStepExecutions(execution.Id).First();
            await Assert.That(step.Status).IsEqualTo(StepStatus.Completed);
            await Assert.That(step.StartTime.HasValue).IsTrue();
            await Assert.That(step.EndTime.HasValue).IsTrue();
            await Assert.That(step.LastUpdated.HasValue).IsTrue();
            await Assert.That(step.EndTime.GetValueOrDefault() >= step.StartTime.GetValueOrDefault()).IsTrue();
            await Assert.That(repository.IsStepComplete(step)).IsTrue();
            await Assert.That(repository.IsJobComplete(instance!, parameters)).IsTrue();
            await Assert.That(repository.IsJobRunning(instance!, parameters)).IsFalse();
            await Assert.That(repository.GetLastStepExecution(step)).IsNull();

            // A job execution with no parameters remains discoverable by its empty signature.
            JobExecution bare = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);
            await Assert.That(bare.Status).IsEqualTo(JobStatus.Completed);
            await Assert.That(explorer.GetJobInstanceCount("count-job")).IsEqualTo(2);
            IReadOnlyList<JobInstance> latestInstances = explorer.GetJobInstances("count-job", 0, 2);
            JobInstance latestInstance = explorer.GetJobInstance("count-job", JobParameters.Empty)!;
            await Assert.That(latestInstances.Count).IsEqualTo(2);
            await Assert.That(latestInstances[0].Id).IsEqualTo(latestInstance.Id);
            await Assert.That(latestInstances[1].Id).IsEqualTo(instance.Id);

            JobParameters activeParameters = new JobParametersBuilder().AddLong("run.id", 22L).ToJobParameters();
            repository.CreateJobExecution("active-job", activeParameters, isRestart: false);
            JobInstance activeInstance = explorer.GetJobInstance("active-job", activeParameters)!;
            await Assert.That(repository.IsJobRunning(activeInstance, activeParameters)).IsTrue();
            await Assert.That(repository.IsJobComplete(activeInstance, activeParameters)).IsFalse();

            await Assert.That(statements.Count).IsGreaterThan(0);
            await Assert.That(statements.Count).IsEqualTo(started);
            await Assert.That(statements.All(activity =>
                activity.GetTagItem("bilrost.schema") is string schema && schema == "batch" &&
                activity.GetTagItem("bilrost.table") is string table && !string.IsNullOrEmpty(table) &&
                activity.GetTagItem("bilrost.operation") is string operation && operation is "insert" or "read" or "update" &&
                activity.GetTagItem("bilrost.rows") is long)).IsTrue();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }
}