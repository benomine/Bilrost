using Bifrost.Engine;
using Bifrost.Testing;

using Microsoft.Extensions.DependencyInjection;

using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests des chemins collectifs de l'agrégateur de listeners (plusieurs listeners du même
/// type : les boucles de BeforeStep/AfterStep/BeforeChunk/AfterChunk/AfterChunkError) et
/// des messages d'échec des helpers d'assertion <see cref="BatchAssertions" />, qui sont la
/// surface publique de la bibliothèque de test.
/// </summary>
[NotInParallel]
public sealed class ListenerFanOutAndAssertionGuardTests
{
    // ---------- Fan-out de l'agrégateur ----------

    [Test]
    public async Task Aggregator_Fans_Out_Every_Hook_To_All_Registered_Listeners()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        var first = new CountingListener();
        var second = new CountingListener();
        List<string> written = [];

        IJob job = Batch.Job("fan-out")
            .Steps(
                Batch.Step<string, string>("multi")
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
                    .Listener(first)
                    .Listener(second)
                    .ChunkListener(first)
                    .ChunkListener(second)
                    .RetryListener(first)
                    .RetryListener(second)
                    .Build(repository))
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters(),
            CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);

        await Assert.That(written.Count).IsEqualTo(4);
        // Chaque listener voit les mêmes hooks : les boucles de l'agrégateur sont parcourues.
        await Assert.That(first.StepHooks).IsEqualTo(2);
        await Assert.That(second.StepHooks).IsEqualTo(2);
        await Assert.That(first.ChunkHooks).IsEqualTo(5);
        await Assert.That(second.ChunkHooks).IsEqualTo(5);
        await Assert.That(first.Opened).IsEqualTo(3);
        await Assert.That(second.Opened).IsEqualTo(3);
        await Assert.That(first.Closed).IsEqualTo(3);
        await Assert.That(second.Closed).IsEqualTo(3);
    }

    [Test]
    public async Task Aggregator_Fans_Out_The_Chunk_Error_To_Every_Chunk_Listener()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        var first = new CountingListener();
        var second = new CountingListener();

        IJob job = Batch.Job("fan-out-error")
            .Steps(
                Batch.Step<string, string>("boom")
                    .Chunk(1)
                    .Reader(new MemoryItemReader<string>(new[] { "x" }))
                    .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
                    .Writer(new ItemWriterDelegate<string>((_, _) => throw new InvalidOperationException("échec d'écriture")))
                    .ChunkListener(first)
                    .ChunkListener(second)
                    .Build(repository))
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters(),
            CancellationToken.None);

        BatchAssertions.AssertFailed(execution);

        await Assert.That(first.ChunkErrors).IsEqualTo(1);
        await Assert.That(second.ChunkErrors).IsEqualTo(1);
        await Assert.That(first.ChunkHooks).IsEqualTo(1);
        await Assert.That(second.ChunkHooks).IsEqualTo(1);
    }

    // ---------- BatchAssertions : messages d'échec ----------

    [Test]
    public async Task Assert_Completed_Rejects_A_Failed_Job_And_A_Non_Completed_Exit()
    {
        var repository = new InMemoryJobRepository();
        JobExecution failed = repository.CreateJobExecution("guard-job", JobParameters.Empty, isRestart: false);
        failed.Status = JobStatus.Failed;
        failed.ExitStatus = ExitStatus.Failed;

        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertCompleted(failed));

        // Le step est terminé mais l'exit status n'est pas COMPLETED.
        JobExecution stopped = repository.CreateJobExecution("guard-job", JobParameters.Empty, isRestart: false);
        stopped.Status = JobStatus.Completed;
        stopped.ExitStatus = ExitStatus.Stopped;

        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertCompleted(stopped));

        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertCompleted(null!));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertFailed(null!));
    }

    [Test]
    public async Task Assert_Step_Counts_Rejects_Wrong_Read_And_Write()
    {
        var repository = new InMemoryJobRepository();
        JobExecution job = repository.CreateJobExecution("counts-job", JobParameters.Empty, isRestart: false);
        StepExecution step = repository.CreateStepExecution(job, new StepConfiguration("counts", "counts-job", JobParameters.Empty, 0), isRestart: false);

        step.Status = StepStatus.Completed;
        step.IncrementReadCount();
        step.IncrementWriteCount(1);
        step.IncrementWriteCount(1);

        // Le bon couple passe, puis chaque désaccord lève avec son message.
        BatchAssertions.AssertStepCounts(step, 1, 2);
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepCounts(step, 2, 2));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepCounts(step, 1, 1));

        step.Status = StepStatus.Failed;
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepCounts(step, 1, 2));

        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertStepCounts(null!, 1, 2));
    }

    [Test]
    public async Task Assert_Step_Skipped_Rejects_A_Step_That_Wrote()
    {
        var repository = new InMemoryJobRepository();
        JobExecution job = repository.CreateJobExecution("skipped-job", JobParameters.Empty, isRestart: false);
        StepExecution step = repository.CreateStepExecution(job, new StepConfiguration("skipped", "skipped-job", JobParameters.Empty, 0), isRestart: false);

        step.Status = StepStatus.Skipped;
        BatchAssertions.AssertStepSkipped(step);

        step.IncrementWriteCount(1);
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepSkipped(step));

        step.Status = StepStatus.Completed;
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepSkipped(step));

        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertStepSkipped(null!));
    }

    [Test]
    public async Task Step_Assertion_Rejects_A_Step_Name_That_Is_Not_Present()
    {
        var repository = new InMemoryJobRepository();
        JobExecution job = repository.CreateJobExecution("lookup-job", JobParameters.Empty, isRestart: false);
        repository.CreateStepExecution(job, new StepConfiguration("present", "lookup-job", JobParameters.Empty, 0), isRestart: false);

        StepExecution found = BatchAssertions.Step(job, "present");
        await Assert.That(found.StepName).IsEqualTo("present");

        ExpectThrow<InvalidOperationException>(() => BatchAssertions.Step(job, "missing"));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.Step(null!, "present"));
    }

    [Test]
    public async Task Job_Parameter_Default_Constructor_Leaves_The_Standard_Values()
    {
        var empty = new JobParameter();

        await Assert.That(empty.Name).IsEqualTo(string.Empty);
        await Assert.That(empty.Value).IsNull();
        await Assert.That(empty.Type).IsEqualTo(JobParameterType.String);
        await Assert.That(empty.Identifying).IsTrue();

        var typed = new JobParameter("run.id", 7L, JobParameterType.Long, identifying: false);
        await Assert.That(typed.Name).IsEqualTo("run.id");
        await Assert.That(typed.Identifying).IsFalse();
        await Assert.That(typed.Type).IsEqualTo(JobParameterType.Long);
    }

    // ---------- Helper ----------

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
