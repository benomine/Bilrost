using System.Text;
using Bifrost;
using Bifrost.Csv;
using Bifrost.Engine;
using Bifrost.Items;
using Bifrost.Testing;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core;

namespace Bifrost.Core.Tests;

/// <summary>
/// Finitions des modules d'items : libération synchrone et asynchrone des readers et
/// writers CSV, indexeur span et numéro de ligne physique de <c>CsvRow</c>, écriture par
/// span et format d'<c>CsvWriterRow</c>, génération des identifiants d'étape négatifs,
/// diffusion de l'erreur de chunk vers les écouteurs, et gardes du constructeur d'étape.
/// </summary>
[NotInParallel]
public sealed class CsvDisposeAndEngineFinitesTests
{
    [Test]
    public async Task Csv_Reader_Lit_L_Indexeur_Span_Et_Le_Numero_De_Ligne_Et_Libre_En_Synchrone()
    {
        SepCsvReader<Row> reader = new(
            Stream("id,name\n1,alice\n2,bob\n"),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.LineNumberFrom.ToString())));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        Row? second = await reader.ReadAsync(CancellationToken.None);

        await Assert.That(first!.Id).IsEqualTo(1);
        await Assert.That(first!.Name).IsEqualTo("2");
        await Assert.That(second!.Name).IsEqualTo("3");

        reader.Dispose();
        reader.Dispose();
        await Assert.That(reader.LinesRead).IsEqualTo(4);
    }

    [Test]
    public async Task Csv_Reader_Libre_En_Asynchrone_Apres_L_Ecriture_D_Un_Chunk()
    {
        await using SepCsvReader<Row> reader = new(
            Stream("id,name\n1,alice\n"),
            new CsvSpec(),
            new CsvRowFunc<Row>((CsvRow row) => new Row(row.Parse<int>(0), row.GetString(1))));

        Row? first = await reader.ReadAsync(CancellationToken.None);
        await Assert.That(first!.Id).IsEqualTo(1);
    }

    [Test]
    public async Task Csv_Writer_Ecrit_Par_Span_Et_Format_Simple_Et_Libre_En_Synchrone()
    {
        MemoryStream output = new();
        SepCsvWriter<Row> writer = new(
            output,
            new CsvSpec(),
            new CsvRowAction<Row>((CsvWriterRow row, Row item) =>
            {
                row.Set(0, item.Name.AsSpan());
                row.Format(1, item.Id, "R");
            }),
            new CsvWriterOptions { WriteHeader = false });

        await writer.WriteAsync(new Row[] { new(7, "alice") }.AsMemory(), CancellationToken.None);
        writer.Dispose();
        writer.Dispose();

        string text = Encoding.UTF8.GetString(output.ToArray());
        await Assert.That(text).IsEqualTo("\uFEFFalice,7\r\n");
    }

    [Test]
    public async Task Identifiants_Etape_Sont_Decrementes_Avant_Persistence()
    {
        StepExecutionId first = StepExecutionId.Next();
        StepExecutionId second = StepExecutionId.Next();

        await Assert.That(first.Value).IsLessThan(0L);
        await Assert.That(second.Value).IsLessThan(first.Value);
    }

    [Test]
    public async Task Erreur_De_Chunk_Diffuse_Vers_L_Ecouteur_Simple_Et_L_Agregateur()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        int singleErrors = 0;
        int aggregatorErrors = 0;
        CountingChunkListener single = new(() => singleErrors++);
        CountingChunkListener aggregated = new(() => aggregatorErrors++);

        StepBuilder<string, string> builder = Batch.Step<string, string>("chunk-error")
            .Reader(new MemoryItemReader<string>(new string[] { "a", "b" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string>(item)))
            .Writer(new ThrowingWriter());
        builder.ChunkListener(single);
        builder.ChunkListener(aggregated);

        IStep step = builder.Build(repository);
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 61L).ToJobParameters();
        JobExecution job = repository.CreateJobExecution("chunk-error-job", parameters, false);
        StepExecution stepExecution = repository.CreateStepExecution(job, new StepConfiguration("chunk-error", "chunk-error-job", parameters, (int)job.Id, "chunk-error-job"), false);

        await step.StartAsync(stepExecution, CancellationToken.None);

        await Assert.That(stepExecution.Status).IsEqualTo(StepStatus.Failed);
        await Assert.That(singleErrors).IsEqualTo(1);
        await Assert.That(aggregatorErrors).IsEqualTo(1);
    }

    [Test]
    public async Task Constructeur_D_Etape_Exige_Un_Processeur_Et_Un_Ecrivain()
    {
        await using BatchHarness harness = BatchHarness.InMemory();
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        StepBuilder<string, string> noProcessor = Batch.Step<string, string>("no-processor")
            .Reader(new MemoryItemReader<string>(new string[] { "a" }));
        ExpectThrow<InvalidOperationException>(() => noProcessor.Build(repository));

        StepBuilder<string, string> noWriter = Batch.Step<string, string>("no-writer")
            .Reader(new MemoryItemReader<string>(new string[] { "a" }))
            .Processor(new ItemProcessorDelegate<string, string>((item, _) => new ValueTask<string>(item)));
        ExpectThrow<InvalidOperationException>(() => noWriter.Build(repository));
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

    private static MemoryStream Stream(string content)
        => new(Encoding.UTF8.GetBytes(content));

    private sealed record Row(int Id, string Name);

    private sealed class CountingChunkListener : IChunkListener
    {
        private readonly Action _afterChunkError;

        public CountingChunkListener(Action afterChunkError) => _afterChunkError = afterChunkError;

        public ValueTask BeforeChunkAsync(IChunkContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterChunkAsync(IChunkContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask AfterChunkErrorAsync(IChunkContext context, Exception exception, CancellationToken cancellationToken)
        {
            _afterChunkError();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingWriter : IItemWriter<string>
    {
        public ValueTask WriteAsync(ReadOnlyMemory<string> items, CancellationToken cancellationToken)
            => throw new InvalidOperationException("ecriture refusee");
    }
}
