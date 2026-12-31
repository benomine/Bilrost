using System.Text;

using Bilrost.Engine;
using Bilrost.FixedWidth;
using Bilrost.Items;

namespace Bilrost.FixedWidth.Tests;

/// <summary>
/// Covers public aggregation methods (fan-out across multiple listeners), execution-context
/// guards, exit-status severity, token-mapper branches for missing values and validation,
/// and CRLF endings in fixed-width files.
/// </summary>
[NotInParallel]
public sealed class AggregatorCoreAndFixedWidthGapsTests
{
    [Test]
    public async Task Aggregator_Fanout_Calls_Five_Hooks_On_Each_Listener()
    {
        CountingListener first = new();
        CountingListener second = new();
        StepExecutionListenerAggregator aggregator = new(first, second);
        aggregator.AddChunkListener(first).AddChunkListener(second);

        StepExecution execution = NewStepExecution("aggregator-job");
        FakeChunkContext context = new(execution);

        await aggregator.BeforeStepAsync(execution, CancellationToken.None);
        await aggregator.AfterStepAsync(execution, CancellationToken.None);
        await aggregator.BeforeChunkAsync(context, CancellationToken.None);
        await aggregator.AfterChunkAsync(context, CancellationToken.None);
        await aggregator.AfterChunkErrorAsync(context, new InvalidOperationException("chunk refusé"), CancellationToken.None);

        await Assert.That(first.StepHooks).IsEqualTo(2);
        await Assert.That(second.StepHooks).IsEqualTo(2);
        await Assert.That(first.ChunkHooks).IsEqualTo(2);
        await Assert.That(second.ChunkHooks).IsEqualTo(2);
        await Assert.That(first.ChunkErrors).IsEqualTo(1);
        await Assert.That(second.ChunkErrors).IsEqualTo(1);
    }

    [Test]
    public async Task Aggregator_Ignores_Null_Listeners_In_Array()
    {
        CountingListener listener = new();
        StepExecutionListenerAggregator aggregator = new(new IStepExecutionListener[] { listener, null! });

        StepExecution execution = NewStepExecution("null-listener-job");
        await aggregator.BeforeStepAsync(execution, CancellationToken.None);

        await Assert.That(listener.StepHooks).IsEqualTo(1);
        await Assert.That(aggregator.StepListeners.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ExecutionContext_Remove_Removes_Key_Without_Affecting_Subsequent_Writes()
    {
        ExecutionContext context = new();
        context.Put("checkpoint", 7L);
        await Assert.That(context.Contains("checkpoint")).IsTrue();

        context.Remove("checkpoint");
        await Assert.That(context.Contains("checkpoint")).IsFalse();
        await Assert.That(context.Get("checkpoint")).IsNull();

        context.Remove("absente");
        context.Put("cursor", 1L);
        await Assert.That(context.Get("cursor")).IsEqualTo(1L);
    }

    [Test]
    public async Task ExitStatus_IsGreaterThan_Compares_Severity()
    {
        await Assert.That(ExitStatus.Failed.IsGreaterThan(ExitStatus.Stopped)).IsTrue();
        await Assert.That(ExitStatus.Stopped.IsGreaterThan(ExitStatus.Completed)).IsTrue();
        await Assert.That(ExitStatus.Completed.IsGreaterThan(ExitStatus.Failed)).IsFalse();
        await Assert.That(ExitStatus.Completed.IsGreaterThan(ExitStatus.Completed)).IsFalse();

        ExitStatus describe = ExitStatus.Failed.WithDescription("chunk refusé");
        await Assert.That(describe.IsGreaterThan(ExitStatus.Completed)).IsTrue();
        await Assert.That(describe.IsFailed).IsTrue();
    }

    [Test]
    public async Task ExitStatus_IsGreaterThan_Rejects_Null_Status()
    {
        ExpectThrow<ArgumentNullException>(() => ExitStatus.Completed.IsGreaterThan(null!));
    }

    [Test]
    public async Task Token_Record_Mapper_Completes_Missing_Values_With_Null()
    {
        TokenRecordMapper<string> mapper = new(
            new Func<ReadOnlySpan<char>, object?>[] { t => t.ToString(), t => t.ToString(), t => t.ToString() },
            values => values[2] is null ? "tiers-absent" : $"{values[0]}-{values[1]}-{values[2]}");

        await Assert.That(mapper.Map("1,alice".AsSpan(), 1)).IsEqualTo("tiers-absent");
        await Assert.That(mapper.Map("1,alice,7".AsSpan(), 2)).IsEqualTo("1-alice-7");
        mapper.Dispose();
    }

    [Test]
    public async Task Token_Record_Mapper_Filters_Out_The_Line_Rejected_By_The_Validator()
    {
        TokenRecordMapper<string> mapper = new(
            new Func<ReadOnlySpan<char>, object?>[] { t => t.ToString() },
            values => values[0]!.ToString(),
            validator: new RejectValidator());

        await Assert.That(mapper.Map("rejeté".AsSpan(), 1)).IsNull();
        mapper.Dispose();
    }

    [Test]
    public async Task FixedWidth_Reads_CRLF_Lines_And_Counts_Fields()
    {
        FixedWidthColumnSet columns = new(new[]
        {
            new FixedWidthColumn(0, 4),
            new FixedWidthColumn(4, 6),
            new FixedWidthColumn(10, 2),
        });
        await Assert.That(columns.TotalWidth).IsEqualTo(12);

        int total = 0;
        foreach (FixedWidthColumn column in columns)
        {
            total += column.Length;
        }

        await Assert.That(total).IsEqualTo(12);

        MemoryStream stream = new(Encoding.UTF8.GetBytes("1234567890ab\r\n1234567890cd\r\n"));
        FixedWidthItemReader<string> reader = new(
            stream,
            columns,
            line => $"{line.GetString(0)}|{line.GetString(2)}|{line.FieldCount}");

        List<string> rows = new();
        while (true)
        {
            string? row = await reader.ReadAsync(CancellationToken.None);
            if (row is null)
            {
                break;
            }

            rows.Add(row);
        }

        reader.Dispose();
        await Assert.That(rows).IsEquivalentTo(new[] { "1234|ab|3", "1234|cd|3" });
    }

    [Test]
    public async Task FixedWidth_Resumes_Fixed_Line_Width_From_Option()
    {
        FixedWidthColumnSet columns = new(new[]
        {
            new FixedWidthColumn(0, 3),
            new FixedWidthColumn(3, 3),
        });

        MemoryStream stream = new(Encoding.UTF8.GetBytes("idabcd\r\nnameefg\r\n"));
        FixedWidthItemReader<string> reader = new(
            stream,
            columns,
            line => $"{line.GetString(0)}|{line.GetString(1)}",
            new FixedWidthReaderOptions { FixedLineWidth = 6, BufferSize = 64 });

        List<string> rows = new();
        while (true)
        {
            string? row = await reader.ReadAsync(CancellationToken.None);
            if (row is null)
            {
                break;
            }

            rows.Add(row);
        }

        reader.Dispose();
        await Assert.That(rows).IsEquivalentTo(new[] { "ida|bcd", "nam|eef" });
    }

    [Test]
    public async Task FixedWidth_Writer_Without_Options_Pads_And_Terminates_Line()
    {
        FixedWidthColumnSet columns = new(new[]
        {
            new FixedWidthColumn(0, 3),
            new FixedWidthColumn(3, 3),
        });

        MemoryStream stream = new();
        FixedWidthItemWriter<string> writer = new(
            stream,
            columns,
            (line, item) =>
            {
                line.Fill(' ');
                item.AsSpan(0, Math.Min(item.Length, line.Length)).CopyTo(line);
            },
            options: null);

        await writer.WriteAsync(new[] { "ab", "de" }, CancellationToken.None);
        writer.Dispose();

        string text = Encoding.UTF8.GetString(stream.ToArray());
        await Assert.That(text).IsEqualTo("ab\nde\n");
    }

    private static StepExecution NewStepExecution(string name)
    {
        InMemoryJobRepository repository = new();
        repository.Register(new StubJob(name));
        JobExecution jobExecution = repository.CreateJobExecution(name, JobParameters.Empty, false);
        return repository.CreateStepExecution(jobExecution, new StepConfiguration(name, name, JobParameters.Empty, 0), false);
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

    private sealed class StubJob : IJob
    {
        public StubJob(string name) => Name = name;

        public string Name { get; }

        public string JobConfigurationName => Name;

        public IJobParametersIncrementer? RunIncrementer => null;

        public bool Restartable => false;

        public ValueTask<JobExecution> StartAsync(JobExecution execution, CancellationToken cancellationToken) => new(execution);
    }

    private sealed class FakeChunkContext : IChunkContext
    {
        public FakeChunkContext(StepExecution execution)
        {
            StepExecution = execution;
            ExecutionContext = execution.ExecutionContext;
        }

        public StepExecution StepExecution { get; }

        public ExecutionContext ExecutionContext { get; }
    }

    private sealed class RejectValidator : IRecordValidator<string>
    {
        public bool Validate(string record) => false;
    }

    private sealed class CountingListener : IStepExecutionListener, IChunkListener
    {
        public int StepHooks;
        public int ChunkHooks;
        public int ChunkErrors;

        public ValueTask BeforeStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepHooks++;
            return default;
        }

        public ValueTask AfterStepAsync(StepExecution execution, CancellationToken cancellationToken)
        {
            StepHooks++;
            return default;
        }

        public ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkHooks++;
            return default;
        }

        public ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken)
        {
            ChunkHooks++;
            return default;
        }

        public ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken)
        {
            ChunkErrors++;
            return default;
        }
    }
}