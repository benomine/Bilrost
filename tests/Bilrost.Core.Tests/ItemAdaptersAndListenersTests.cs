using Bifrost.Engine;
using Bifrost.Testing;

using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests for item construction blocks: composite writer (ordered fan-out), span callback
/// adapter, async stream reader (exhaustion), chunk buffer (AddRange and overflow), step
/// duration, in-memory job registry (Register/Names/IsJobComplete), and listener aggregator
/// (step, chunk, retry) on an executed step.
/// </summary>
[NotInParallel]
public sealed class ItemAdaptersAndListenersTests
{
    // ---------- CompositeItemWriter ----------

    [Test]
    public async Task Composite_Writer_Fans_The_Chunk_To_Every_Writer_In_Order()
    {
        List<string> first = [];
        List<string> second = [];

        var writer = new CompositeItemWriter<string>(
            new ItemWriterDelegate<string>((chunk, _) =>
            {
                foreach (string item in chunk.Span)
                {
                    first.Add(item);
                }

                return ValueTask.CompletedTask;
            }),
            new ItemWriterDelegate<string>((chunk, _) =>
            {
                foreach (string item in chunk.Span)
                {
                    second.Add(item);
                }

                return ValueTask.CompletedTask;
            }));

        await writer.WriteAsync(new[] { "a", "b", "c" }, CancellationToken.None);

        await Assert.That(first.Count).IsEqualTo(3);
        await Assert.That(second.Count).IsEqualTo(3);
        await Assert.That(second[^1]).IsEqualTo("c");
    }

    [Test]
    public async Task Composite_Writer_Rejects_Missing_Writers()
    {
        ExpectThrow<ArgumentNullException>(() => new CompositeItemWriter<string>(null!));
        ExpectThrow<ArgumentException>(() => new CompositeItemWriter<string>([]));
    }

    // ---------- ItemWriterAdapter ----------

    [Test]
    public async Task Item_Writer_Adapter_Hands_Each_Item_To_The_Callback()
    {
        List<int> seen = [];

        var writer = new ItemWriterAdapter<int>(item => seen.Add(item));
        await writer.WriteAsync(new[] { 1, 2, 3 }, CancellationToken.None);

        await Assert.That(seen.Count).IsEqualTo(3);
        await Assert.That(seen[0]).IsEqualTo(1);
        ExpectThrow<ArgumentNullException>(() => new ItemWriterAdapter<int>(null!));
    }

    // ---------- AsyncEnumerableItemReader ----------

    [Test]
    public async Task Async_Enumerable_Reader_Drains_The_Stream_Then_Reopens_The_Source()
    {
        int created = 0;
        var reader = new AsyncEnumerableItemReader<string>(factory);

        List<string> items = [];
        string? item;
        while ((item = await reader.ReadAsync(CancellationToken.None)) is not null)
        {
            items.Add(item);
        }

        await Assert.That(items.Count).IsEqualTo(3);
        await Assert.That(items[^1]).IsEqualTo("3");
        // Only one factory is called while draining.
        await Assert.That(created).IsEqualTo(1);

        // After exhaustion, the reader does not retain the enumerator; it reopens the source.
        string? restarted = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(restarted).IsEqualTo("1");
        await Assert.That(created).IsEqualTo(2);

        ExpectThrow<ArgumentNullException>(() => new AsyncEnumerableItemReader<string>(null!));

        IAsyncEnumerable<string> factory(CancellationToken token)
        {
            created++;
            return Items(token);
        }

        static async IAsyncEnumerable<string> Items(CancellationToken token)
        {
            for (int i = 1; i <= 3; i++)
            {
                yield return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await Task.CompletedTask;
            }
        }
    }

    // ---------- Chunk ----------

    [Test]
    public async Task Chunk_AddRange_Fills_The_Free_Region_And_Rejects_Overflow()
    {
        using var chunk = new Chunk<int>(4);

        chunk.Add(1);
        chunk.AddRange(new int[] { 2, 3 });

        await Assert.That(chunk.Count).IsEqualTo(3);
        await Assert.That(chunk.IsFull).IsFalse();
        await Assert.That(chunk.Items[2]).IsEqualTo(3);

        chunk.AddRange(new int[] { 4 });
        await Assert.That(chunk.IsFull).IsTrue();

        ExpectThrow<InvalidOperationException>(() => chunk.AddRange(new int[] { 5 }));

        chunk.Clear();
        await Assert.That(chunk.IsEmpty).IsTrue();
        chunk.AddRange(new int[] { 7, 8 });
        await Assert.That(chunk.Count).IsEqualTo(2);
    }

    // ---------- StepExecution.Duration ----------

    [Test]
    public async Task Step_Duration_Uses_Start_And_End_Times()
    {
        var repository = new InMemoryJobRepository();
        JobExecution job = repository.CreateJobExecution("duration-job", JobParameters.Empty, isRestart: false);
        StepExecution pending = repository.CreateStepExecution(job, new StepConfiguration("timed", "duration-job", JobParameters.Empty, 0), isRestart: false);

        // Without a start time, the duration is zero.
        await Assert.That(pending.Duration.Milliseconds).IsEqualTo(0L);

        pending.StartTime = new DateTimeOffset(2024, 3, 1, 12, 0, 0, TimeSpan.Zero);
        pending.EndTime = pending.StartTime.Value + TimeSpan.FromSeconds(2);
        await Assert.That(pending.Duration.Milliseconds).IsEqualTo(2000L);

        // While running, the end time is implicit (UtcNow), so the duration is positive.
        StepExecution running = repository.CreateStepExecution(job, new StepConfiguration("live", "duration-job", JobParameters.Empty, 0), isRestart: false);
        running.StartTime = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(2);
        await Assert.That(pending.Duration.ToTimeSpan()).IsEqualTo(TimeSpan.FromSeconds(2));
        await Assert.That(running.Duration.Milliseconds).IsGreaterThan(1000L);
        await Assert.That(running.Duration.ToString()).IsNotEmpty();
    }

    // ---------- InMemoryJobRepository ----------

    [Test]
    public async Task In_Memory_Repository_Registers_Jobs_And_Lists_Names_In_Order()
    {
        var repository = new InMemoryJobRepository();
        var alpha = new NamedJob("alpha-job");
        var beta = new NamedJob("beta-job");

        repository.Register(beta);
        repository.Register(alpha);

        await Assert.That(repository.Get("beta-job")).IsEqualTo(beta);
        await Assert.That(repository.Names[0]).IsEqualTo("alpha-job");
        await Assert.That(repository.Names[1]).IsEqualTo("beta-job");
        await Assert.That(repository.Get("missing")).IsNull();
        await Assert.That(repository.Names.Count).IsEqualTo(2);

        ExpectThrow<ArgumentNullException>(() => repository.Register(null!));
        ExpectThrow<ArgumentException>(() => repository.Get(""));
    }

    [Test]
    public async Task In_Memory_Repository_Knows_When_A_Job_Is_Complete()
    {
        var repository = new InMemoryJobRepository();
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters();

        JobExecution fresh = repository.CreateJobExecution("complete-job", parameters, isRestart: false);
        await Assert.That(repository.IsJobComplete(fresh.JobInstance, parameters)).IsFalse();

        fresh.Status = JobStatus.Completed;
        repository.Update(fresh);

        await Assert.That(repository.IsJobComplete(fresh.JobInstance, parameters)).IsTrue();
        // An execution of another instance does not mark this instance as complete.
        JobParameters other = new JobParametersBuilder().AddLong("run.id", 2L).ToJobParameters();
        JobExecution second = repository.CreateJobExecution("complete-job", other, isRestart: false);
        await Assert.That(repository.IsJobComplete(second.JobInstance, parameters)).IsFalse();
        ExpectThrow<ArgumentNullException>(() => repository.IsJobComplete(null!, parameters));
    }

    // ---------- Listener aggregator ----------

    [Test]
    public async Task Listener_Aggregator_Fires_Step_Chunk_And_Retry_Hooks()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        var listener = new CountingListener();
        List<string> written = [];

        IJob job = Batch.Job("listener-job")
            .Steps(
                Batch.Step<string, string>("recorded")
                    .Chunk(2)
                    .Reader(new MemoryItemReader<string>(new[] { "1", "2", "3", "4" }))
                    .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
                    .Writer(new ItemWriterDelegate<string>((chunk, _) =>
                    {
                        foreach (string item in chunk.Span)
                        {
                            written.Add(item);
                        }

                        return ValueTask.CompletedTask;
                    }))
                    .Listener(listener)
                    .ChunkListener(listener)
                    .RetryListener(listener)
                    .Build(repository))
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters(),
            CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        StepExecution step = BatchAssertions.Step(execution, "recorded");

        await Assert.That(written.Count).IsEqualTo(4);
        await Assert.That(step.CommitCount).IsEqualTo(2);
        // Before and after the step.
        await Assert.That(listener.StepHooks).IsEqualTo(2);
        // BeforeChunk runs on every attempt (two full chunks plus the read that signals
        // end of input); AfterChunk runs only when the chunk is not empty.
        await Assert.That(listener.ChunkHooks).IsEqualTo(5);
        // ChunkStep opens and closes one retry sequence per step, once for each phase.
        await Assert.That(listener.Opened).IsEqualTo(3);
        await Assert.That(listener.Closed).IsEqualTo(3);
    }

    [Test]
    public async Task Listener_Aggregator_Fires_The_Chunk_Error_Hook()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        var listener = new CountingListener();

        IJob job = Batch.Job("listener-error")
            .Steps(
                Batch.Step<string, string>("boom")
                    .Chunk(1)
                    .Reader(new MemoryItemReader<string>(new[] { "x" }))
                    .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
                    .Writer(new ItemWriterDelegate<string>((_, _) => throw new InvalidOperationException("échec d'écriture")))
                    .ChunkListener(listener)
                    .Build(repository))
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters(),
            CancellationToken.None);

        BatchAssertions.AssertFailed(execution);
        // The chunk aborts during writing: BeforeChunk is called, but AfterChunk is not.
        await Assert.That(listener.ChunkHooks).IsEqualTo(1);
        await Assert.That(listener.ChunkErrors).IsEqualTo(1);
        // No retry listener is registered here, so Open/Close are not called.
        await Assert.That(listener.Opened).IsEqualTo(0);
        await Assert.That(listener.Closed).IsEqualTo(0);
    }

    [Test]
    public async Task Step_Builder_Rejects_Missing_Listeners()
    {
        StepBuilder<string, string> builder = Batch.Step<string, string>("guards");

        ExpectThrow<ArgumentNullException>(() => builder.Listener(null!));
        ExpectThrow<ArgumentNullException>(() => builder.ChunkListener(null!));
        ExpectThrow<ArgumentNullException>(() => builder.RetryListener(null!));
        ExpectThrow<ArgumentNullException>(() => builder.ItemReadListener<string>(null!));
        ExpectThrow<ArgumentNullException>(() => builder.ItemProcessListener<string, string>(null!));
        ExpectThrow<ArgumentNullException>(() => builder.ItemWriteListener<string>(null!));
        ExpectThrow<ArgumentNullException>(() => builder.SkipListener<string, string>(null!));
    }

    // ---------- Helpers ----------

    /// <summary>Named no-op job used to test repository registration.</summary>
    sealed class NamedJob(string name) : IJob
    {
        public string Name => name;
        public string JobConfigurationName => name;
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
            => new(jobExecution);
    }

    /// <summary>Counts each family of aggregator hooks.</summary>
    sealed class CountingListener
        : IStepExecutionListener, IChunkListener, IRetryListener
    {
        public int StepHooks;
        public int ChunkHooks;
        public int ChunkErrors;
        public int Opened;
        public int Closed;

        public ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepHooks++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepHooks++;
            return ValueTask.CompletedTask;
        }

        public ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkHooks++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkHooks++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken)
        {
            ChunkErrors++;
            return ValueTask.CompletedTask;
        }

        public ValueTask OpenAsync(RetryContext context, CancellationToken cancellationToken)
        {
            Opened++;
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(RetryContext context, CancellationToken cancellationToken)
        {
            Closed++;
            return ValueTask.CompletedTask;
        }
    }

    static void ExpectThrow<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Expected {typeof(TException).Name}.");
    }
}