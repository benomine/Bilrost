using System.Buffers;

using Bifrost;
using Bifrost.Data;
using Bifrost.Data.Sqlite;
using Bifrost.Testing;

using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Core.Tests;

/// <summary>
/// Voie relationnelle côté unitaire, sur un fichier SQLite temporaire : persistance des
/// exécutions, aller-retour des contextes de job et d'étape (tous les codes de type du
/// format JSON compact), bornes de sérialisation (<c>TrySerialize</c>, <c>SerializeBounded</c>),
/// analyse des paramètres persistés et lectures de l'explorateur.
/// </summary>
[NotInParallel]
public sealed class RelationalContextTests
{
    /// <summary>Écrivain minimal pour observer les octets produits par le sérialiseur.</summary>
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

    /// <summary>Paramètres couvrant tous les types persistés : long, string, double, date, typé.</summary>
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
        await Assert.That(reloaded.Get("flag")).IsEqualTo(true);

        // Le texte est suffisant pour le même aller-retour.
        string json = System.Text.Encoding.UTF8.GetString(writer.Written);
        ExecutionContext? fromText = JsonExecutionContextSerializer.Default.Deserialize(json);
        await Assert.That(fromText!.GetAsString("text")).IsEqualTo("alpha");
        await Assert.That(fromText.GetAsLong("count")).IsEqualTo(7L);

        // Un tampon assez grand accueille la sérialisation, un petit tampon la refuse.
        Span<byte> destination = new byte[upper];
        bool fits = JsonExecutionContextSerializer.Default.TrySerialize(context, destination, out int bytesWritten);
        await Assert.That(fits).IsTrue();
        await Assert.That(bytesWritten).IsEqualTo(written);

        bool refused = JsonExecutionContextSerializer.Default.TrySerialize(context, new byte[2], out int zero);
        await Assert.That(refused).IsFalse();
        await Assert.That(zero).IsEqualTo(0);

        // BufferWriter de l'appelant reçoit les octets, et un contexte vide se lit comme un tableau vide.
        var emptyWriter = new TestBufferWriter();
        await Assert.That(JsonExecutionContextSerializer.Default.Serialize(new ExecutionContext(), emptyWriter)).IsGreaterThan(0);
        ExecutionContext? empty = JsonExecutionContextSerializer.Default.Deserialize(System.Text.Encoding.UTF8.GetString(emptyWriter.Written));
        await Assert.That(empty!.Size).IsEqualTo(0);
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize([])).IsNull();
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize(new byte[0])).IsNull();
        await Assert.That(JsonExecutionContextSerializer.Default.Deserialize("not json")).IsNull();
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

        // Sous la limite, SerializeBounded écrit le contexte complet (l'Id n'est pas dans le format filaire).
        var full = new TestBufferWriter();
        int all = JsonExecutionContextSerializer.Default.SerializeBounded(context, full, 100_000);
        ExecutionContext? complete = JsonExecutionContextSerializer.Default.Deserialize(System.Text.Encoding.UTF8.GetString(full.Written));
        // GetByteCount est une borne supérieure (évasion JSON au pire), pas la longueur exacte écrite.
        await Assert.That(all).IsLessThan(JsonExecutionContextSerializer.Default.GetByteCount(context));
        await Assert.That(all).IsGreaterThan(written);
        await Assert.That(complete!.Contains("small")).IsTrue();
        await Assert.That(complete.Contains("huge")).IsTrue();
    }

    [Test]
    public async Task Relational_Round_Trips_The_Job_And_Step_Contexts()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-ctx-{Guid.NewGuid():N}.db");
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

            // Un contexte déjà persisté est relu depuis la ligne, pas depuis la mémoire de l'exécution.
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
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-read-{Guid.NewGuid():N}.db");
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

            // Les paramètres sont relus depuis BATCH_JOB_PARAMS : types et valeurs intacts.
            JobExecution? stored = explorer.GetJobExecution(execution.Id);
            await Assert.That(stored!.JobParameters.GetAsLong("run.id")).IsEqualTo(21L);
            await Assert.That(stored.JobParameters.GetAsString("file")).IsEqualTo("orders.csv");
            await Assert.That(stored.JobParameters.GetAsDouble("ratio")).IsEqualTo(1.25d);
            await Assert.That(stored.JobParameters.GetAsDateTime("when")).IsEqualTo(new DateTime(2024, 3, 1, 12, 0, 0, DateTimeKind.Utc));
            // Le paramètre typé est persisté en texte invariant : relu comme une chaîne.
            await Assert.That(stored.JobParameters["flag"].Value).IsEqualTo("True");
            await Assert.That(stored.JobParameters["flag"].Type).IsEqualTo(JobParameterType.String);

            JobInstance? instance = explorer.GetJobInstance("count-job", parameters);
            await Assert.That(instance).IsNotNull();
            await Assert.That(explorer.GetJobInstanceCount("count-job")).IsEqualTo(1);
            await Assert.That(explorer.GetJobInstances("count-job", 0, 10).Count).IsEqualTo(1);
            await Assert.That(explorer.GetJobExecutionsForJob(instance!).Count).IsEqualTo(1);
            await Assert.That(explorer.GetStepExecutions(execution.Id).Count).IsEqualTo(1);
            await Assert.That(explorer.GetLastStepExecutions().Count).IsEqualTo(1);

            StepExecution step = explorer.GetStepExecutions(execution.Id).First();
            await Assert.That(step.Status).IsEqualTo(StepStatus.Completed);
            await Assert.That(repository.IsStepComplete(step)).IsTrue();
            await Assert.That(repository.IsJobComplete(instance!, parameters)).IsTrue();
            await Assert.That(repository.IsJobRunning(instance!, parameters)).IsFalse();
            await Assert.That(repository.GetLastStepExecution(step)).IsNull();

            // L'exécution d'un job sans paramètre reste atteignable par signature vide.
            JobExecution bare = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);
            await Assert.That(bare.Status).IsEqualTo(JobStatus.Completed);
            await Assert.That(explorer.GetJobInstanceCount("count-job")).IsEqualTo(2);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }
}
