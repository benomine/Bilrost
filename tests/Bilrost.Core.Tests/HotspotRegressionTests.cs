using System.Collections.Concurrent;
using System.Text;

using Bilrost.Engine;
using Bilrost.Items;
using Bilrost.Testing;

using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Core.Tests;

public sealed class HotspotRegressionTests
{
    [Test]
    public async Task FlatFileWriter_Uses_One_Stream_Write_At_Exact_Buffer_Boundaries()
    {
        var records = Enumerable.Repeat(new string('a', 64), 14)
            .Append(new string('b', 48))
            .Append(new string('c', 64))
            .ToArray();
        await AssertSingleWriteAsync(records, expectedText: string.Concat(records.Select(record => record + "\n")));

        string capacitySizedRecord = new('x', 1023);
        await AssertSingleWriteAsync(
            [capacitySizedRecord],
            expectedText: capacitySizedRecord + "\n");
    }

    [Test]
    public async Task Flow_Build_Flushes_A_Terminal_Split()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("terminal-split")
            .Flow(Batch.Flow("main")
                .Split(branch => branch.Next(Step("branch", repository)))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 1L).ToJobParameters(),
            CancellationToken.None);

        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "branch")).IsTrue();
    }

    [Test]
    public async Task FlowBuilder_Flushes_Pending_Splits_Before_Next_Control_Elements()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var order = new ConcurrentQueue<string>();

        IJob job = Batch.Job("pending-control-splits")
            .Flow(Batch.Flow("main")
                .Next(Step("switch-entry", repository, order))
                .Split(branch => branch.Next(Step("before-switch", repository, order)))
                .Switch("switch-entry", (0, Step("switch-branch", repository, order)))
                .Split(branch => branch.Next(Step("before-decision", repository, order)))
                .Decision(
                    new CompletedDecider(),
                    (ExitStatus.Completed.Code, Step("decision-branch", repository, order)))
                .Split(branch => branch.Next(Step("before-while", repository, order)))
                .While(
                    execution => execution.StepExecutions.All(step => step.StepName != "while-body"),
                    Step("while-body", repository, order))
                .Next(Step("tail", repository, order))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 5L).ToJobParameters(),
            CancellationToken.None);

        string[] expected =
        [
            "switch-entry",
            "before-switch",
            "switch-branch",
            "before-decision",
            "decision-branch",
            "before-while",
            "while-body",
            "tail",
        ];
        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        await Assert.That(order.SequenceEqual(expected)).IsTrue();
    }

    [Test]
    public async Task Flow_Stops_After_A_Step_When_OnCommitted_Does_Not_Match()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("on-committed")
            .Flow(Batch.Flow("main")
                .Next(Step("gate", repository), onCommitted: "CONTINUE")
                .Next(Step("tail", repository))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 2L).ToJobParameters(),
            CancellationToken.None);

        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "gate")).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "tail")).IsFalse();
    }

    [Test]
    public async Task Decision_Stops_The_Flow_When_The_Selected_Step_Fails()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("decision-failure")
            .Flow(Batch.Flow("main")
                .Next(Step("before", repository))
                .Decision(
                    new CompletedDecider(),
                    (ExitStatus.Completed.Code, FailingStep("selected", repository)))
                .Next(Step("tail", repository))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 3L).ToJobParameters(),
            CancellationToken.None);

        await Assert.That(execution.ExitStatus.IsFailed).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "selected")).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "tail")).IsFalse();
    }

    [Test]
    public async Task Split_Stops_The_Flow_When_A_Branch_Fails()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("split-failure")
            .Flow(Batch.Flow("main")
                .Split(branch => branch.Next(FailingStep("failed-branch", repository)))
                .Next(Step("tail", repository))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 7L).ToJobParameters(),
            CancellationToken.None);

        await Assert.That(execution.ExitStatus.IsFailed).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "failed-branch")).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "tail")).IsFalse();
    }

    [Test]
    public async Task Switch_Stops_The_Flow_When_The_Selected_Branch_Fails()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        IJob job = Batch.Job("switch-failure")
            .Flow(Batch.Flow("main")
                .Next(Step("gate", repository))
                .Switch("gate", (0, FailingStep("selected", repository)))
                .Next(Step("tail", repository))
                .Build())
            .Build(repository);

        JobExecution execution = await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 4L).ToJobParameters(),
            CancellationToken.None);

        await Assert.That(execution.ExitStatus.IsFailed).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "selected")).IsTrue();
        await Assert.That(execution.StepExecutions.Any(step => step.StepName == "tail")).IsFalse();
    }

    [Test]
    public async Task Split_MaxSize_Limits_Concurrent_Branches()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var counter = new ActiveStepCounter();

        IJob job = Batch.Job("split-concurrency")
            .Flow(Batch.Flow("main")
                .Split(branch => branch.Next(new GateStep("first", firstStarted, release, counter)), maxSize: 1)
                .Split(branch => branch.Next(new GateStep("second", secondStarted, release, counter)))
                .Build())
            .Build(repository);

        Task<JobExecution> running = harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", 8L).ToJobParameters(),
            CancellationToken.None).AsTask();

        try
        {
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(50);
            bool secondStartedBeforeRelease = secondStarted.Task.IsCompleted;
            release.SetResult();
            JobExecution execution = await running.WaitAsync(TimeSpan.FromSeconds(5));

            await Assert.That(secondStartedBeforeRelease).IsFalse();
            await Assert.That(counter.Maximum).IsEqualTo(1);
            await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private static async Task AssertSingleWriteAsync(string[] records, string expectedText)
    {
        var stream = new WriteCountingStream();
        await using (var writer = new FlatFileItemWriter<string>(
            stream,
            new StringRecordExtractor(),
            new FlatFileWriterOptions { BufferSize = 1024 }))
        {
            await writer.WriteAsync(records, CancellationToken.None);
            await writer.FinishAsync(CancellationToken.None);
            await writer.FinishAsync(CancellationToken.None);
        }

        await Assert.That(stream.WriteCount).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(stream.ToArray())).IsEqualTo(expectedText);
    }

    private static ChunkStep<int, int> Step(
        string name,
        IJobRepository repository,
        ConcurrentQueue<string>? order = null)
        => new(
            name,
            new MemoryItemReader<int>(new int[] { 1 }),
            new ItemProcessorDelegate<int, int>((item, _) => new ValueTask<int>(item)),
            new ItemWriterDelegate<int>((chunk, _) =>
            {
                if (!chunk.IsEmpty)
                {
                    order?.Enqueue(name);
                }

                return ValueTask.CompletedTask;
            }),
            repository,
            chunkSize: 1);

    private static ChunkStep<int, int> FailingStep(string name, IJobRepository repository)
        => new(
            name,
            new MemoryItemReader<int>(new int[] { 1 }),
            new ItemProcessorDelegate<int, int>((_, _) => throw new InvalidOperationException("Expected test failure.")),
            new ItemWriterDelegate<int>((_, _) => ValueTask.CompletedTask),
            repository,
            chunkSize: 1);

    sealed class CompletedDecider : IDecider
    {
        public ExitStatus Decide(StepExecution lastStepExecution, JobExecution jobExecution)
            => ExitStatus.Completed;
    }

    sealed class ActiveStepCounter
    {
        private int _active;
        private int _maximum;

        public int Maximum => Volatile.Read(ref _maximum);

        public void Enter()
        {
            int active = Interlocked.Increment(ref _active);
            int maximum;
            while (active > (maximum = Volatile.Read(ref _maximum))
                && Interlocked.CompareExchange(ref _maximum, active, maximum) != maximum)
            {
            }
        }

        public void Exit() => Interlocked.Decrement(ref _active);
    }

    sealed class GateStep(
        string name,
        TaskCompletionSource started,
        TaskCompletionSource release,
        ActiveStepCounter counter) : IStep
    {
        public string Name => name;

        public async ValueTask<StepExecution> StartAsync(StepExecution stepExecution, CancellationToken cancellationToken)
        {
            counter.Enter();
            started.TrySetResult();
            try
            {
                await release.Task.WaitAsync(cancellationToken);
                stepExecution.Status = StepStatus.Completed;
                stepExecution.ExitStatus = ExitStatus.Completed;
                return stepExecution;
            }
            finally
            {
                counter.Exit();
            }
        }
    }

    sealed class StringRecordExtractor : IRecordExtractor<string>
    {
        public void Extract(string item, Span<char> destination, out int charsWritten)
        {
            item.AsSpan().CopyTo(destination);
            charsWritten = item.Length;
        }
    }

    sealed class WriteCountingStream : MemoryStream
    {
        public int WriteCount { get; private set; }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            WriteCount++;
            return base.WriteAsync(buffer, cancellationToken);
        }
    }
}