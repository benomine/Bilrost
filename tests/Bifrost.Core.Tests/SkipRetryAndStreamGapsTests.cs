using System.Data.Common;
using System.Text;
using Bifrost;
using Bifrost.Engine;
using Bifrost.Items;
using Bifrost.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Couvre les chemins de saut, de reprise et d'échec du step à chunks, ainsi que
/// les fins de fichier FlatFile, les flushs internes du writer et les `Dispose()`
/// synchrones des lecteurs/écrivains relationnels.
/// </summary>
[NotInParallel]
public sealed class SkipRetryAndStreamGapsTests
{
    [Test]
    public async Task Reader_Skip_Compte_L_Echec_De_Lecture_Et_Passe_A_L_Item_Suivant()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var reader = new FlakyReader(throwFirst: 1);
        var listener = new ReadListener();

        IStep step = Batch.Step<string, string>("skip-read")
            .Chunk(2)
            .Reader(reader)
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) => ValueTask.CompletedTask))
            .ItemReadListener<string>(listener)
            .Skip<InvalidOperationException>(1)
            .Build(repository);

        IJob job = Batch.Job("skip-read-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(1), CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "skip-read");
        await Assert.That(stepExecution.ReadSkipCount).IsEqualTo(1);
        await Assert.That(stepExecution.WriteCount).IsEqualTo(4);
        await Assert.That(listener.Errors).IsEqualTo(1);
        await Assert.That(listener.After).IsEqualTo(4);
    }

    [Test]
    public async Task Reader_Retry_Rejoue_L_Echec_De_Lecture_Et_Complte()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var reader = new FlakyReader(throwFirst: 1);

        IStep step = Batch.Step<string, string>("retry-read")
            .Chunk(2)
            .Reader(reader)
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) => ValueTask.CompletedTask))
            .Retry<InvalidOperationException>(2)
            .Build(repository);

        IJob job = Batch.Job("retry-read-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(2), CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "retry-read");
        await Assert.That(stepExecution.ReadSkipCount).IsEqualTo(0);
        await Assert.That(stepExecution.WriteCount).IsEqualTo(4);
        // 1 échec + 4 items + la lecture finale null.
        await Assert.That(reader.Calls).IsEqualTo(6);
    }

    [Test]
    public async Task Reader_Echec_Non_Traite_Met_Le_Step_En_Echec()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        var reader = new FlakyReader(throwFirst: 2);

        IStep step = Batch.Step<string, string>("fatal-read")
            .Reader(reader)
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) => ValueTask.CompletedTask))
            .Skip<InvalidCastException>(1)
            .Build(repository);

        IJob job = Batch.Job("fatal-read-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(3), CancellationToken.None);

        // Le classificateur ne connait que InvalidCastException : une exception non classee est
        // sautable jusqu'a la limite, la suivante est fatale (MarkFailed).
        BatchAssertions.AssertFailed(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "fatal-read");
        await Assert.That(stepExecution.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(stepExecution.ReadSkipCount).IsEqualTo(1);
        await Assert.That(reader.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task Processor_Skip_Appelle_Le_Skip_Listener_Et_Compte_Le_Saut()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var sink = new List<string>();
        var skipListener = new SkipListener();
        var processListener = new ProcessListener();

        IStep step = Batch.Step<string, string>("skip-process")
            .Chunk(2)
            .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c", "d" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) =>
                item == "b" ? throw new InvalidCastException("item rejeté") : new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((chunk, _) =>
            {
                sink.AddRange(chunk.Span);
                return ValueTask.CompletedTask;
            }))
            .ItemProcessListener<string, string>(processListener)
            .SkipListener<string, string>(skipListener)
            .Skip<InvalidCastException>(1)
            .Build(repository);

        IJob job = Batch.Job("skip-process-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(4), CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "skip-process");
        await Assert.That(stepExecution.ProcessSkipCount).IsEqualTo(1);
        await Assert.That(stepExecution.WriteCount).IsEqualTo(3);
        await Assert.That(skipListener.Calls).IsEqualTo(1);
        await Assert.That(processListener.Errors).IsEqualTo(1);
        await Assert.That(sink).IsEquivalentTo(new[] { "a", "c", "d" });
    }

    [Test]
    public async Task Processor_Retry_Rejoue_Le_Traitement_Et_Ecrit_L_Item()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var sink = new List<string>();
        int attempts = 0;

        IStep step = Batch.Step<string, string>("retry-process")
            .Chunk(2)
            .Reader(new MemoryItemReader<string>(new string[] { "a", "b" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) =>
            {
                attempts++;
                return attempts == 1
                    ? throw new InvalidOperationException("première tentative")
                    : new ValueTask<string?>(item.ToUpperInvariant());
            }))
            .Writer(new ItemWriterDelegate<string>((chunk, _) =>
            {
                sink.AddRange(chunk.Span);
                return ValueTask.CompletedTask;
            }))
            .Retry<InvalidOperationException>(2)
            .Build(repository);

        IJob job = Batch.Job("retry-process-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(5), CancellationToken.None);

        BatchAssertions.AssertCompleted(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "retry-process");
        await Assert.That(stepExecution.ProcessSkipCount).IsEqualTo(0);
        await Assert.That(attempts).IsEqualTo(3);
        await Assert.That(sink).IsEquivalentTo(new[] { "A", "B" });
    }

    [Test]
    public async Task Write_Echec_Declenche_L_Ecouteur_D_Ecriture_Et_L_Erreur_De_Chunk()
    {
        await using var harness = BatchHarness.InMemory();
        var repository = harness.GetProvider().GetRequiredService<IJobRepository>();
        var writeListener = new WriteListener();
        var chunkListener = new ChunkListener();

        IStep step = Batch.Step<string, string>("fatal-write")
            .Chunk(2)
            .Reader(new MemoryItemReader<string>(new string[] { "a", "b", "c" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string?>(item)))
            .Writer(new ItemWriterDelegate<string>((_, _) => throw new SqliteException("INSERT refused", 19)))
            .ItemWriteListener<string>(writeListener)
            .ChunkListener(chunkListener)
            .Build(repository);

        IJob job = Batch.Job("fatal-write-job").Steps(step).Build(repository);
        JobExecution execution = await harness.Launcher.StartAsync(job, NewRun(6), CancellationToken.None);

        BatchAssertions.AssertFailed(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "fatal-write");
        await Assert.That(stepExecution.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(stepExecution.RollbackCount).IsEqualTo(1);
        await Assert.That(writeListener.Errors).IsEqualTo(1);
        await Assert.That(chunkListener.ChunkErrors).IsEqualTo(1);
        // Le chunk echoue : AfterChunkAsync n'est pas appele, seulement l'erreur de chunk.
        await Assert.That(chunkListener.ChunkHooks).IsEqualTo(0);
    }

    [Test]
    public async Task FlatFile_Lit_L_Entete_Les_Lignes_Vides_Et_Le_Footer()
    {
        string content = "id,name\n\n1,alice\n2,bob\nfooter\n";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        var reader = new FlatFileItemReader<string>(stream, new FlatFileMapper(), new FlatFileReaderOptions
        {
            SkipHeaderLines = 1,
            SkipFooter = true,
        });

        List<string> rows = [];
        string? line;
        while ((line = await reader.ReadAsync(CancellationToken.None)) is not null)
        {
            rows.Add(line);
        }

        await Assert.That(rows).IsEquivalentTo(new[] { "1,alice", "2,bob" });
        // entete, ligne vide, 2 lignes de donnees, footer
        await Assert.That(reader.LinesRead).IsEqualTo(5);
        await reader.DisposeAsync();
    }

    [Test]
    public async Task FlatFile_S_Arrete_A_La_Derniere_Ligne_Sans_Saut_De_Ligne()
    {
        string content = "entete\n1,alice\n2,bob\nfooter";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        var reader = new FlatFileItemReader<string>(stream, new FlatFileMapper(), new FlatFileReaderOptions
        {
            SkipHeaderLines = 1,
            SkipFooter = true,
        });

        List<string> rows = [];
        string? line;
        while ((line = await reader.ReadAsync(CancellationToken.None)) is not null)
        {
            rows.Add(line);
        }

        await Assert.That(rows).IsEquivalentTo(new[] { "1,alice", "2,bob" });
        await reader.DisposeAsync();
    }

    [Test]
    public async Task FlatFile_Writer_Flush_A_La_Fin_D_Un_Chunk_Et_A_Finish()
    {
        using var stream = new MemoryStream();
        var writer = new FlatFileItemWriter<string>(stream, new FlatFileExtractor(), new FlatFileWriterOptions
        {
            WriteHeader = true,
            HeaderLines = ["id,name"],
            BufferSize = 1024,
        });

        await writer.WriteAsync(new string[] { "1,alice", "2,bob", "3,carol" }, CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);
        string text = Encoding.UTF8.GetString(stream.ToArray());

        await Assert.That(text).IsEqualTo("id,name\n1,alice\n2,bob\n3,carol\n");
        writer.Dispose();
    }

    [Test]
    public async Task FlatFile_Writer_Ecrit_En_Registre_Quand_La_Ligne_Depasse_Le_Buffer()
    {
        using var stream = new MemoryStream();
        var writer = new FlatFileItemWriter<string>(stream, new FlatFileExtractor(), new FlatFileWriterOptions
        {
            BufferSize = 1024,
        });

        string longRecord = new string('x', 1023);
        await writer.WriteAsync(new[] { longRecord, "queue" }, CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);
        string text = Encoding.UTF8.GetString(stream.ToArray());

        // La premiere ligne remplit le registre ; la suivante declenche le flush puis
        // l'agrandissement du buffer (EnsureRecordRoom double la capacite).
        await Assert.That(text).IsEqualTo($"{longRecord}\nqueue\n");
        writer.Dispose();
    }

    [Test]
    public async Task FlatFile_Writer_Flush_Un_Entete_Long_Puis_Les_Lignes_Courtes()
    {
        using var stream = new MemoryStream();
        var writer = new FlatFileItemWriter<string>(stream, new FlatFileExtractor(), new FlatFileWriterOptions
        {
            WriteHeader = true,
            HeaderLines = [new string('h', 2048)],
            BufferSize = 1024,
        });

        await writer.WriteAsync(new[] { "a", "b" }, CancellationToken.None);
        await writer.FinishAsync(CancellationToken.None);
        string text = Encoding.UTF8.GetString(stream.ToArray());

        // L'entete depasse le buffer : AppendLineAsync flushe en cours de ligne.
        await Assert.That(text).IsEqualTo($"{new string('h', 2048)}\na\nb\n");
        writer.Dispose();
    }

    [Test]
    public async Task Get_Step_ExecutionContext_Snapshote_Le_Contexte_Persiste()
    {
        var repository = new InMemoryJobRepository();
        var job = new NamedJob("context-job");
        repository.Register(job);
        JobExecution jobExecution = repository.CreateJobExecution("context-job", JobParameters.Empty, false);
        StepExecution stepExecution = repository.CreateStepExecution(jobExecution, new StepConfiguration("context", "context-job", JobParameters.Empty, 0), false);

        ExecutionContext before = repository.GetStepExecutionContext(stepExecution);
        await Assert.That(before.Contains("reader.cursor")).IsFalse();

        stepExecution.ExecutionContext.Put("reader.cursor", 42L);
        repository.Update(stepExecution);

        ExecutionContext after = repository.GetStepExecutionContext(stepExecution);
        await Assert.That(after.Contains("reader.cursor")).IsTrue();
        await Assert.That(after.Get("reader.cursor")).IsEqualTo(42L);

        // Le snapshot est indépendant : modifier la copie ne touche pas la copie persistée.
        after.Put("reader.cursor", 99L);
        await Assert.That(repository.GetStepExecutionContext(stepExecution).Get("reader.cursor")).IsEqualTo(42L);
    }

    [Test]
    public async Task Paged_Item_Reader_Dispose_Synchrone_Ferme_La_Connection()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-paged-{Guid.NewGuid():N}.db");
        SqliteConnection connection = NewConnection(database);
        SeedTable(connection);
        connection.Dispose();

        var reader = new PagedItemReader<int>(
            () => NewConnection(database),
            (c, key) =>
            {
                DbCommand command = c.CreateCommand();
                command.CommandText = "SELECT id FROM page_test WHERE id > $0 ORDER BY id LIMIT 2;";
                DbParameter parameter = command.CreateParameter();
                parameter.ParameterName = "$0";
                parameter.Value = key.Length == 0 ? 0 : key[0];
                command.Parameters.Add(parameter);
                return command;
            },
            reader => reader.GetInt32(0),
            [0],
            pageSize: 2);

        int first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first).IsEqualTo(1);
        reader.Dispose();
        reader.Dispose();
        await Assert.That(reader.ItemsRead).IsEqualTo(1);

        // Le pool SQLite garde des connexions ouvertes : il faut le purger avant de supprimer le fichier.
        SqliteConnection.ClearAllPools();
        File.Delete(database);
    }

    [Test]
    public async Task Db_Batch_Item_Writer_Dispose_Synchrone_Rouleback_La_Transaction()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bifrost-writer-{Guid.NewGuid():N}.db");
        SqliteConnection connection = NewConnection(database);
        SeedTable(connection);
        connection.Dispose();

        var writer = new DbBatchItemWriter<int>(
            () => NewConnection(database),
            "INSERT INTO page_test (id, name) VALUES ($0, $1);",
            _ =>
            [
                BuildParameter("$0", System.Data.DbType.Int32),
                BuildParameter("$1", System.Data.DbType.String),
            ],
            (item, parameters) =>
            {
                parameters[0].Value = item;
                parameters[1].Value = $"row-{item}";
            });

        await writer.WriteAsync(new[] { 10, 11 }, CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        SqliteConnection verify = NewConnection(database);
        SqliteCommand command = verify.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM page_test;";
        // Les lignes semees subsistent, les 2 inserts du chunk sont annules par le rollback.
        await Assert.That(Convert.ToInt32(command.ExecuteScalar())).IsEqualTo(3);
        verify.Dispose();

        // Le pool SQLite garde des connexions ouvertes : il faut le purger avant de supprimer le fichier.
        SqliteConnection.ClearAllPools();
        File.Delete(database);
    }

    static JobParameters NewRun(long runId)
        => new JobParametersBuilder().AddLong("run.id", runId).ToJobParameters();

    static SqliteConnection NewConnection(string database)
    {
        SqliteConnection connection = new($"Data Source={database}");
        connection.Open();
        return connection;
    }

    static void SeedTable(SqliteConnection connection)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE page_test (id INTEGER PRIMARY KEY, name TEXT NOT NULL);" +
            "INSERT INTO page_test (id, name) VALUES (1, 'un'), (2, 'deux'), (3, 'trois');";
        command.ExecuteNonQuery();
    }

    static SqliteParameter BuildParameter(string name, System.Data.DbType type)
    {
        SqliteParameter parameter = new(name, type);
        return parameter;
    }

    static void ExpectThrow<TException>(Action action) where TException : Exception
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

    /// <summary>Lecteur qui échoue les <c>throwFirst</c> premiers appels, puis donne 4 items.</summary>
    sealed class FlakyReader(int throwFirst) : IItemReader<string>
    {
        public int Calls;
        private int _index;

        public ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls <= throwFirst)
            {
                throw new InvalidOperationException("lecture refusée");
            }

            if (_index >= 4)
            {
                return new ValueTask<string?>((string?)null);
            }

            return new ValueTask<string?>($"item-{_index++}");
        }
    }

    /// <summary>Compte les hooks de lecture.</summary>
    sealed class ReadListener : IItemReadListener<string>
    {
        public int After;
        public int Errors;

        public ValueTask BeforeReadAsync(StepExecution execution, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterReadAsync(StepExecution execution, string? item, CancellationToken cancellationToken)
        {
            if (item is not null)
            {
                After++;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask OnReadErrorAsync(StepExecution execution, Exception exception, CancellationToken cancellationToken)
        {
            Errors++;
            return ValueTask.CompletedTask;
        }
    }

    sealed class ProcessListener : IItemProcessListener<string, string>
    {
        public int Errors;

        public ValueTask BeforeProcessAsync(StepExecution execution, string item, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterProcessAsync(StepExecution execution, string item, string? result, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask OnProcessErrorAsync(StepExecution execution, string item, Exception exception, CancellationToken cancellationToken)
        {
            Errors++;
            return ValueTask.CompletedTask;
        }
    }

    sealed class WriteListener : IItemWriteListener<string>
    {
        public int Errors;

        public ValueTask BeforeWriteAsync(StepExecution execution, ReadOnlyMemory<string> items, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterWriteAsync(StepExecution execution, ReadOnlyMemory<string> items, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask OnWriteErrorAsync(StepExecution execution, ReadOnlyMemory<string> items, Exception exception, CancellationToken cancellationToken)
        {
            Errors++;
            return ValueTask.CompletedTask;
        }
    }

    sealed class ChunkListener : IChunkListener
    {
        public int ChunkHooks;
        public int ChunkErrors;

        public ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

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
    }

    sealed class SkipListener : ISkipListener<string, string>
    {
        public int Calls;

        public ValueTask SkipAsync(StepExecution execution, string item, Exception exception, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Le mapper filtre les lignes vides en retournant null.</summary>
    sealed class FlatFileMapper : IRecordMapper<string>
    {
        public string? Map(ReadOnlySpan<char> record, long line)
            => record.IsEmpty ? null : record.ToString();
    }

    sealed class FlatFileExtractor : IRecordExtractor<string>
    {
        public void Extract(string item, Span<char> destination, out int charsWritten)
        {
            int written = Math.Min(item.Length, destination.Length);
            item.AsSpan(0, written).CopyTo(destination);
            charsWritten = written;
        }
    }

    sealed class NamedJob(string name) : IJob
    {
        public string Name => name;

        public string JobConfigurationName => name;

        public IJobParametersIncrementer? RunIncrementer => null;

        public bool Restartable => true;

        public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
            => new(jobExecution);
    }
}
