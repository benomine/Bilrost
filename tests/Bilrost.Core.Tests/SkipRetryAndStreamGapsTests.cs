using System.Data.Common;
using System.Text;

using Bilrost.Engine;
using Bilrost.Items;
using Bilrost.Testing;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Bilrost.Core.Tests;

/// <summary>
/// Covers chunk-step skip, retry, and failure paths; flat-file end-of-file behavior;
/// internal writer flushes; and synchronous <c>Dispose()</c> on relational readers
/// and writers.
/// </summary>
[NotInParallel]
public sealed class SkipRetryAndStreamGapsTests
{
    [Test]
    public async Task Reader_Skip_Counts_Read_Failure_And_Continues_With_Next_Item()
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
    public async Task Reader_Retry_Replays_Read_Failure_And_Completes()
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
        // 1 failure + 4 items + the final null read.
        await Assert.That(reader.Calls).IsEqualTo(6);
    }

    [Test]
    public async Task Reader_Unhandled_Failure_Fails_Step()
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

        // The classifier only knows InvalidCastException: an unclassified exception is
        // skippable up to the limit; the next one is fatal (MarkFailed).
        BatchAssertions.AssertFailed(execution);
        StepExecution stepExecution = BatchAssertions.Step(execution, "fatal-read");
        await Assert.That(stepExecution.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(stepExecution.ReadSkipCount).IsEqualTo(1);
        await Assert.That(reader.Calls).IsEqualTo(2);
    }

    [Test]
    public async Task Processor_Skip_Invokes_Skip_Listener_And_Counts_Skipped_Item()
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
    public async Task Processor_Retry_Replays_Processing_And_Writes_Item()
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
    public async Task Writer_Failure_Invokes_Write_Listener_And_Chunk_Error_Handler()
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
        // The chunk failed: AfterChunkAsync is not called; only the chunk-error hook runs.
        await Assert.That(chunkListener.ChunkHooks).IsEqualTo(0);
    }

    [Test]
    public async Task FlatFile_Reads_Header_Blank_Lines_And_Footer()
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
        // Header, blank line, 2 data lines, footer.
        await Assert.That(reader.LinesRead).IsEqualTo(5);
        await reader.DisposeAsync();
    }

    [Test]
    public async Task FlatFile_Stops_At_Final_Line_Without_Trailing_Newline()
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
    public async Task FlatFile_Writer_Flushes_At_Chunk_End_And_On_Finish()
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
    public async Task FlatFile_Writer_Flushes_And_Grows_Buffer_When_Record_Exceeds_Capacity()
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

        // The first line fills the buffer; the next triggers a flush and then grows the
        // buffer (EnsureRecordRoom doubles its capacity).
        await Assert.That(text).IsEqualTo($"{longRecord}\nqueue\n");
        writer.Dispose();
    }

    [Test]
    public async Task FlatFile_Writer_Flushes_Long_Header_Before_Short_Lines()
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

        // The header exceeds the buffer, so AppendLineAsync flushes mid-line.
        await Assert.That(text).IsEqualTo($"{new string('h', 2048)}\na\nb\n");
        writer.Dispose();
    }

    [Test]
    public async Task Get_Step_ExecutionContext_Snapshots_Persisted_Context()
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

        // The snapshot is independent: changing the copy does not affect the persisted copy.
        after.Put("reader.cursor", 99L);
        await Assert.That(repository.GetStepExecutionContext(stepExecution).Get("reader.cursor")).IsEqualTo(42L);
    }

    [Test]
    public async Task Paged_Item_Reader_Synchronous_Dispose_Closes_Connection()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-paged-{Guid.NewGuid():N}.db");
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

        // The SQLite pool keeps connections open; clear it before deleting the file.
        SqliteConnection.ClearAllPools();
        File.Delete(database);
    }

    [Test]
    public async Task Db_Batch_Item_Writer_Synchronous_Dispose_Rolls_Back_Transaction()
    {
        string database = Path.Combine(Path.GetTempPath(), $"bilrost-writer-{Guid.NewGuid():N}.db");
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
        // The seeded rows remain; the chunk's 2 inserts are canceled by the rollback.
        await Assert.That(Convert.ToInt32(command.ExecuteScalar())).IsEqualTo(3);
        verify.Dispose();

        // The SQLite pool keeps connections open; clear it before deleting the file.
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

    /// <summary>Reader that fails on the first <c>throwFirst</c> calls, then returns 4 items.</summary>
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

    /// <summary>Counts read hooks.</summary>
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

    /// <summary>The mapper filters empty lines by returning null.</summary>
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