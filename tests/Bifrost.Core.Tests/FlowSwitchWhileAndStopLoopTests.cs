using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using Bifrost;
using Bifrost.Engine;
using Bifrost.Items;
using Bifrost.Testing;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Branches de flux peu battues : le switch dont l'étape d'entrée n'est pas déclarée,
/// le switch et le while dont l'étape échoue, l'arrêt demandé observé en tête de la
/// boucle externe du chunk, les constructeurs de <c>NoRetryException</c> et le repli
/// de contexte d'étape quand la repository n'a pas encore de copie persistée.
/// </summary>
[NotInParallel]
public sealed class FlowSwitchWhileAndStopLoopTests
{
    [Test]
    public async Task Switch_Sort_Quand_L_Etape_D_Entre_N_Est_Pas_Declaree()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<int> sink = new();

        IJob job = Batch.Job("flow-switch-missing")
            .Flow(Batch.Flow("main")
                .Next(Step("first", 2, sink, repository))
                .Switch("missing", (0, Step("zero", 1, sink, repository)))
                .Next(Step("tail", 1, sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 51L);

        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "zero")).IsFalse();
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "tail")).IsTrue();
    }

    [Test]
    public async Task Switch_Echoue_Quand_L_Etape_D_Entre_Echoue()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<int> sink = new();

        IJob job = Batch.Job("flow-switch-failure")
            .Flow(Batch.Flow("main")
                .Switch("boom", (0, FailingStep("boom", sink, repository)))
                .Next(Step("tail", 1, sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 52L);

        await Assert.That(execution.ExitStatus.IsFailed).IsTrue();
        StepExecution boom = execution.StepExecutions.First(s => s.StepName == "boom");
        await Assert.That(boom.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(execution.StepExecutions.Any(s => s.StepName == "tail")).IsFalse();
    }

    [Test]
    public async Task While_Echoue_Quand_L_Etape_du_Cycle_Echoue()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        ConcurrentQueue<int> sink = new();

        IJob job = Batch.Job("flow-while-failure")
            .Flow(Batch.Flow("main")
                .While(_ => true, FailingStep("boom", sink, repository))
                .Build())
            .Build(repository);

        JobExecution execution = await RunAsync(harness, job, 53L);

        await Assert.That(execution.ExitStatus.IsFailed).IsTrue();
        await Assert.That(execution.StepExecutions.Count(s => s.StepName == "boom")).IsEqualTo(1);
    }

    [Test]
    public async Task Stop_Demande_Se_Voit_En_Tete_De_La_Boucle_Externe_Du_Chunk()
    {
        LoopJob.Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LoopJob.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using BatchHarness harness = BatchHarness.InMemory();
        harness.RegisterJob<LoopJob>();

        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        DefaultJobLauncher launcher = new(repository, async: true);
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 54L).ToJobParameters();

        JobExecution running = await launcher.StartAsync(harness.Registry.Get("loop-job")!, parameters, CancellationToken.None);
        await LoopJob.Entered.Task;

        bool stopped = await harness.Operator.StopAsync(running.Id, CancellationToken.None);
        await Assert.That(stopped).IsTrue();

        LoopJob.Gate.SetResult();
        JobExecution final = await WaitForInactiveAsync(harness.Explorer, running.Id);

        StepExecution step = harness.Explorer.GetStepExecutions(running.Id)[0];
        // Le premier chunk (taille 1) a été écrit ; l'arrêt se déclare à la tête de la boucle suivante.
        await Assert.That(step.Status).IsEqualTo(StepStatus.Skipped);
        await Assert.That(step.ExitStatus.IsStopped).IsTrue();
        await Assert.That(step.ReadCount).IsEqualTo(2);
        await Assert.That(step.WriteCount).IsEqualTo(2);
        await Assert.That(final.ExitStatus.IsStopped).IsTrue();
    }

    [Test]
    public async Task Constructeurs_NoRetry_Purent_Le_Message_Et_L_Exception_Interieure()
    {
        NoRetryException single = new("politique refuse la reprise");
        await Assert.That(single.Message).IsEqualTo("politique refuse la reprise");
        await Assert.That(single.InnerException).IsNull();

        InvalidOperationException inner = new("cause");
        NoRetryException wrapped = new("politique refuse la reprise", inner);
        bool same = ReferenceEquals(wrapped.InnerException, inner);
        await Assert.That(same).IsTrue();
    }

    [Test]
    public async Task Contexte_Etape_Renvoie_L_Exemplaire_De_L_Etape_Quand_Rien_N_Est_Persiste()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 55L).ToJobParameters();
        JobExecution job = repository.CreateJobExecution("context-fallback-job", parameters, false);
        var configuration = new StepConfiguration("fallback-step", "context-fallback-job", parameters, (int)job.Id, "context-fallback-job");
        // Id inconnu de la repository : rien n'est persisté, la lecture retombe sur le contexte de l'étape.
        StepExecution step = new(new StepExecutionId(9999L), job, configuration);
        step.ExecutionContext.Put("offset", 7L);

        ExecutionContext snapshot = repository.GetStepExecutionContext(step);
        await Assert.That(snapshot.GetAsLong("offset")).IsEqualTo(7L);
        await Assert.That(snapshot.Contains("offset")).IsTrue();
    }

    private static ChunkStep<int, int> Step(string name, int items, ConcurrentQueue<int> sink, IJobRepository repository)
        => new(
            name,
            new MemoryItemReader<int>(Enumerable.Range(1, items).ToArray()),
            new ItemProcessorDelegate<int, int>((item, _) => new ValueTask<int>(item)),
            new ItemWriterDelegate<int>((chunk, _) =>
            {
                foreach (int value in chunk.Span)
                {
                    sink.Enqueue(value);
                }

                return ValueTask.CompletedTask;
            }),
            repository,
            chunkSize: 2);

    private static ChunkStep<int, int> FailingStep(string name, ConcurrentQueue<int> sink, IJobRepository repository)
        => new(
            name,
            new MemoryItemReader<int>(new int[] { 1, 2 }),
            new ItemProcessorDelegate<int, int>((_, _) => throw new InvalidOperationException("boom")),
            new ItemWriterDelegate<int>((chunk, _) =>
            {
                foreach (int value in chunk.Span)
                {
                    sink.Enqueue(value);
                }

                return ValueTask.CompletedTask;
            }),
            repository,
            chunkSize: 2);

    private static async Task<JobExecution> RunAsync(BatchHarness harness, IJob job, long runId)
        => await harness.Launcher.StartAsync(
            job,
            new JobParametersBuilder().AddLong("run.id", runId).ToJobParameters(),
            CancellationToken.None);

    private static async Task<JobExecution> WaitForInactiveAsync(IJobExplorer explorer, long id)
    {
        JobExecution execution = explorer.GetJobExecution(id)!;
        Stopwatch watch = Stopwatch.StartNew();
        while (execution.Active && watch.ElapsedMilliseconds < 10_000)
        {
            await Task.Delay(10);
            execution = explorer.GetJobExecution(id)!;
        }

        return execution;
    }

    /// <summary>Job d'un chunk de taille 1 : la deuxième lecture attend une barrière.</summary>
    sealed class LoopJob : IJob
    {
        public static TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly IJobRepository _repository;

        public LoopJob(IJobRepository repository) => _repository = repository;

        public string Name => "loop-job";
        public string JobConfigurationName => "loop-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            ChunkStep<int, int> step = new(
                "loop",
                new GatedReader(),
                new ItemProcessorDelegate<int, int>((item, _) => new ValueTask<int>(item)),
                new ItemWriterDelegate<int>((chunk, _) =>
                {
                    Written += chunk.Length;
                    return ValueTask.CompletedTask;
                }),
                _repository,
                chunkSize: 1);
            return new JobRunner(Name, [step], _repository).StartAsync(jobExecution, cancellationToken);
        }

        public static int Written;

        sealed class GatedReader : IItemReader<int>
        {
            private int _calls;

            public async ValueTask<int> ReadAsync(CancellationToken cancellationToken)
            {
                if (_calls == 1)
                {
                    Entered.SetResult();
                    await Gate.Task;
                }

                _calls++;
                return _calls <= 2 ? _calls : 0;
            }
        }
    }
}
