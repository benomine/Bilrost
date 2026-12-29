using System.Collections.Concurrent;

using Bifrost.Engine;
using Bifrost.Testing;

using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Core.Tests;

/// <summary>
/// Tests de la voie fluent : FlowBuilder (séquence Next, Split parallèle avec maxSize,
/// Decision par état, Switch par exit count, While), JobBuilder (Steps/Flow/Listener/
/// Incrementer), l'agrégateur de listeners du ChunkStep, et les politiques retry / skip.
/// Les steps écrivent dans un sink partagé : la classe est sérialisée.
/// </summary>
[NotInParallel]
public class FlowBuilderTests
{
    // ---------- FlowBuilder : séquence ----------

    [Test]
    public async Task Flow_Runs_Steps_In_Order()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-sequence")
            .Flow(Batch.Flow("main").Next(Step("a", 2, sink, repository)).Next(Step("b", 3, sink, repository)).Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 1);

        BatchAssertions.AssertCompleted(execution);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "a"), 2, 2);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "b"), 3, 3);
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "main")).IsEqualTo(1);
        await Assert.That(sink.Count).IsEqualTo(5);
    }

    [Test]
    public async Task Flow_Stops_After_A_Failed_Step()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-failure")
            .Flow(Batch.Flow("main").Next(ThrowingStep("boom", repository)).Next(Step("after", 2, sink, repository)).Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 2);

        BatchAssertions.AssertFailed(execution);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "after")).IsFalse();
        await Assert.That(sink.Count).IsEqualTo(0);
    }

    // ---------- Split ----------

    [Test]
    public async Task Consecutive_Splits_Run_As_One_Parallel_Group()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-split")
            .Flow(Batch.Flow("main")
                .Split(b => b.Next(Step("left", 2, sink, repository)))
                .Split(b => b.Next(Step("right", 3, sink, repository)))
                .Next(Step("tail", 1, sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 3);

        BatchAssertions.AssertCompleted(execution);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "left"), 2, 2);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "right"), 3, 3);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "tail"), 1, 1);
        await Assert.That(sink.Count).IsEqualTo(6);
    }

    [Test]
    public async Task Split_MaxSize_Runs_Every_Branch()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-split-limited")
            .Flow(Batch.Flow("main")
                .Split(b => b.Next(Step("one", 1, sink, repository)), maxSize: 1)
                .Split(b => b.Next(Step("two", 1, sink, repository)))
                .Split(b => b.Next(Step("three", 1, sink, repository)))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 4);

        BatchAssertions.AssertCompleted(execution);
        await Assert.That(sink.Count).IsEqualTo(3);
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "main")).IsEqualTo(1);
    }

    // ---------- Decision ----------

    [Test]
    public async Task Decision_Runs_The_Step_Of_The_Matching_State()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-decision")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Decision(new WriteCountDecider(2), ("full", Step("full-step", 1, sink, repository)), ("empty", Step("empty-step", 1, sink, repository)))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 5);

        BatchAssertions.AssertCompleted(execution);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "full-step"), 1, 1);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "empty-step")).IsFalse();
    }

    [Test]
    public async Task Decision_With_Unmatched_State_Continues_The_Sequence()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-decision-default")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Decision(new WriteCountDecider(99), ("full", Step("full-step", 1, sink, repository)))
                .Next(Step("tail", 1, sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 6);

        BatchAssertions.AssertCompleted(execution);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "full-step")).IsFalse();
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "tail"), 1, 1);
    }

    // ---------- Switch ----------

    [Test]
    public async Task Switch_Picks_The_Branch_Matching_The_Exit_Count()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        // La seconde exécution de "first" par le switch est Skipped (règle de reprise sur la
        // même instance de job), donc l'ExitCount visible du switch vaut 0.
        IJob job = Batch.Job("flow-switch")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Switch("first", (0, Step("zero", 1, sink, repository)), (null, Step("fallback", 1, sink, repository)))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 7);

        BatchAssertions.AssertCompleted(execution);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "zero"), 1, 1);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "fallback")).IsFalse();
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "first")).IsEqualTo(2);
        await Assert.That(execution.StepExecutions.First(s => s.StepName == "first").Status).IsEqualTo(StepStatus.Completed);
        await Assert.That(execution.StepExecutions.Last(s => s.StepName == "first").Status).IsEqualTo(StepStatus.Skipped);
    }

    [Test]
    public async Task Switch_Uses_The_Default_Branch_On_Unmatched_Count()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-switch-default")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Switch("first", (5, Step("five", 1, sink, repository)), (null, Step("fallback", 1, sink, repository)))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 8);

        BatchAssertions.AssertCompleted(execution);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "five")).IsFalse();
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "fallback"), 1, 1);
    }

    [Test]
    public async Task Switch_Without_Matching_Branch_Continues_The_Flow()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("flow-switch-none")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Switch("first", (5, Step("five", 1, sink, repository)))
                .Next(Step("tail", 1, sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 9);

        BatchAssertions.AssertCompleted(execution);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "five")).IsFalse();
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "tail"), 1, 1);
    }

    // ---------- While ----------

    [Test]
    public async Task While_Loops_Until_The_Condition_Fails()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        int iterations = 0;

        IStep body = Step("body", 1, sink, repository, b => b.Listener(new CountingListener(() => iterations++)));

        // La condition porte sur le nombre d'exécutions du step : les itérations 2 et 3
        // sont Skipped par la règle de reprise, le listener n'est donc appelé qu'une fois.
        IJob job = Batch.Job("flow-while")
            .Flow(Batch.Flow("main").While(job => job.StepExecutions.Count(s => s.StepName == "body") < 3, body).Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 10);

        BatchAssertions.AssertCompleted(execution);
        // Trois passages dans la boucle : les deux premiers exécutent le corps (le reader
        // est épuisé dès le second, donc rien n'est écrit), le troisième est Skipped par la
        // règle de reprise sur la même instance de job.
        await Assert.That(iterations).IsEqualTo(2);
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "body")).IsEqualTo(3);
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "body" && s.Status == StepStatus.Completed)).IsEqualTo(2);
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "body" && s.Status == StepStatus.Skipped)).IsEqualTo(1);
        await Assert.That(sink.Count).IsEqualTo(1);
    }

    // ---------- JobBuilder ----------

    [Test]
    public async Task Job_Runs_Plain_Steps_Then_A_Flow_Step()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        JobRecordingListener listener = new();

        IJob job = Batch.Job("mixed-job")
            .Steps(Step("plain", 2, sink, repository))
            .Flow(Batch.Flow("inner").Next(Step("inner-step", 3, sink, repository)).Build())
            .Listener(listener)
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 11);

        BatchAssertions.AssertCompleted(execution);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "plain"), 2, 2);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "inner-step"), 3, 3);
        await Assert.That(listener.Before).IsEqualTo(1);
        await Assert.That(listener.After).IsEqualTo(1);
        // Le flow s'expose comme un step nommé d'après l'identifiant du flow ("inner"),
        // en plus du step ordinaire et du step interne.
        await Assert.That(execution.StepExecutions.Count).IsEqualTo(3);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "inner")).IsTrue();
    }

    [Test]
    public async Task Run_Incrementer_Creates_A_New_Job_Instance()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("incremented")
            .Steps(Step("step", 1, sink, repository))
            .Incrementer(new RunIdIncrementer())
            .Build(repository);

        await RunAsync(harness, job, 12);
        JobExecution second = await RunAsync(harness, job, 13);

        await Assert.That(second.JobParameters.GetAsLong("run.id")).IsEqualTo(13);
        await Assert.That(harness.Explorer.GetJobInstanceCount("incremented")).IsEqualTo(2);
    }

    [Test]
    public async Task Restart_Skips_The_Steps_Already_Completed_In_The_Flow()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();

        IJob job = Batch.Job("restartable-flow")
            .Flow(Batch.Flow("main").Next(Step("x", 2, sink, repository)).Next(Step("y", 1, sink, repository)).Build())
            .Build(repository);

        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 14).ToJobParameters();
        await harness.Launcher.StartAsync(job, parameters, CancellationToken.None);
        sink.Clear();

        JobExecution second = await harness.Launcher.StartAsync(job, parameters, CancellationToken.None);

        BatchAssertions.AssertCompleted(second);
        // Le flow est lui-même un step : sa dernière exécution est Completed, donc la
        // seconde exécution est Skipped et les steps internes ne sont jamais créés.
        BatchAssertions.AssertStepSkipped(BatchAssertions.Step(second, "main"));
        await Assert.That(second.StepExecutions.Count(s => s.StepName == "x")).IsEqualTo(0);
        await Assert.That(sink.Count).IsEqualTo(0);
    }

    // ---------- Listeners ----------

    [Test]
    public async Task All_Step_Listeners_Are_Invoked()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        RecordingListener listener = new();

        IJob job = Batch.Job("listener-job")
            .Steps(Batch.Step<string, string>("recorded")
                .Chunk(2)
                .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c", "d" }))
                .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item == "c" ? null : item)))
                .Writer(new ItemWriterDelegate<string>((chunk, _) =>
                {
                    foreach (string s in chunk.Span)
                    {
                        sink.Enqueue(s);
                    }

                    return ValueTask.CompletedTask;
                }))
                .Listener(listener)
                .ChunkListener(listener)
                .ItemReadListener<string>(listener)
                .ItemProcessListener<string, string>(listener)
                .ItemWriteListener<string>(listener)
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 15);

        BatchAssertions.AssertCompleted(execution);
        StepExecution step = BatchAssertions.Step(execution, "recorded");
        await Assert.That(step.ReadCount).IsEqualTo(4);
        await Assert.That(step.WriteCount).IsEqualTo(3);
        await Assert.That(step.FilterCount).IsEqualTo(1);
        await Assert.That(step.CommitCount).IsEqualTo(2);
        await Assert.That(listener.StepEvents).IsEqualTo(2);
        // 2 chunks ouverts et commités (le 3e item filtre, la fin d'entrée clôt le 2e chunk),
        // 4 écritures (2 chunks x 2 hooks), 5 lectures (4 items + la fin d'entrée),
        // 8 traitement (2 hooks x 4 items).
        await Assert.That(listener.ChunkEvents).IsEqualTo(4);
        await Assert.That(listener.ReadEvents).IsEqualTo(5);
        await Assert.That(listener.ProcessEvents).IsEqualTo(4);
        await Assert.That(listener.WriteEvents).IsEqualTo(4);
        await Assert.That(sink.Count).IsEqualTo(3);
    }

    // ---------- Retry / Skip ----------

    [Test]
    public async Task Retry_Recovers_The_Item_On_The_Second_Attempt()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        int attempts = 0;

        IJob job = Batch.Job("retry-job")
            .Steps(Batch.Step<string, string>("flaky")
                .Chunk(1)
                .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c" }))
                .Processor(new ItemProcessorDelegate<string, string>((item, _) =>
                {
                    if (item == "b" && ++attempts < 2)
                    {
                        throw new BoomException("transitoire");
                    }

                    return new ValueTask<string?>(item);
                }))
                .Writer(new ItemWriterDelegate<string>((chunk, _) =>
                {
                    foreach (string s in chunk.Span)
                    {
                        sink.Enqueue(s);
                    }

                    return ValueTask.CompletedTask;
                }))
                .Retry<BoomException>(2)
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 16);

        BatchAssertions.AssertCompleted(execution);
        StepExecution step = BatchAssertions.Step(execution, "flaky");
        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(step.WriteCount).IsEqualTo(3);
        await Assert.That(step.ProcessSkipCount).IsEqualTo(0);
        await Assert.That(step.RollbackCount).IsEqualTo(0);
        await Assert.That(step.CommitCount).IsEqualTo(3);
    }

    [Test]
    public async Task Retry_Limit_Exceeded_Fails_The_Step()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("retry-exhausted")
            .Steps(Batch.Step<string, string>("doomed")
                .Chunk(1)
                .Reader(new MemoryItemReader<string>(new string[] { "a" }))
                .Processor(new ItemProcessorDelegate<string, string>((_, _) => throw new BoomException("permanent")))
                .Writer(new ItemWriterDelegate<string>((_, _) => ValueTask.CompletedTask))
                .Retry<BoomException>(2)
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 17);

        BatchAssertions.AssertFailed(execution);
        StepExecution step = BatchAssertions.Step(execution, "doomed");
        await Assert.That(step.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(step.ExitStatus.IsFailed).IsTrue();
        await Assert.That(execution.FailureExceptions.Count).IsGreaterThan(0);
    }

    [Test]
    public async Task Skip_Within_The_Limit_Commits_The_Step()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        int skips = 0;

        IJob job = Batch.Job("skip-job")
            .Steps(Batch.Step<string, string>("skippy")
                .Chunk(2)
                .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c" }))
                .Processor(new ItemProcessorDelegate<string, string>((item, _) =>
                {
                    if (item == "b")
                    {
                        throw new BoomException("item invalide");
                    }

                    return new ValueTask<string?>(item);
                }))
                .Writer(new ItemWriterDelegate<string>((chunk, _) =>
                {
                    foreach (string s in chunk.Span)
                    {
                        sink.Enqueue(s);
                    }

                    return ValueTask.CompletedTask;
                }))
                .Skip<BoomException>(1)
                .SkipListener<string, string>(new CountingSkipListener(() => skips++))
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 18);

        BatchAssertions.AssertCompleted(execution);
        StepExecution step = BatchAssertions.Step(execution, "skippy");
        await Assert.That(step.ProcessSkipCount).IsEqualTo(1);
        await Assert.That(step.WriteCount).IsEqualTo(2);
        await Assert.That(skips).IsEqualTo(1);
    }

    [Test]
    public async Task Skip_Limit_Exceeded_Fails_The_Step()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        int skips = 0;

        IJob job = Batch.Job("skip-exhausted")
            .Steps(Batch.Step<string, string>("skippy")
                .Chunk(2)
                .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c" }))
                .Processor(new ItemProcessorDelegate<string, string>((item, _) =>
                {
                    if (item is "b" or "c")
                    {
                        throw new BoomException("item invalide");
                    }

                    return new ValueTask<string?>(item);
                }))
                .Writer(new ItemWriterDelegate<string>((chunk, _) => ValueTask.CompletedTask))
                .Skip<BoomException>(1)
                .SkipListener<string, string>(new CountingSkipListener(() => skips++))
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 19);

        BatchAssertions.AssertFailed(execution);
        StepExecution step = BatchAssertions.Step(execution, "skippy");
        await Assert.That(step.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(step.ProcessSkipCount).IsEqualTo(1);
        await Assert.That(step.WriteCount).IsEqualTo(0);
        await Assert.That(step.CommitCount).IsEqualTo(0);
        await Assert.That(skips).IsEqualTo(1);
    }

    [Test]
    public async Task Write_Failure_Rollbacks_The_Chunk_Then_Fails_On_The_Next_One()
    {
        await using var harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<string> sink = new();
        RecordingListener listener = new();

        IJob job = Batch.Job("write-skip")
            .Steps(Batch.Step<string, string>("writer")
                .Chunk(2)
                .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c" }))
                .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
                .Writer(new ItemWriterDelegate<string>((chunk, _) =>
                {
                    foreach (string s in chunk.Span)
                    {
                        sink.Enqueue(s);
                    }

                    throw new BoomException("panne d'écriture");
                }))
                .Skip<BoomException>(1)
                .ChunkListener(listener)
                .ItemWriteListener<string>(listener)
                .Build(repository))
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 20);

        BatchAssertions.AssertFailed(execution);
        StepExecution step = BatchAssertions.Step(execution, "writer");
        await Assert.That(step.WriteSkipCount).IsEqualTo(1);
        await Assert.That(step.RollbackCount).IsEqualTo(2);
        await Assert.That(step.WriteCount).IsEqualTo(0);
        await Assert.That(step.CommitCount).IsEqualTo(1);
        await Assert.That(listener.ChunkErrors).IsEqualTo(2);
        await Assert.That(listener.WriteErrors).IsEqualTo(2);
        await Assert.That(sink.Count).IsEqualTo(3);
    }

    // ---------- Gardes ----------

    [Test]
    public Task Step_Build_Requires_Reader_Processor_And_Writer()
    {
        StepBuilder<string, string> builder = Batch.Step<string, string>("incomplete");
        AssertThrows<InvalidOperationException>(() => builder.Build(new InMemoryJobRepository()));
        return Task.CompletedTask;
    }

    [Test]
    public Task Chunk_Size_Must_Be_Positive()
    {
        AssertThrows<ArgumentOutOfRangeException>(() => Batch.Step<string, string>("negatif").Chunk(0));
        return Task.CompletedTask;
    }

    [Test]
    public Task Step_Name_Must_Not_Be_Empty()
    {
        AssertThrows<ArgumentException>(() => new StepBuilder<string, string>(""));
        return Task.CompletedTask;
    }

    [Test]
    public Task Flow_Switch_Requires_A_Step_Name()
    {
        AssertThrows<ArgumentException>(() => new FlowBuilder("f").Switch(string.Empty, (1, FakeStep("x"))));
        return Task.CompletedTask;
    }

    [Test]
    public Task Flow_Id_Must_Not_Be_Empty()
    {
        AssertThrows<ArgumentException>(() => new FlowBuilder(""));
        return Task.CompletedTask;
    }

    // ---------- Helpers ----------

    sealed class BoomException : Exception
    {
        public BoomException(string message) : base(message)
        {
        }
    }

    static async Task<JobExecution> RunAsync(BatchHarness harness, IJob job, long runId)
        => await harness.Launcher.StartAsync(job, new JobParametersBuilder().AddLong("run.id", runId).ToJobParameters(), CancellationToken.None);

    static IStep Step(string name, int items, ConcurrentQueue<string> sink, IJobRepository repository, Action<StepBuilder<string, string>>? configure = null)
    {
        StepBuilder<string, string> builder = Batch.Step<string, string>(name)
            .Reader(new MemoryItemReader<string>(Enumerable.Range(1, items).Select(i => $"{name}-{i}").ToArray()))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) =>
            {
                foreach (string s in chunk.Span)
                {
                    sink.Enqueue(s);
                }

                return ValueTask.CompletedTask;
            }));

        configure?.Invoke(builder);
        return builder.Build(repository);
    }

    static IStep ThrowingStep(string name, IJobRepository repository)
        => Batch.Step<string, string>(name)
            .Reader(new MemoryItemReader<string>(new string[] { "x" }))
            .Processor(new ItemProcessorDelegate<string, string>((_, _) => throw new BoomException("step en échec")))
            .Writer(new ItemWriterDelegate<string>((_, _) => ValueTask.CompletedTask))
            .Build(repository);

    static IStep FakeStep(string name)
        => Batch.Step<string, string>(name)
            .Reader(new MemoryItemReader<string>(new string[] { "x" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((_, _) => ValueTask.CompletedTask))
            .Build(new InMemoryJobRepository());

    /// <summary>Renvoie l'état "full" quand le dernier step a écrit le nombre attendu d'items.</summary>
    sealed class WriteCountDecider(int expected) : IDecider
    {
        public ExitStatus Decide(StepExecution lastStepExecution, JobExecution jobExecution)
            => lastStepExecution.WriteCount == expected ? new ExitStatus("full") : new ExitStatus("empty");
    }

    /// <summary>Listener de step qui appelle un actionnaire à chaque fin de step.</summary>
    sealed class CountingListener(Action after) : IStepExecutionListener
    {
        public ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            after();
            return ValueTask.CompletedTask;
        }
    }

    sealed class CountingSkipListener(Action skip) : ISkipListener<string, string>
    {
        public ValueTask SkipAsync(StepExecution execution, string item, Exception exception, CancellationToken cancellationToken)
        {
            skip();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Enregistre tous les hooks : step, chunk, lecture, traitement, écriture.</summary>
    sealed class RecordingListener
        : IStepExecutionListener, IChunkListener, IItemReadListener<string>,
          IItemProcessListener<string, string>, IItemWriteListener<string>
    {
        public int StepEvents;
        public int ChunkEvents;
        public int ChunkErrors;
        public int ReadEvents;
        public int ProcessEvents;
        public int WriteEvents;
        public int WriteErrors;

        public ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken)
        {
            ChunkErrors++;
            return ValueTask.CompletedTask;
        }

        public ValueTask BeforeReadAsync(StepExecution execution, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterReadAsync(StepExecution execution, string? item, CancellationToken cancellationToken)
        {
            ReadEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask OnReadErrorAsync(StepExecution execution, Exception exception, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask BeforeProcessAsync(StepExecution execution, string item, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterProcessAsync(StepExecution execution, string item, string? result, CancellationToken cancellationToken)
        {
            ProcessEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask OnProcessErrorAsync(StepExecution execution, string item, Exception exception, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask BeforeWriteAsync(StepExecution execution, ReadOnlyMemory<string> items, CancellationToken cancellationToken)
        {
            WriteEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterWriteAsync(StepExecution execution, ReadOnlyMemory<string> items, CancellationToken cancellationToken)
        {
            WriteEvents++;
            return ValueTask.CompletedTask;
        }

        public ValueTask OnWriteErrorAsync(StepExecution execution, ReadOnlyMemory<string> items, Exception exception, CancellationToken cancellationToken)
        {
            WriteErrors++;
            return ValueTask.CompletedTask;
        }
    }

    sealed class JobRecordingListener : IJobExecutionListener
    {
        public int Before;
        public int After;

        public ValueTask BeforeJobAsync(JobExecution execution, CancellationToken cancellationToken)
        {
            Before++;
            return ValueTask.CompletedTask;
        }

        public ValueTask AfterJobAsync(JobExecution execution, CancellationToken cancellationToken)
        {
            After++;
            return ValueTask.CompletedTask;
        }
    }

    static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }
}
