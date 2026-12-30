using Bifrost.Engine;
using Bifrost.Items;
using Bifrost.Testing;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Core.Tests;

/// <summary>
/// Couvre les opérateurs d'engine : <see cref="DefaultJobOperator"/>, <see cref="DefaultJobLauncher"/>,
/// les pages de lecture du dépôt en mémoire, la mise en forme des paramètres, l'incrémenteur
/// <c>run.id</c>, le lecteur « no write » et les <c>Dispose()</c> synchrones des lecteurs/écrivains.
/// </summary>
[NotInParallel]
public sealed class EngineOperatorTests
{
    record Row(int Id, string Name);

    // --- Jobs de test -------------------------------------------------------

    /// <summary>Job incrémenté : trois items écrits, un run.id qui augmente à chaque lancement.</summary>
    sealed class TickJob : IJob
    {
        public static readonly List<int> Written = [];
        private readonly IJobRepository _repository;

        public TickJob(IJobRepository repository) => _repository = repository;

        public string Name => "tick-job";
        public string JobConfigurationName => "tick-job";
        public IJobParametersIncrementer? RunIncrementer => new RunIdIncrementer();
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            var step = new ChunkStep<int, int>(
                "tick",
                new MemoryItemReader<int>(new[] { 1, 2, 3 }),
                new ItemProcessorDelegate<int, int>((item, _) => ValueTask.FromResult(item)),
                new ItemWriterDelegate<int>((items, _) =>
                {
                    foreach (int value in items.Span)
                    {
                        Written.Add(value);
                    }

                    return ValueTask.CompletedTask;
                }),
                _repository,
                chunkSize: 2);

            return new JobRunner(Name, [step], _repository, RunIncrementer).StartAsync(jobExecution, cancellationToken);
        }
    }

    /// <summary>Job non redémarrable : l'opérateur doit refuser une reprise.</summary>
    sealed class StrictJob : IJob
    {
        private readonly IJobRepository _repository;

        public StrictJob(IJobRepository repository) => _repository = repository;

        public string Name => "strict-job";
        public string JobConfigurationName => "strict-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => false;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            var step = new ChunkStep<int, int>(
                "strict",
                new MemoryItemReader<int>(new[] { 1 }),
                new ItemProcessorDelegate<int, int>((item, _) => ValueTask.FromResult((int)item)),
                new ItemWriterDelegate<int>((_, _) => ValueTask.CompletedTask),
                _repository,
                chunkSize: 1);

            return new JobRunner(Name, [step], _repository).StartAsync(jobExecution, cancellationToken);
        }
    }

    /// <summary>Job bloqué sur une source : observable en lancement asynchrone et en arrêt coopératif.</summary>
    sealed class GateJob : IJob
    {
        public static TaskCompletionSource Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly IJobRepository _repository;

        public GateJob(IJobRepository repository) => _repository = repository;

        public string Name => "gate-job";
        public string JobConfigurationName => "gate-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public async ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        {
            jobExecution.Status = JobStatus.Running;
            jobExecution.ExitStatus = ExitStatus.Running;
            jobExecution.StartTime = DateTimeOffset.UtcNow;
            _repository.Update(jobExecution);

            await Gate.Task;

            jobExecution.Status = JobStatus.Completed;
            jobExecution.ExitStatus = ExitStatus.Completed;
            jobExecution.EndTime = DateTimeOffset.UtcNow;
            jobExecution.Active = false;
            _repository.Update(jobExecution);
            return jobExecution;
        }
    }

    /// <summary>Job qui échoue : la voie asynchrone du relanceur doit persister l'échec.</summary>
    sealed class BoomJob : IJob
    {
        public string Name => "boom-job";
        public string JobConfigurationName => "boom-job";
        public IJobParametersIncrementer? RunIncrementer => null;
        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
            => ValueTask.FromException<JobExecution>(new InvalidOperationException("boom"));
    }

    // --- Helpers -----------------------------------------------------------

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

    static async Task ExpectThrowAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Expected {typeof(TException).Name}.");
    }

    static async Task<JobExecution> WaitForInactiveAsync(IJobExplorer explorer, long id)
    {
        JobExecution? execution = explorer.GetJobExecution(id);
        for (int spin = 0; spin < 400; spin++)
        {
            if (execution is not null && !execution.Active)
            {
                return execution;
            }

            await Task.Delay(10);
            execution = explorer.GetJobExecution(id);
        }

        Assert.Fail("The execution never became inactive.");
        return null!;
    }

    static string TempDb() => Path.Combine(Path.GetTempPath(), $"bifrost-engine-{Guid.NewGuid():N}.db");

    static void SeedRows(string path, int count)
    {
        using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE rows(id INTEGER PRIMARY KEY, name TEXT NOT NULL)";
            command.ExecuteNonQuery();

            for (int i = 1; i <= count; i++)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = $"INSERT INTO rows(id, name) VALUES({i}, 'row-{i}')";
                insert.ExecuteNonQuery();
            }
        }

        SqliteConnection.ClearAllPools();
    }

    static int CountRows(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM rows";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    static System.Data.Common.DbCommand BuildPage(System.Data.Common.DbConnection connection, object?[] key)
    {
        var command = connection.CreateCommand();
        if (key.Length == 0)
        {
            command.CommandText = "SELECT id, name FROM rows ORDER BY id LIMIT 2";
            return command;
        }

        command.CommandText = "SELECT id, name FROM rows WHERE id > $k ORDER BY id LIMIT 2";
        command.Parameters.Add(new SqliteParameter("$k", key[0]));
        return command;
    }

    static Row MapRow(System.Data.Common.DbDataReader reader)
        => new(Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture), reader.GetString(1));

    // --- Operateur ---------------------------------------------------------

    [Test]
    public async Task Operator_Constructor_Guards_Reject_Missing_Dependencies()
    {
        await using var harness = BatchHarness.InMemory();
        var launcher = harness.Launcher;
        var explorer = harness.Explorer;
        var registry = harness.Registry;

        ExpectThrow<ArgumentNullException>(() => new DefaultJobOperator(null!, launcher, explorer));
        ExpectThrow<ArgumentNullException>(() => new DefaultJobOperator(registry, null!, explorer));
        ExpectThrow<ArgumentNullException>(() => new DefaultJobOperator(registry, launcher, null!));

        var op = new DefaultJobOperator(registry, launcher, explorer);
        await Assert.That(op.Registry).IsEqualTo(registry);
        await Assert.That(op.Launcher).IsEqualTo(launcher);
        await Assert.That(op.Explorer).IsEqualTo(explorer);
    }

    [Test]
    public async Task Operator_Starts_A_Registered_Job_And_Persists_The_Execution()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();
        long id = await harness.Operator.StartAsync("tick-job", parameters, CancellationToken.None);

        JobExecution execution = harness.Explorer.GetJobExecution(id)!;
        await Assert.That(id).IsGreaterThan(0L);
        await Assert.That(execution.Status).IsEqualTo(JobStatus.Completed);
        await Assert.That(execution.ExitStatus.IsCompleted).IsTrue();
        await Assert.That(execution.Active).IsFalse();
        await Assert.That(TickJob.Written.Count).IsEqualTo(3);
        await Assert.That(execution.StepExecutions.Count).IsEqualTo(1);
        await Assert.That(execution.StepExecutions[0].WriteCount).IsEqualTo(3);
    }

    [Test]
    public async Task Operator_Applies_The_Incrementer_When_Starting_Without_Parameters()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        long first = await harness.Operator.StartAsync("tick-job", null, CancellationToken.None);
        long second = await harness.Operator.StartAsync("tick-job", null, CancellationToken.None);

        var p1 = await harness.Operator.GetParametersForExecutionAsync(first, CancellationToken.None);
        var p2 = await harness.Operator.GetParametersForExecutionAsync(second, CancellationToken.None);

        await Assert.That(p1.GetAsLong("run.id")).IsEqualTo(1L);
        await Assert.That(p2.GetAsLong("run.id")).IsEqualTo(2L);
        await Assert.That(harness.Explorer.GetJobInstanceCount("tick-job")).IsEqualTo(2);
    }

    [Test]
    public async Task Operator_Rejects_Unregistered_And_Empty_Job_Names()
    {
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        await ExpectThrowAsync<InvalidOperationException>(() => harness.Operator.StartAsync("missing-job", null, CancellationToken.None).AsTask());
        await ExpectThrowAsync<ArgumentException>(() => harness.Operator.StartAsync(null!, null, CancellationToken.None).AsTask());
        await ExpectThrowAsync<ArgumentException>(() => harness.Operator.StartAsync(string.Empty, null, CancellationToken.None).AsTask());
    }

    [Test]
    public async Task Operator_Restarts_The_Same_Instance_And_Skips_The_Completed_Steps()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var parameters = new JobParametersBuilder().AddLong("run.id", 10).ToJobParameters();
        long first = await harness.Operator.StartAsync("tick-job", parameters, CancellationToken.None);
        long restarted = await harness.Operator.RestartAsync(first, CancellationToken.None);

        var firstExecution = harness.Explorer.GetJobExecution(first)!;
        var secondExecution = harness.Explorer.GetJobExecution(restarted)!;

        await Assert.That(secondExecution.Id).IsNotEqualTo(first);
        await Assert.That(secondExecution.JobInstance.Id).IsEqualTo(firstExecution.JobInstance.Id);
        await Assert.That(secondExecution.Status).IsEqualTo(JobStatus.Completed);
        await Assert.That(secondExecution.StepExecutions.Count).IsEqualTo(1);
        await Assert.That(secondExecution.StepExecutions[0].Status).IsEqualTo(StepStatus.Skipped);

        // Les étapes déjà terminées ne sont pas rejouées : rien de nouveau n'est écrit.
        await Assert.That(TickJob.Written.Count).IsEqualTo(3);
    }

    [Test]
    public async Task Operator_Rejects_Restart_Of_Unknown_Or_Non_Restartable_Jobs()
    {
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<StrictJob>();

        await ExpectThrowAsync<InvalidOperationException>(() => harness.Operator.RestartAsync(999, CancellationToken.None).AsTask());

        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();
        long id = await harness.Operator.StartAsync("strict-job", parameters, CancellationToken.None);

        await ExpectThrowAsync<InvalidOperationException>(() => harness.Operator.RestartAsync(id, CancellationToken.None).AsTask());
    }

    [Test]
    public async Task Operator_Reports_Running_Executions_And_Stops_The_Running_One()
    {
        GateJob.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<GateJob>();

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var asyncLauncher = new DefaultJobLauncher(repository, async: true);
        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();

        var running = await asyncLauncher.StartAsync(harness.Registry.Get("gate-job")!, parameters, CancellationToken.None);
        bool isRunning = await harness.Operator.IsRunningAsync(running.Id, CancellationToken.None);
        await Assert.That(isRunning).IsTrue();

        bool stopped = await harness.Operator.StopAsync(running.Id, CancellationToken.None);
        await Assert.That(stopped).IsTrue();
        await Assert.That(harness.Explorer.GetJobExecution(running.Id)!.StopRequested).IsTrue();

        GateJob.Gate.SetResult();
        var final = await WaitForInactiveAsync(harness.Explorer, running.Id);
        await Assert.That(final.Status).IsEqualTo(JobStatus.Completed);

        bool done = await harness.Operator.IsRunningAsync(running.Id, CancellationToken.None);
        await Assert.That(done).IsFalse();

        bool unknown = await harness.Operator.StopAsync(999, CancellationToken.None);
        await Assert.That(unknown).IsFalse();
    }

    [Test]
    public async Task Operator_Pages_Instances_And_Collects_Every_Execution_Of_A_Job()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        for (int run = 1; run <= 3; run++)
        {
            await harness.Operator.StartAsync("tick-job", new JobParametersBuilder().AddLong("run.id", run).ToJobParameters(), CancellationToken.None);
        }

        var instances = await harness.Operator.GetJobInstancesAsync("tick-job", 0, 2, CancellationToken.None);
        await Assert.That(instances.Count).IsEqualTo(2);
        await Assert.That(instances[0].Id).IsGreaterThan(instances[1].Id);
        await Assert.That(instances[0].JobName).IsEqualTo("tick-job");

        var all = await harness.Operator.GetExecutionsForJobAsync("tick-job", CancellationToken.None);
        await Assert.That(all.Count).IsEqualTo(3);

        var secondPage = await harness.Operator.GetJobInstancesAsync("tick-job", 2, 2, CancellationToken.None);
        await Assert.That(secondPage.Count).IsEqualTo(1);

        var steps = await harness.Operator.GetStepExecutionsAsync(all[0].Id, CancellationToken.None);
        await Assert.That(steps.Count).IsEqualTo(1);
        await Assert.That(steps[0].Status).IsEqualTo(StepStatus.Completed);

        var known = await harness.Operator.GetParametersForExecutionAsync(all[0].Id, CancellationToken.None);
        await Assert.That(known.GetAsLong("run.id")).IsEqualTo(3L);

        var unknown = await harness.Operator.GetParametersForExecutionAsync(999, CancellationToken.None);
        await Assert.That(unknown.Count).IsEqualTo(0);
        await Assert.That(unknown.IsEmpty).IsTrue();
    }

    // --- Lanceur -----------------------------------------------------------

    [Test]
    public async Task Launcher_Runs_Async_And_Returns_The_Fresh_Execution_Immediately()
    {
        GateJob.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<GateJob>();

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var asyncLauncher = new DefaultJobLauncher(repository, async: true);
        var parameters = new JobParametersBuilder().AddLong("run.id", 5).ToJobParameters();

        var created = await asyncLauncher.StartAsync(harness.Registry.Get("gate-job")!, parameters, CancellationToken.None);
        await Assert.That(created.Active).IsTrue();
        await Assert.That(harness.Explorer.GetJobExecution(created.Id)!.Active).IsTrue();

        GateJob.Gate.SetResult();
        var final = await WaitForInactiveAsync(harness.Explorer, created.Id);
        await Assert.That(final.Status).IsEqualTo(JobStatus.Completed);
        await Assert.That(final.JobParameters.GetAsLong("run.id")).IsEqualTo(5L);
    }

    [Test]
    public async Task Async_Launcher_Records_A_Job_Failure_On_The_Persisted_Execution()
    {
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<BoomJob>();

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var asyncLauncher = new DefaultJobLauncher(repository, async: true);
        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();

        var created = await asyncLauncher.StartAsync(harness.Registry.Get("boom-job")!, parameters, CancellationToken.None);
        var final = await WaitForInactiveAsync(harness.Explorer, created.Id);

        await Assert.That(final.Status).IsEqualTo(JobStatus.Failed);
        await Assert.That(final.ExitStatus.IsFailed).IsTrue();
        await Assert.That(final.FailureExceptions.Count).IsEqualTo(1);
        await Assert.That(final.FailureExceptions[0].Contains("boom")).IsTrue();
    }

    [Test]
    public async Task Launcher_Rejects_A_Concurrent_Launch_With_The_Same_Parameters()
    {
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();
        repository.CreateJobExecution("tick-job", parameters, isRestart: false);

        var job = harness.Registry.Get("tick-job")!;
        await ExpectThrowAsync<InvalidOperationException>(() => harness.Launcher.StartAsync(job, parameters, CancellationToken.None).AsTask());
    }

    [Test]
    public async Task Launcher_Guards_Reject_Missing_Arguments()
    {
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        ExpectThrow<ArgumentNullException>(() => new DefaultJobLauncher(null!));

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var launcher = new DefaultJobLauncher(repository);
        await Assert.That(launcher.JobRepository).IsEqualTo(repository);

        var job = harness.Registry.Get("tick-job")!;
        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();

        await ExpectThrowAsync<ArgumentNullException>(() => launcher.StartAsync(null!, parameters, CancellationToken.None).AsTask());
        await ExpectThrowAsync<ArgumentNullException>(() => launcher.StartAsync(job, null!, CancellationToken.None).AsTask());
    }

    // --- Pages de lecture du dépôt ---------------------------------------

    [Test]
    public async Task InMemoryRepository_Pages_Instances_By_Most_Recent_First_And_Guards_Its_Reads()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var repository = (InMemoryJobRepository)harness.GetProvider().GetRequiredService<IJobRepository>();
        for (int run = 1; run <= 3; run++)
        {
            await harness.Operator.StartAsync("tick-job", new JobParametersBuilder().AddLong("run.id", run).ToJobParameters(), CancellationToken.None);
        }

        var page = repository.GetJobInstances("tick-job", 0, 2);
        await Assert.That(page.Count).IsEqualTo(2);
        await Assert.That(page[0].Id).IsGreaterThan(page[1].Id);
        await Assert.That(repository.GetJobInstances("tick-job", 2, 2).Count).IsEqualTo(1);
        await Assert.That(repository.GetJobInstances("tick-job", 9, 2).Count).IsEqualTo(0);
        await Assert.That(repository.GetJobInstanceCount("tick-job")).IsEqualTo(3);
        await Assert.That(repository.GetJobInstanceCount("missing")).IsEqualTo(0);

        ExpectThrow<ArgumentException>(() => repository.GetJobInstances(string.Empty, 0, 10));
        ExpectThrow<ArgumentOutOfRangeException>(() => repository.GetJobInstances("tick-job", -1, 10));
        ExpectThrow<ArgumentOutOfRangeException>(() => repository.GetJobInstances("tick-job", 0, -1));
        ExpectThrow<ArgumentNullException>(() => repository.GetJobExecutionsForJob(null!));
        ExpectThrow<ArgumentException>(() => repository.GetJobExecutionContext(string.Empty, JobParameters.Empty));
        ExpectThrow<ArgumentNullException>(() => repository.GetJobExecutionContext("tick-job", null!));
    }

    [Test]
    public async Task InMemoryRepository_Lists_Executions_Of_An_Instance_In_Chronological_Order()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var parameters = new JobParametersBuilder().AddLong("run.id", 7).ToJobParameters();
        long first = await harness.Operator.StartAsync("tick-job", parameters, CancellationToken.None);
        long restarted = await harness.Operator.RestartAsync(first, CancellationToken.None);

        var instance = repository.GetJobInstance("tick-job", parameters)!;
        var executions = harness.Explorer.GetJobExecutionsForJob(instance);

        await Assert.That(executions.Count).IsEqualTo(2);
        await Assert.That(executions[0].Id).IsEqualTo(first);
        await Assert.That(executions[1].Id).IsEqualTo(restarted);
        await Assert.That(harness.Explorer.GetLastStepExecutions().Count).IsGreaterThan(0);
    }

    [Test]
    public async Task InMemoryRepository_Serves_A_Writable_Context_Snapshot()
    {
        TickJob.Written.Clear();
        await using var harness = BatchHarness.InMemory();
        harness.RegisterJob<TickJob>();

        var repository = (InMemoryJobRepository)harness.GetProvider().GetRequiredService<IJobRepository>();
        var parameters = new JobParametersBuilder().AddLong("run.id", 1).ToJobParameters();
        long id = await harness.Operator.StartAsync("tick-job", parameters, CancellationToken.None);

        var context = repository.GetJobExecutionContext("tick-job", parameters);
        await Assert.That(context).IsNotNull();

        context.Put("probe", 1);
        await Assert.That(context.GetAsInt("probe")).IsEqualTo(1);

        var fresh = repository.GetJobExecutionContext("tick-job", parameters);
        await Assert.That(fresh.Contains("probe")).IsFalse();

        var steps = harness.Explorer.GetStepExecutions(id);
        var stepContext = repository.GetStepExecutionContext(steps[0]);
        await Assert.That(stepContext).IsNotNull();
        stepContext.Put("step-probe", 2);
        await Assert.That(stepContext.GetAsInt("step-probe")).IsEqualTo(2);
    }

    // --- Paramètres et incrémenteur --------------------------------------

    [Test]
    public async Task Parameters_Render_Keys_For_Every_Type_And_Skip_Non_Identifying_Ones()
    {
        var parameters = new JobParametersBuilder()
            .AddLong("id", 7)
            .AddString("s", "abc")
            .AddDouble("d", 1.5)
            .AddDate("t", new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc))
            .AddParameter("x", true, JobParameterType.Typed)
            .AddParameter("nil", null!, JobParameterType.String)
            .AddParameter("secret", "hidden", JobParameterType.String, identifying: false)
            .ToJobParameters();

        await Assert.That(parameters.Count).IsEqualTo(7);
        await Assert.That(parameters.IdentifyingParameters.Count()).IsEqualTo(6);
        await Assert.That(parameters.ToKeyString())
            .IsEqualTo("id=long:7,s=string:abc,d=double:1.5,t=date:2024-03-01T12:00:00.000,x=typed:True,nil=string:null");
    }

    [Test]
    public async Task Parameters_Equality_Hash_And_Signature_Follow_The_Identifying_Key()
    {
        var a = new JobParametersBuilder().AddLong("id", 1).AddString("s", "x").ToJobParameters();
        var b = new JobParametersBuilder().AddLong("id", 1).AddString("s", "x").ToJobParameters();
        var c = new JobParametersBuilder().AddLong("id", 1).AddString("s", "y").ToJobParameters();
        var d = new JobParametersBuilder().AddLong("id", 1).AddString("s", "x").AddString("note", "n", identifying: false).ToJobParameters();

        // L'égalité suit la clé identifiante ; un paramètre non identifiant ne change ni la clé ni la signature.
        await Assert.That(a.Equals(b)).IsTrue();
        await Assert.That(a.GetHashCode()).IsEqualTo(b.GetHashCode());
        await Assert.That(a.Equals(c)).IsFalse();
        await Assert.That(a.Signature().Length).IsEqualTo(64);
        await Assert.That(a.Signature() == c.Signature()).IsFalse();
        await Assert.That(a.Signature() == d.Signature()).IsTrue();
        await Assert.That(a.Signature() == JobParameters.Empty.Signature()).IsFalse();
    }

    [Test]
    public async Task Parameters_Accessors_Convert_Values_And_Keys_Are_Unique()
    {
        var parameters = new JobParametersBuilder()
            .AddLong("id", 42)
            .AddString("text", "42")
            .AddDate("when", new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc))
            .AddDouble("ratio", 2.5)
            .ToJobParameters();

        await Assert.That(parameters.GetAsLong("id")).IsEqualTo(42L);
        await Assert.That(parameters.GetAsLong("text")).IsEqualTo(42L);
        await Assert.That(parameters.GetAsDouble("text")).IsEqualTo(42d);
        await Assert.That(parameters.GetAsDouble("ratio")).IsEqualTo(2.5d);
        await Assert.That(parameters.GetAsString("id")).IsEqualTo("42");
        await Assert.That(parameters.GetAsDateTime("when")).IsEqualTo(new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        await Assert.That(parameters.Contains("id")).IsTrue();
        await Assert.That(parameters.Contains("missing")).IsFalse();
        await Assert.That(parameters.TryGet("missing", out var missing)).IsFalse();
        await Assert.That(missing).IsNull();
        await Assert.That(parameters.TryGet("ratio", out var ratio)).IsTrue();
        await Assert.That(ratio!.Value).IsEqualTo(2.5d);
        await Assert.That(parameters["text"].Name).IsEqualTo("text");
        ExpectThrow<KeyNotFoundException>(() => parameters["missing"].GetType());

        var names = new List<string>();
        foreach (var parameter in parameters)
        {
            names.Add(parameter.Name);
        }

        await Assert.That(names.Count).IsEqualTo(4);
        await Assert.That(names[0]).IsEqualTo("id");

        // Un nom ajouté deux fois est remplacé par la dernière valeur.
        var replaced = new JobParametersBuilder().AddString("s", "a").AddString("s", "b").ToJobParameters();
        await Assert.That(replaced.Count).IsEqualTo(1);
        await Assert.That(replaced.GetAsString("s")).IsEqualTo("b");

        var copied = new JobParametersBuilder().AddFrom(parameters, "id").ToJobParameters();
        await Assert.That(copied.Count).IsEqualTo(1);
        await Assert.That(copied.GetAsLong("id")).IsEqualTo(42L);

        var merged = new JobParametersBuilder().AddAll(parameters).AddLong("extra", 1).ToJobParameters();
        await Assert.That(merged.Count).IsEqualTo(5);

        await Assert.That(JobParameters.Empty.IsEmpty).IsTrue();
        await Assert.That(parameters.IsEmpty).IsFalse();
    }

    [Test]
    public async Task RunIdIncrementer_Copies_Other_Parameters_And_Bumps_Run_Id()
    {
        var incrementer = new RunIdIncrementer();

        await Assert.That(RunIdIncrementer.Key).IsEqualTo("run.id");

        var first = incrementer.Next(null);
        await Assert.That(first.Count).IsEqualTo(1);
        await Assert.That(first.GetAsLong("run.id")).IsEqualTo(1L);

        var baseParameters = new JobParametersBuilder().AddLong("run.id", 4).AddString("k", "v").ToJobParameters();
        var next = incrementer.Next(baseParameters);
        await Assert.That(next.Count).IsEqualTo(2);
        await Assert.That(next.GetAsLong("run.id")).IsEqualTo(5L);
        await Assert.That(next.GetAsString("k")).IsEqualTo("v");

        var withoutRunId = new JobParametersBuilder().AddString("k", "v").ToJobParameters();
        var created = incrementer.Next(withoutRunId);
        await Assert.That(created.GetAsLong("run.id")).IsEqualTo(1L);
        await Assert.That(created.Count).IsEqualTo(2);

        // L'incrémenteur ne modifie pas la source.
        await Assert.That(baseParameters.GetAsLong("run.id")).IsEqualTo(4L);
    }

    // --- Lecteur « no write » --------------------------------------------

    [Test]
    public async Task NoWriteItemReader_Counts_Reads_And_Delegates_The_Memory_Cursor()
    {
        var reader = new NoWriteItemReader<int>(new MemoryItemReader<int>(new[] { 1, 2, 3 }));

        int? first = await reader.ReadAsync(CancellationToken.None);
        int? second = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first).IsEqualTo(1);
        await Assert.That(second).IsEqualTo(2);

        var context = new ExecutionContext();
        reader.Save(context);
        await Assert.That(reader.Reads).IsEqualTo(2L);
        await Assert.That(context.GetAsInt(MemoryItemReader<int>.CursorKey)).IsEqualTo(2);

        var inner = new MemoryItemReader<int>(new[] { 1, 2, 3 });
        var wrapped = new NoWriteItemReader<int>(inner);
        wrapped.Restore(context);
        await Assert.That(inner.Position).IsEqualTo(2);

        int? third = await wrapped.ReadAsync(CancellationToken.None);
        await Assert.That(third).IsEqualTo(3);
    }

    [Test]
    public async Task NoWriteItemReader_Delegates_The_FlatFile_Cursor()
    {
        var first = new FlatFileItemReader<Row>(
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes("id,name\n1,a\n2,b\n3,c")),
            new RowMapper());

        var reader = new NoWriteItemReader<Row>(first);
        Row? head = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(head!.Id).IsEqualTo(1);

        var context = new ExecutionContext();
        reader.Save(context);
        // La ligne d'en-tête est consommée physiquement : le curseur marque 2 lignes lues.
        await Assert.That(context.GetAsLong(FlatFileItemReader<Row>.LineCursorKey)).IsEqualTo(2);

        var second = new FlatFileItemReader<Row>(
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes("id,name\n1,a\n2,b\n3,c")),
            new RowMapper());
        var resumed = new NoWriteItemReader<Row>(second);
        resumed.Restore(context);

        Row? next = await resumed.ReadAsync(CancellationToken.None);
        await Assert.That(next!.Id).IsEqualTo(2);
    }

    [Test]
    public async Task NoWriteItemReader_Delegates_The_Keyset_Cursor()
    {
        string path = TempDb();
        SeedRows(path, 4);
        try
        {
            var first = new PagedItemReader<Row>(
                () => new SqliteConnection($"Data Source={path}"),
                (connection, key) => BuildPage((SqliteConnection)connection, key),
                MapRow,
                new[] { 0 },
                pageSize: 2);
            var reader = new NoWriteItemReader<Row>(first);

            Row? head = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(head!.Id).IsEqualTo(1);

            var context = new ExecutionContext();
            reader.Save(context);
            await Assert.That(context.Contains(PagedItemReader<Row>.KeysetCursorKey)).IsTrue();

            await first.DisposeAsync();

            var second = new PagedItemReader<Row>(
                () => new SqliteConnection($"Data Source={path}"),
                (connection, key) => BuildPage((SqliteConnection)connection, key),
                MapRow,
                new[] { 0 },
                pageSize: 2);
            var resumed = new NoWriteItemReader<Row>(second);
            resumed.Restore(context);

            Row? next = await resumed.ReadAsync(CancellationToken.None);
            await Assert.That(next!.Id).IsEqualTo(2);

            await second.DisposeAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public async Task NoWriteItemReader_Ignores_Opaque_Readers_And_Guards_Nulls()
    {
        int remaining = 1;
        var delegateReader = new ItemReaderDelegate<int?>((ct) =>
        {
            if (remaining-- > 0)
            {
                return ValueTask.FromResult((int?)7);
            }

            return ValueTask.FromResult((int?)null);
        });

        var reader = new NoWriteItemReader<int?>(delegateReader);
        int? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first).IsEqualTo(7);

        var context = new ExecutionContext();
        reader.Save(context);
        reader.Restore(context);
        await Assert.That(context.Size).IsEqualTo(0);
        await Assert.That(reader.Reads).IsEqualTo(1L);

        ExpectThrow<ArgumentNullException>(() => new NoWriteItemReader<int>(null!));
        ExpectThrow<ArgumentNullException>(() => reader.Save(null!));
        ExpectThrow<ArgumentNullException>(() => reader.Restore(null!));
    }

    // --- Dispose() synchrones --------------------------------------------

    [Test]
    public async Task FlatFileItemReader_Sync_Dispose_Is_Idempotent_And_Closes_The_Stream()
    {
        var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("id,name\n1,a\n2,b"));
        var reader = new FlatFileItemReader<Row>(stream, new RowMapper());

        Row? head = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(head!.Id).IsEqualTo(1);

        reader.Dispose();
        reader.Dispose();
        await Assert.That(stream.CanRead).IsFalse();
    }

    [Test]
    public async Task FlatFileItemWriter_Sync_Dispose_Flushes_The_Chunk_And_Closes_The_Stream()
    {
        var stream = new MemoryStream();
        var writer = new FlatFileItemWriter<Row>(stream, new RowExtractor());

        await writer.WriteAsync(new[] { new Row(1, "a"), new Row(2, "b") }, CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        string text = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        await Assert.That(text).IsEqualTo("1,a\n2,b\n");
        await Assert.That(stream.CanWrite).IsFalse();
    }

    [Test]
    public async Task PagedItemReader_Sync_Dispose_Closes_Its_Connection()
    {
        string path = TempDb();
        SeedRows(path, 3);
        try
        {
            SqliteConnection? connection = null;
            var reader = new PagedItemReader<Row>(
                () =>
                {
                    connection = new SqliteConnection($"Data Source={path}");
                    return connection;
                },
                (c, key) => BuildPage((SqliteConnection)c, key),
                MapRow,
                new[] { 0 },
                pageSize: 2);

            Row? head = await reader.ReadAsync(CancellationToken.None);
            await Assert.That(head!.Id).IsEqualTo(1);

            reader.Dispose();
            reader.Dispose();
            await Assert.That(connection!.State).IsEqualTo(System.Data.ConnectionState.Closed);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public async Task DbBatchItemWriter_Sync_Dispose_Rolls_Back_The_Pending_Chunk()
    {
        string path = TempDb();
        SeedRows(path, 0);
        try
        {
            var writer = new DbBatchItemWriter<Row>(
                () => new SqliteConnection($"Data Source={path}"),
                "INSERT INTO rows(id, name) VALUES($id, $name)",
                connection =>
                [
                    new SqliteParameter { ParameterName = "$id", DbType = System.Data.DbType.Int32 },
                    new SqliteParameter { ParameterName = "$name", DbType = System.Data.DbType.String },
                ],
                (item, parameters) =>
                {
                    parameters[0].Value = item.Id;
                    parameters[1].Value = item.Name;
                });

            await writer.WriteAsync(new[] { new Row(1, "a") }, CancellationToken.None);
            await Assert.That(CountRows(path)).IsEqualTo(0);

            writer.Dispose();
            writer.Dispose();
            await Assert.That(CountRows(path)).IsEqualTo(0);

            // Second écrivain, avec commit : la ligne est bien écrite.
            var committed = new DbBatchItemWriter<Row>(
                () => new SqliteConnection($"Data Source={path}"),
                "INSERT INTO rows(id, name) VALUES($id, $name)",
                connection =>
                [
                    new SqliteParameter { ParameterName = "$id", DbType = System.Data.DbType.Int32 },
                    new SqliteParameter { ParameterName = "$name", DbType = System.Data.DbType.String },
                ],
                (item, parameters) =>
                {
                    parameters[0].Value = item.Id;
                    parameters[1].Value = item.Name;
                });

            await committed.WriteAsync(new[] { new Row(2, "b") }, CancellationToken.None);
            await committed.CommitAsync(CancellationToken.None);
            await committed.DisposeAsync();
            await Assert.That(CountRows(path)).IsEqualTo(1);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    // Mappers / extracteurs locaux.
    sealed class RowMapper : IRecordMapper<Row>
    {
        public Row Map(ReadOnlySpan<char> record, long line)
        {
            int index = record.IndexOf(',');
            if (index < 0)
            {
                return default!;
            }

            int id = int.Parse(record.Slice(0, index), System.Globalization.CultureInfo.InvariantCulture);
            return new Row(id, record.Slice(index + 1).ToString());
        }
    }

    sealed class RowExtractor : IRecordExtractor<Row>
    {
        public void Extract(Row item, Span<char> destination, out int charsWritten)
        {
            if (!item.Id.TryFormat(destination, out int idLength, default, System.Globalization.CultureInfo.InvariantCulture))
            {
                charsWritten = 0;
                throw new InvalidOperationException("Record does not fit the buffer.");
            }

            destination[idLength] = ',';
            var name = item.Name.AsSpan();
            name.CopyTo(destination.Slice(idLength + 1));
            charsWritten = idLength + 1 + name.Length;
        }
    }
}