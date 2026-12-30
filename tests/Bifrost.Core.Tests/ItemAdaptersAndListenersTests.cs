using Bifrost.Engine;
using Bifrost.Testing;

using Microsoft.Extensions.DependencyInjection;

using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests des blocs de construction des items : écrivain composite (éventail dans l'ordre),
/// adaptateur de callback sur span, reader sur flux async (épuisement), buffer de chunk
/// (AddRange et overflow), durée d'un step, registre in-memory des jobs (Register/Names/
/// IsJobComplete) et agrégateur de listeners (step, chunk, retry) sur un step exécuté.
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
        // Une seule factory appelée pendant le drainage.
        await Assert.That(created).IsEqualTo(1);

        // Le reader ne garde pas l'énumérateur après l'épuisement : il rouvre la source.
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

        // Sans heure de départ, la durée est nulle.
        await Assert.That(pending.Duration.Milliseconds).IsEqualTo(0L);

        pending.StartTime = new DateTimeOffset(2024, 3, 1, 12, 0, 0, TimeSpan.Zero);
        pending.EndTime = pending.StartTime.Value + TimeSpan.FromSeconds(2);
        await Assert.That(pending.Duration.Milliseconds).IsEqualTo(2000L);

        // En cours, la fin est implicite (UtcNow) : la durée est positive.
        StepExecution running = repository.CreateStepExecution(job, new StepConfiguration("live", "duration-job", JobParameters.Empty, 0), isRestart: false);
        running.StartTime = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(1);
        await Assert.That(pending.Duration.ToTimeSpan()).IsEqualTo(TimeSpan.FromSeconds(2));
        await Assert.That(running.Duration.Milliseconds).IsGreaterThan(1000L);
        await Assert.That(running.Duration.ToString()).IsNotEmpty();
    }

    // ---------- InMemoryJobRepository : registre ----------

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
        // Une exécution d'une autre instance ne rend pas cette instance complète.
        JobParameters other = new JobParametersBuilder().AddLong("run.id", 2L).ToJobParameters();
        JobExecution second = repository.CreateJobExecution("complete-job", other, isRestart: false);
        await Assert.That(repository.IsJobComplete(second.JobInstance, parameters)).IsFalse();
        ExpectThrow<ArgumentNullException>(() => repository.IsJobComplete(null!, parameters));
    }

    // ---------- Agrégateur de listeners ----------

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
        // Avant/après le step.
        await Assert.That(listener.StepHooks).IsEqualTo(2);
        // BeforeChunk sur chaque tentative (2 chunks pleins + la lecture qui donne la fin
        // d'entrée), AfterChunk seulement quand le chunk n'est pas vide.
        await Assert.That(listener.ChunkHooks).IsEqualTo(5);
        // Le ChunkStep ouvre et ferme une seule série de retry par step, une par phase.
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
        // Le chunk avorte à l'écriture : BeforeChunk appelé, AfterChunk jamais.
        await Assert.That(listener.ChunkHooks).IsEqualTo(1);
        await Assert.That(listener.ChunkErrors).IsEqualTo(1);
        // Aucun retry listener enregistré ici : Open/Close ne sont pas appelés.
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

    /// <summary>Job nommé sans corps, pour tester le registre du repository.</summary>
    sealed class NamedJob(string name) : IJob
    {
        public string Name => name;
        public string JobConfigurationName => name;
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
            => new(jobExecution);
    }

    /// <summary>Compte chaque famille de hooks de l'agrégateur.</summary>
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
