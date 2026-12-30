using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Bifrost;
using Bifrost.Data;
using Bifrost.Data.Sqlite;
using Bifrost.Engine;
using Bifrost.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Chemins d'arrêt demandé du moteur (le chunk abandonne en cours de lecture, l'étape
/// passe en Skipped/Stopped), chunk dont toutes les items sont filtrées, et les branches
/// relationnelles de repli INSERT quand l'UPDATE ne touche plus la ligne de contexte.
/// </summary>
[NotInParallel]
public sealed class StopFilterAndRelationalGapsTests
{
    [Test]
    public async Task Stop_Demande_Abandonne_Le_Chunk_Et_Met_L_Etape_En_Stopped()
    {
        GatedJob.Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GatedJob.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using BatchHarness harness = BatchHarness.InMemory();
        harness.RegisterJob<GatedJob>();

        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        DefaultJobLauncher launcher = new(repository, async: true);
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 41L).ToJobParameters();

        JobExecution running = await launcher.StartAsync(harness.Registry.Get("gated-job")!, parameters, CancellationToken.None);
        await GatedJob.Entered.Task;

        bool stopped = await harness.Operator.StopAsync(running.Id, CancellationToken.None);
        await Assert.That(stopped).IsTrue();

        GatedJob.Gate.SetResult();
        JobExecution final = await WaitForInactiveAsync(harness.Explorer, running.Id);

        StepExecution step = harness.Explorer.GetStepExecutions(running.Id)[0];
        await Assert.That(step.Status).IsEqualTo(StepStatus.Skipped);
        await Assert.That(step.ExitStatus.IsStopped).IsTrue();
        await Assert.That(step.WriteCount).IsEqualTo(0);
        await Assert.That(step.ReadCount).IsEqualTo(1);
        await Assert.That(final.ExitStatus.IsStopped).IsTrue();
    }

    [Test]
    public async Task Chunk_Filtre_Toutes_Les_Items_N_Ecrit_Aucun_Chunk()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        harness.RegisterJob<AllFilterJob>();

        JobExecution execution = await harness.Launcher.StartAsync(
            harness.Registry.Get("all-filter-job")!,
            new JobParametersBuilder().AddLong("run.id", 42L).ToJobParameters(),
            CancellationToken.None);

        StepExecution step = harness.Explorer.GetStepExecutions(execution.Id)[0];
        await Assert.That(step.Status).IsEqualTo(StepStatus.Completed);
        await Assert.That(step.FilterCount).IsEqualTo(3);
        await Assert.That(step.ReadCount).IsEqualTo(3);
        await Assert.That(step.WriteCount).IsEqualTo(0);
        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
    }

    [Test]
    public async Task Relational_Reinsere_Le_Contexte_Quand_L_Update_N_Ecrit_Aucune_Ligne()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-reinsert-{Guid.NewGuid():N}.db");
        try
        {
            await using BatchHarness harness = BatchHarness.Relational<SqliteRelationalRegistrar>($"Data Source={database}", "batch");
            await harness.EnsureSchemaAsync(CancellationToken.None);

            IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();
            JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 43L).ToJobParameters();

            JobExecution job = repository.CreateJobExecution("reinsert-job", parameters, false);
            job.ExecutionContext.Put("job.key", "v1");
            repository.Update(job);

            var configuration = new StepConfiguration("reinsert-step", "reinsert-job", parameters, (int)job.Id, "reinsert-job");
            StepExecution step = repository.CreateStepExecution(job, configuration, false);
            step.ExecutionContext.Put("cursor", 10L);
            repository.Update(step);

            // L'UPDATE ne trouve plus la ligne : le repli INSERT doit régénérer le contexte.
            DeleteRow(database, "batch_BATCH_STEP_EXECUTION_CONTEXT", "STEP_EXECUTION_ID", step.Id);
            step.ExecutionContext.Put("cursor", 11L);
            repository.Update(step);

            ExecutionContext reread = repository.GetStepExecutionContext(step);
            await Assert.That(reread.GetAsLong("cursor")).IsEqualTo(11L);

            DeleteRow(database, "batch_BATCH_JOB_EXECUTION_CONTEXT", "JOB_EXECUTION_ID", job.Id);
            job.ExecutionContext.Put("job.key", "v2");
            repository.Update(job);

            ExecutionContext jobContext = repository.GetJobExecutionContext("reinsert-job", parameters);
            await Assert.That(jobContext.GetAsString("job.key")).IsEqualTo("v2");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    [Test]
    public async Task Usines_De_Connexion_Ouvrent_En_Synchrone_Et_En_Asynchrone()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-factory-{Guid.NewGuid():N}.db");
        try
        {
            string connectionString = $"Data Source={database}";
            var stringFactory = new ConnectionStringConnectionFactory(cs => new SqliteConnection(cs), connectionString);

            DbConnection sync = stringFactory.GetConnection();
            await Assert.That(sync.State).IsEqualTo(ConnectionState.Open);
            sync.Dispose();

            DbConnection opened = await stringFactory.OpenConnectionAsync(CancellationToken.None);
            await Assert.That(opened.State).IsEqualTo(ConnectionState.Open);
            opened.Dispose();

            var delegating = new DelegatingConnectionFactory(
                () =>
                {
                    SqliteConnection c = new(connectionString);
                    c.Open();
                    return c;
                },
                async ct =>
                {
                    SqliteConnection c = new(connectionString);
                    await c.OpenAsync(ct);
                    return c;
                });

            DbConnection delegated = delegating.GetConnection();
            await Assert.That(delegated.State).IsEqualTo(ConnectionState.Open);
            delegated.Dispose();

            DbConnection delegatedAsync = await delegating.OpenConnectionAsync(CancellationToken.None);
            await Assert.That(delegatedAsync.State).IsEqualTo(ConnectionState.Open);
            delegatedAsync.Dispose();

            ExpectThrow<ArgumentNullException>(() => new ConnectionStringConnectionFactory(null!, connectionString));
            ExpectThrow<ArgumentException>(() => new ConnectionStringConnectionFactory(cs => new SqliteConnection(cs), string.Empty));
            ExpectThrow<ArgumentNullException>(() => new DelegatingConnectionFactory(null!, ct => new ValueTask<DbConnection>(new SqliteConnection(connectionString))));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    private static void DeleteRow(string database, string table, string column, long id)
    {
        using SqliteConnection connection = new($"Data Source={database}");
        connection.Open();
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM \"{table}\" WHERE \"{column}\" = $0";
        SqliteParameter parameter = command.CreateParameter();
        parameter.ParameterName = "$0";
        parameter.Value = id;
        command.Parameters.Add(parameter);
        command.ExecuteNonQuery();
    }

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

    private static void ExpectThrow<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            Assert.Fail($"Expected {typeof(TException).Name}.");
        }
        catch (TException)
        {
        }
    }

    /// <summary>Job d'un chunk de deux items dont la première lecture est bloquée par une barrière.</summary>
    sealed class GatedJob : IJob
    {
        public static TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly IJobRepository _repository;

        public GatedJob(IJobRepository repository) => _repository = repository;

        public string Name => "gated-job";
        public string JobConfigurationName => "gated-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            ChunkStep<string, string> step = new(
                "gated",
                new GatedReader(),
                new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)),
                new ItemWriterDelegate<string>((_, _) => ValueTask.CompletedTask),
                _repository,
                chunkSize: 2);
            return new JobRunner(Name, [step], _repository).StartAsync(jobExecution, cancellationToken);
        }

        sealed class GatedReader : IItemReader<string>
        {
            private int _calls;

            public async ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
            {
                if (_calls == 0)
                {
                    Entered.SetResult();
                    await Gate.Task;
                }

                _calls++;
                return _calls switch
                {
                    1 => "a",
                    2 => "b",
                    _ => null,
                };
            }
        }
    }

    /// <summary>Job dont le processeur filtre toutes les items : le chunk reste vide.</summary>
    sealed class AllFilterJob : IJob
    {
        private readonly IJobRepository _repository;

        public AllFilterJob(IJobRepository repository) => _repository = repository;

        public string Name => "all-filter-job";
        public string JobConfigurationName => "all-filter-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            ChunkStep<string, string?> step = new(
                "filter-all",
                new MemoryItemReader<string>(new string[] { "a", "b", "c" }),
                new ItemProcessorDelegate<string, string?>((_, _) => new ValueTask<string?>((string?)null)),
                new ItemWriterDelegate<string?>((_, _) => ValueTask.CompletedTask),
                _repository,
                chunkSize: 3);
            return new JobRunner(Name, [step], _repository).StartAsync(jobExecution, cancellationToken);
        }
    }
}
